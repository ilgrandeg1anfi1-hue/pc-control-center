using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Text.Json;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;
using Pcc.Auth;
using Pcc.Core;

namespace Pcc.Files;

/// File manager, in the user helper: everything runs with the user's own rights (Windows ACLs decide what is reachable).
public static class FilesApi
{
    public record PathsReq(string[] Paths);
    public record RenameReq(string Path, string Name);
    public record MkdirReq(string Path, string Name);
    public record FolderReq(string Path);
    public record TransferReq(string[] Paths, string Dest, bool Copy);
    public record SettingsReq(int UploadMaxMb, bool? ProtectSystem);
    public sealed record Entry(string Name, bool Dir, long Size, long Modified, bool Hidden);

    const int DefaultUploadMb = 4096;
    static readonly FileExtensionContentTypeProvider Types = new();

    public static void MapUser(WebApplication app)
    {
        var db = app.Services.GetRequiredService<Db>();
        var events = app.Services.GetRequiredService<Events>();
        int UploadMax() => int.TryParse(db.Get("upload_max_mb"), out var v) ? v : DefaultUploadMb;
        bool Protect() => db.Get("files_protect") != "0";
        // databases, agent token, the window's cookies: closed to the file manager even for reading, which does not ask for the password
        // the service's too: with UAC off this process can read what only administrators may
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] own = [app.Services.GetRequiredService<Options>().DataDir, Options.ServiceDataDir, Path.Combine(local, "PCControlCenter"), Path.Combine(local, "PCControlCenter-dev")];
        string R(string? path)
        {
            var full = Check(path);
            var real = ResolveReal(full);
            if (own.Any(d => Under(full, d) || real is not null && Under(real, d))) throw new ArgumentException("PC Control Center's own data cannot be opened here");
            return full;
        }
        // writes into system folders, other users' profiles and the service's data are refused unless turned off in Settings
        // Checks both lexical and canonical (reparse-point / junction / subst resolved) paths.
        string W(string? path)
        {
            var full = R(path);
            if (Protect() && (IsProtected(full) || (ResolveReal(full) is { } real && IsProtected(real))))
                throw new ArgumentException($"{full} is a protected folder: enable changes in Settings");
            return full;
        }

        // an item taken whole, with all that is in it
        string Whole(string full)
        {
            var real = ResolveReal(full);
            if (own.Any(d => Under(d, full) || real is not null && Under(d, real))) throw new ArgumentException($"{full} contains PC Control Center's own data");
            return full;
        }

        // Where what is shared arrives: the folder chosen in the Share page; Download when there is none, or it is not there now (a drive taken out).
        string ShareFolder()
        {
            try { if (db.Get("share_dir") is { } dir && Directory.Exists(W(dir))) return dir; }
            catch (ArgumentException) { } // protected since then
            return Downloads();
        }

        app.MapGet("/api/u/files/roots", () =>
        {
            var drives = DriveInfo.GetDrives().Where(d => d.IsReady).Select(d => new
            {
                path = d.RootDirectory.FullName, label = Safe(() => d.VolumeLabel), type = d.DriveType.ToString().ToLowerInvariant(),
                total = Safe(() => d.TotalSize), free = Safe(() => d.AvailableFreeSpace),
            });
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var places = new (string Name, string Path)[]
            {
                ("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)),
                ("Download", Downloads()),
                ("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
                ("Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)),
                ("Music", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)),
                ("Video", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)),
                ("User folder", home),
            }.Where(p => Directory.Exists(p.Path)).Select(p => new { name = p.Name, path = p.Path });
            return new { drives, places, uploadMaxMb = UploadMax(), protectSystem = Protect(), share = ShareFolder() };
        });

        app.MapGet("/api/u/files/list", (string path) => Guard(() =>
        {
            var dir = new DirectoryInfo(R(path));
            if (!dir.Exists) return Results.NotFound(new { error = "Folder not found" });
            var list = new List<Entry>();
            foreach (var e in dir.EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 }))
            {
                try
                {
                    var isDir = e.Attributes.HasFlag(FileAttributes.Directory);
                    var hidden = e.Attributes.HasFlag(FileAttributes.Hidden) || e.Attributes.HasFlag(FileAttributes.System);
                    var len = isDir ? 0 : ((FileInfo)e).Length;
                    long mod = 0;
                    try { mod = new DateTimeOffset(e.LastWriteTimeUtc).ToUnixTimeMilliseconds(); } catch (ArgumentOutOfRangeException) { }
                    list.Add(new Entry(e.Name, isDir, len, mod, hidden));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // broken symlink or vanished entry
            }
            return Results.Ok(new { path = dir.FullName, parent = dir.Parent?.FullName, entries = list });
        }));

        // One line of JSON for each thing found, as soon as it is found; the last line says how it ended. The page stops it by closing the request.
        // No folder: the user's own first, then the PC's disks.
        app.MapGet("/api/u/files/search", async (string q, string? path, bool? hidden, HttpContext ctx) =>
        {
            var words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            string[] roots;
            try { roots = string.IsNullOrEmpty(path) ? [.. Everywhere()] : [R(path)]; }
            catch (ArgumentException e) { return Results.BadRequest(new { error = e.Message }); }
            if (words.Length == 0) return Results.BadRequest(new { error = "Enter a name to search for" });
            if (!roots.All(Directory.Exists)) return Results.NotFound(new { error = "Folder not found" });
            using var time = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
            time.CancelAfter(Search.Limit);
            ctx.Response.ContentType = "application/x-ndjson";
            await ctx.Response.Body.FlushAsync(ctx.RequestAborted); // the page knows at once that it has begun
            Task Line(object o) => ctx.Response.Body.WriteAsync((byte[])[.. JsonSerializer.SerializeToUtf8Bytes(o, JsonSerializerOptions.Web), (byte)'\n'], ctx.RequestAborted).AsTask();
            var n = 0;
            for (var i = 0; i < roots.Length && n < Search.Max; i++)
            {
                var (root, before) = (roots[i], roots[..i]);
                var real = ResolveReal(root) ?? root; // through a junction or a subst drive PCC's own data would have another name
                bool Skip(string dir) => before.Contains(dir, StringComparer.OrdinalIgnoreCase) || own.Any(d => Under(dir, d) || Under(Path.Join(real, dir[root.Length..]), d));
                foreach (var hit in Search.Find(root, words, hidden == true, Skip, time.Token))
                {
                    await Line(hit);
                    if (++n == Search.Max) break;
                }
            }
            ctx.RequestAborted.ThrowIfCancellationRequested();
            await Line(new { end = n == Search.Max ? "full" : time.IsCancellationRequested ? "time" : "all" });
            return Results.Empty;
        });

        // Downloads and previews. Range requests let video/audio seek. Every response is sandboxed so an HTML or SVG file
        // opened from the PC cannot run script with this site's cookie (PDF is exempt: the browser viewer needs it, and it has its own sandbox).
        app.MapGet("/api/u/files/raw", (string path, bool? download, HttpContext ctx) => Guard(() =>
        {
            var full = R(path);
            if (!File.Exists(full)) return Results.NotFound(new { error = "File not found" });
            if (!Types.TryGetContentType(full, out var type)) type = "application/octet-stream";
            var active = Regex.IsMatch(type, @"html|xml|javascript|svg", RegexOptions.IgnoreCase);
            if (active && download != true) type = "text/plain; charset=utf-8"; // shown as source, never rendered
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            if (type != "application/pdf") ctx.Response.Headers.ContentSecurityPolicy = "sandbox; default-src 'none'; img-src 'self' data:; media-src 'self'; style-src 'unsafe-inline'";
            DateTimeOffset? modified = null;
            try { modified = new DateTimeOffset(File.GetLastWriteTimeUtc(full)); } catch (ArgumentOutOfRangeException) { }
            var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.Asynchronous);
            return Results.File(stream, type, download == true ? Path.GetFileName(full) : null, modified, enableRangeProcessing: true);
        }));

        app.MapGet("/api/u/files/thumb", (string path, int? size, HttpContext ctx) => Guard(() =>
        {
            var full = R(path);
            var s = Math.Clamp(size ?? 96, 16, 512);
            var png = ShellImage(full, s);
            if (png is null) return Results.NotFound();
            ctx.Response.Headers.CacheControl = "private, max-age=3600";
            return Results.File(png, "image/png");
        }));

        app.MapPost("/api/u/files/mkdir", (MkdirReq r) => Guard(() =>
        {
            var parent = W(r.Path);
            if (!Directory.Exists(parent)) return Results.NotFound(new { error = "Folder not found" });
            var dest = W(Path.Combine(parent, CheckName(r.Name)));
            if (Path.Exists(dest)) return Results.Conflict(new { error = "An item with this name already exists" });
            Directory.CreateDirectory(dest);
            return Results.Ok(new { path = dest });
        })).RequireControl(); // writing files runs code at the next sign-in (Startup folder, profiles): AuthApi.MayControl

        app.MapPost("/api/u/files/rename", (RenameReq r) => Guard(() =>
        {
            var src = Whole(W(r.Path));
            var dest = W(Path.Combine(Path.GetDirectoryName(src) ?? throw new ArgumentException("A drive cannot be renamed"), CheckName(r.Name)));
            if (string.Equals(src, dest, StringComparison.Ordinal)) return Results.Ok();
            if (Path.Exists(dest) && !string.Equals(src, dest, StringComparison.OrdinalIgnoreCase)) return Results.Conflict(new { error = "An item with this name already exists" });
            if (Directory.Exists(src)) MoveDir(src, dest); else File.Move(src, dest);
            return Results.Ok(new { path = dest });
        })).RequireControl();

        // Recycle bin by default; permanent deletion needs the password again.
        Task<IResult> Delete(PathsReq r, bool permanent, CancellationToken ct) => GuardAsync(async () =>
        {
            var paths = (r.Paths ?? []).Select(p => Whole(W(p))).ToArray();
            if (paths.Length == 0) return Results.BadRequest(new { error = "No items selected" });
            if (paths.Any(p => Path.GetPathRoot(p) == p)) return Results.BadRequest(new { error = "A drive cannot be deleted" });
            if (!permanent && paths.Select(NoRecycleBin).FirstOrDefault(e => e is not null) is { } noBin) return Results.BadRequest(new { error = noBin });
            var err = await Shell.OperationAsync(Shell.FO_DELETE, paths, null, permanent ? (ushort)0 : Shell.FOF_ALLOWUNDO, ct);
            if (err is not null) return Results.BadRequest(new { error = err });
            events.Add("info", "files", permanent ? (EventText)$"Permanently deleted {paths.Length} items" : $"Moved {paths.Length} items to the Recycle Bin");
            return Results.Ok();
        });
        app.MapPost("/api/u/files/delete", (PathsReq r, CancellationToken ct) => Delete(r, false, ct));
        app.MapPost("/api/u/files/delete-permanent", (PathsReq r, CancellationToken ct) => Delete(r, true, ct)).RequireConfirm();

        app.MapPost("/api/u/files/transfer", (TransferReq r, CancellationToken ct) => GuardAsync(async () =>
        {
            var paths = (r.Paths ?? []).Select(p => Whole(r.Copy ? R(p) : W(p))).ToArray();
            if (paths.Length == 0) return Results.BadRequest(new { error = "No items selected" });
            var dest = W(r.Dest);
            if (!Directory.Exists(dest)) return Results.NotFound(new { error = "Destination folder not found" });
            foreach (var p in paths) W(Path.Combine(dest, Path.GetFileName(p)));
            if (paths.Any(p => dest.Equals(p, StringComparison.OrdinalIgnoreCase) || dest.StartsWith(p.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)))
                return Results.BadRequest(new { error = "A folder cannot be moved into itself" });
            // the shell handles cross-volume moves and name collisions ("- Copia")
            var err = await Shell.OperationAsync(r.Copy ? Shell.FO_COPY : Shell.FO_MOVE, paths, dest, Shell.FOF_RENAMEONCOLLISION | Shell.FOF_ALLOWUNDO, ct);
            return err is null ? Results.Ok() : Results.BadRequest(new { error = err });
        })).RequireControl();

        async Task<long> Save(Stream body, string temp, CancellationToken ct)
        {
            long total = 0, max = UploadMax() * 1024L * 1024;
            await using var fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 256 * 1024, FileOptions.Asynchronous);
            var buf = new byte[256 * 1024];
            int n;
            while ((n = await body.ReadAsync(buf, ct)) > 0)
            {
                total += n;
                if (total > max) throw new InvalidDataException($"File too large (maximum {UploadMax()} MB)");
                await fs.WriteAsync(buf.AsMemory(0, n), ct);
            }
            return total;
        }

        // Streaming upload: raw body (not multipart), written to a temp name then renamed, so a broken upload leaves no half file.
        app.MapPost("/api/u/files/upload", async (string dir, string name, bool? overwrite, HttpContext ctx) =>
        {
            string folder, dest;
            try { folder = W(dir); dest = W(Path.Combine(folder, CheckName(name))); }
            catch (ArgumentException e) { return Results.BadRequest(new { error = e.Message }); }
            if (!Directory.Exists(folder)) return Results.NotFound(new { error = "Folder not found" });
            if (Directory.Exists(dest)) return Results.BadRequest(new { error = $"A folder named {name} already exists" }); // 400, not 409: "Sostituisci" cannot fix it
            if (File.Exists(dest) && overwrite != true) return Results.Conflict(new { error = $"{name} already exists" });
            long max = UploadMax() * 1024L * 1024;
            if (ctx.Request.ContentLength > max) return Results.Json(new { error = $"File too large (maximum {UploadMax()} MB)" }, statusCode: 413);
            // own temp file: two uploads of the same name must not share it. Not "{name}.{guid}…": with a long (valid) name that passes 255 characters
            var temp = Path.Combine(folder, $"{Guid.NewGuid():N}.pcc-upload");
            try
            {
                var total = await Save(ctx.Request.Body, temp, ctx.RequestAborted);
                // "Sostituisci": the old file goes to the recycle bin first, so a replace can be undone (on drives without a bin it is overwritten)
                // not RequestAborted: the shell would recycle it anyway while the new file is thrown away, and neither would be left
                if (overwrite == true && File.Exists(dest) && NoRecycleBin(dest) is null && await Shell.OperationAsync(Shell.FO_DELETE, [dest], null, Shell.FOF_ALLOWUNDO, CancellationToken.None) is { } binErr)
                    throw new IOException(binErr);
                File.Move(temp, dest, overwrite == true);
                return Results.Ok(new { path = dest, size = total });
            }
            catch (InvalidDataException e) { try { File.Delete(temp); } catch { } return Results.Json(new { error = e.Message }, statusCode: 413); }
            catch (UnauthorizedAccessException) { try { File.Delete(temp); } catch { } return Results.Json(new { error = "Access denied to the folder" }, statusCode: 403); }
            catch (IOException e) when (!ctx.RequestAborted.IsCancellationRequested && e.HResult is not (unchecked((int)0x80070070) or unchecked((int)0x80070027)) /* disk full */ && (File.Exists(dest) || Directory.Exists(dest)))
            {
                // another upload with the same name finished first, or the file is open in another program
                try { File.Delete(temp); } catch { }
                return Results.Conflict(new { error = overwrite == true ? $"{name} is in use: close it and try again" : $"{name} already exists" });
            }
            catch (IOException e) when (!ctx.RequestAborted.IsCancellationRequested)
            {
                try { File.Delete(temp); } catch { }
                return Results.Conflict(new { error = e.Message });
            }
            catch (Exception) { try { File.Delete(temp); } catch { } throw; }
        }).RequireControl();

        app.MapPost("/api/u/files/share-folder", (FolderReq r) => Guard(() =>
        {
            var dir = W(r.Path);
            if (!Directory.Exists(dir)) return Results.NotFound(new { error = "Folder not found" });
            using (File.Create(Path.Combine(dir, $"{Guid.NewGuid():N}.pcc-upload"), 1, FileOptions.DeleteOnClose)) { } // better refused now than when a file arrives
            db.Set("share_dir", dir);
            return Results.Ok(new { path = dir });
        })).RequireControl(); // a shortcut writes there with its key alone

        // What an iPhone shortcut sends (ShareKeys): a form with files, for the folder above, where none is ever replaced, or a text, for the clipboard;
        // or a file alone as the whole body, which comes without a name.
        app.MapPost(ShareKeys.Route, async (HttpContext ctx) =>
        {
            var type = MediaTypeHeaderValue.TryParse(ctx.Request.ContentType, out var m) ? m.MediaType.ToString().ToLowerInvariant() : "";
            var boundary = type == "multipart/form-data" ? HeaderUtilities.RemoveQuotes(m!.Boundary).ToString() : "";
            var files = new List<string>();
            var copied = false;
            string folder = Downloads(), from = AuthApi.ClientFor(ctx);
            string? temp = null;
            IResult Failed(string error, int status) // files: the ones already there, not to be sent again
            {
                events.Add("warn", "files", $"What {from} shared did not arrive: {error}", notify: true); // a shortcut is silent, and who shared believes it is done
                return Results.Json(new { error, files }, statusCode: status);
            }
            if (boundary.Length == 0 && (ctx.Request.ContentLength == 0 || type is "" or "multipart/form-data" or "application/json" or "application/x-www-form-urlencoded")) return Failed("Nothing received: the body of the request must be a form", 400);
            async Task Take(Stream body, string name)
            {
                temp = Path.Combine(folder, $"{Guid.NewGuid():N}.pcc-upload");
                await Save(body, temp, ctx.RequestAborted);
                files.Add(MoveToFree(temp, folder, name));
                temp = null;
            }
            try
            {
                folder = W(ShareFolder());
                if (boundary.Length == 0)
                {
                    var ext = Microsoft.Win32.Registry.GetValue($@"HKEY_CLASSES_ROOT\MIME\Database\Content Type\{type}", "Extension", null) as string ?? Types.Mappings.FirstOrDefault(t => t.Value == type).Key;
                    await Take(ctx.Request.Body, ReceivedName($"{DateTime.Now:yyyy-MM-dd HH.mm.ss}{ext}"));
                    return Results.Ok(new { folder, files, copied });
                }
                var form = new MultipartReader(boundary, ctx.Request.Body);
                while (await form.ReadNextSectionAsync(ctx.RequestAborted) is { } part)
                {
                    if (part.AsFileSection() is { FileName.Length: > 0 } file)
                        await Take(part.Body, ReceivedName(file.FileName));
                    else if (part.AsFormDataSection() is not null) // whatever its field is called
                    {
                        var text = new char[Remote.ClipboardSync.MaxChars];
                        var n = await new StreamReader(part.Body).ReadBlockAsync(text, ctx.RequestAborted);
                        if (n == 0) continue;
                        if (!Remote.ClipboardSync.PutText(new string(text, 0, n))) return Failed("Another program is using the clipboard: try again", 409);
                        copied = true;
                    }
                }
            }
            catch (InvalidDataException e) { return Failed(e.Message, 413); }
            catch (ArgumentException e) { return Failed(e.Message, 400); }
            catch (UnauthorizedAccessException) { return Failed("Access denied to the folder", 403); }
            catch (IOException e) when (!ctx.RequestAborted.IsCancellationRequested) { return Failed(e.Message, 409); }
            finally
            {
                if (temp is not null) try { File.Delete(temp); } catch { }
                if (files.Count > 0) events.Add("info", "files", files.Count == 1 ? (EventText)$"{files[0]} received in {folder} from {from}" : $"{files.Count} files received in {folder} from {from}");
            }
            return files.Count == 0 && !copied ? Failed("Nothing received: the form is empty", 400) : Results.Ok(new { folder, files, copied });
        }).RequireControl();

        // What Explorer's Copy and Paste use: a file come from the phone can be pasted into any program, one copied on the PC can be downloaded.
        app.MapGet("/api/u/files/clipboard", () => Guard(() =>
        {
            var (version, paths) = FileClipboard.Read();
            var files = new List<object>();
            var folders = 0;
            foreach (var p in paths.Take(50))
            {
                try
                {
                    var full = R(p);
                    if (Directory.Exists(full)) folders++;
                    else if (new FileInfo(full) is { Exists: true } f) files.Add(new { path = full, name = f.Name, size = f.Length });
                }
                catch (ArgumentException) { } // a network share, or PCC's own data: not reachable from here
            }
            return Results.Ok(new { version, files, folders, explorer = FileClipboard.InExplorer() });
        }));
        app.MapPost("/api/u/files/clipboard", (PathsReq r) => Guard(() =>
        {
            var paths = (r.Paths ?? []).Select(R).ToArray();
            if (paths.Length == 0 || !paths.All(Path.Exists)) return Results.NotFound(new { error = "File not found" });
            return FileClipboard.Write(paths) ? Results.Ok() : Results.Conflict(new { error = "Another program is using the clipboard: try again" });
        }));

        app.MapPost("/api/u/files/settings", (SettingsReq r) =>
        {
            if (r.UploadMaxMb is < 1 or > 1024 * 1024) return Results.BadRequest(new { error = "Invalid limit" });
            db.Set("upload_max_mb", r.UploadMaxMb.ToString());
            if (r.ProtectSystem is { } p) { db.Set("files_protect", p ? "1" : "0"); if (!p) events.Add("warn", "files", "System folder protection turned off"); }
            return Results.Ok();
        }).RequireConfirm();
    }

    /// Where a search of the whole PC looks: the user's folder, then the disks (not the network's).
    static IEnumerable<string> Everywhere() =>
        DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady).Select(d => d.RootDirectory.FullName).Prepend(Home);

    /// A name as another device gives it, made good for Windows.
    internal static string ReceivedName(string name)
    {
        name = string.Concat(name[(name.LastIndexOfAny(['/', '\\']) + 1)..].Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim(' ').TrimEnd('.', ' ');
        if (Path.GetExtension(name) is var ext && name.Length > 200) name = name[..(200 - Math.Min(ext.Length, 20))] + ext[..Math.Min(ext.Length, 20)];
        try { return CheckName(name); }
        catch (ArgumentException) { return "file"; }
    }

    /// "name", or "name (2)", "name (3)"… when the folder already has it. Returns the name taken.
    internal static string MoveToFree(string temp, string folder, string name)
    {
        for (var n = 1; ; n++)
        {
            var free = n == 1 ? name : $"{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}";
            var dest = Path.Combine(folder, free);
            if (Path.Exists(dest)) continue;
            try { File.Move(temp, dest); return free; }
            catch (IOException) when (Path.Exists(dest)) { } // taken just now
        }
    }

    /// Only absolute paths on local drive letters: no device paths (\\.\, \\?\), no UNC, no alternate data streams.
    internal static string Check(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Regex.IsMatch(path, @"^[A-Za-z]:\\")) throw new ArgumentException("Invalid path");
        if (path.IndexOfAny(['*', '?', '<', '>', '|', '"']) >= 0) throw new ArgumentException("Invalid path"); // SHFileOperation expands wildcards: C:\* is the whole drive
        if (path.Split('\\', '/').Any(s => s is not ("" or "." or "..") && s[^1] is '.' or ' ')) throw new ArgumentException("Invalid path"); // Windows drops them: "foo." would be "foo", another file
        var full = Path.GetFullPath(path);
        if (!Regex.IsMatch(full, @"^[A-Za-z]:\\") || full.IndexOf(':', 2) >= 0) throw new ArgumentException("Invalid path");
        // C:\PROGRA~1\NewSub is Program Files: expand the deepest existing ancestor so 8.3 names cannot bypass IsProtected
        if (full.Contains('~')) full = ExpandLongPath(full);
        return full.Length > 3 ? full.TrimEnd('\\') : full;
    }

    static string ExpandLongPath(string full)
    {
        var tail = new Stack<string>();
        var cur = full;
        while (!string.IsNullOrEmpty(cur))
        {
            if (GetLongPathName(cur, null, 0) is var n and > 0)
            {
                var sb = new System.Text.StringBuilder((int)n);
                if (GetLongPathName(cur, sb, n) > 0)
                {
                    var expanded = sb.ToString();
                    while (tail.Count > 0) expanded = Path.Combine(expanded, tail.Pop());
                    return expanded;
                }
            }
            var parent = Path.GetDirectoryName(cur);
            if (string.IsNullOrEmpty(parent) || parent == cur) break;
            tail.Push(Path.GetFileName(cur));
            cur = parent;
        }
        return full;
    }

    /// Resolves junctions, symlinks and subst drives via GetFinalPathNameByHandle on the deepest existing ancestor.
    internal static string? ResolveReal(string full)
    {
        var tail = new Stack<string>();
        var cur = full;
        while (!string.IsNullOrEmpty(cur))
        {
            if (Path.Exists(cur))
            {
                var h = CreateFile(cur, 0, 7 /* READ|WRITE|DELETE */, IntPtr.Zero, 3 /* OPEN_EXISTING */, 0x02000000 /* FILE_FLAG_BACKUP_SEMANTICS */, IntPtr.Zero);
                if (h != new IntPtr(-1))
                {
                    try
                    {
                        var len = GetFinalPathNameByHandle(h, null, 0, 0);
                        if (len > 0)
                        {
                            var sb = new System.Text.StringBuilder((int)len + 1);
                            if (GetFinalPathNameByHandle(h, sb, (uint)sb.Capacity, 0) > 0)
                            {
                                var p = sb.ToString();
                                if (p.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) p = @"\\" + p[8..];
                                else if (p.StartsWith(@"\\?\", StringComparison.Ordinal)) p = p[4..];
                                while (tail.Count > 0) p = Path.Combine(p, tail.Pop());
                                return p.Length > 3 ? p.TrimEnd('\\') : p;
                            }
                        }
                    }
                    finally { CloseHandle(h); }
                }
                return null;
            }
            var parent = Path.GetDirectoryName(cur);
            if (string.IsNullOrEmpty(parent) || parent == cur) break;
            tail.Push(Path.GetFileName(cur));
            cur = parent;
        }
        return null;
    }

    static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    static readonly string[] ProtectedRoots = new[]
    {
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PCControlCenter"),
    }.Where(p => p.Length > 3).ToArray();

    static bool Under(string p, string root) => p.Equals(root, StringComparison.OrdinalIgnoreCase) || p.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    /// System folders, the service's data and other users' profiles (own profile and Public stay writable).
    internal static bool IsProtected(string full)
    {
        if (ProtectedRoots.Any(r => Under(full, r))) return true;
        var users = Path.GetDirectoryName(Home);
        if (users is null || !Under(full, users)) return false;
        if (full.Equals(users, StringComparison.OrdinalIgnoreCase)) return true;
        return !Under(full, Home) && !Under(full, Path.Combine(users, "Public"));
    }

    /// Why "move to the recycle bin" would delete for good, or null if it would not. Without a confirmation UI the shell silently
    /// deletes for good on drives with no bin (removable, network), when the user turned the drive's bin off, and for items bigger than the bin.
    internal static string? NoRecycleBin(string full)
    {
        var root = Path.GetPathRoot(full)!;
        const string Hint = ": use Delete permanently instead";
        if (new DriveInfo(root).DriveType != DriveType.Fixed) return "This drive has no Recycle Bin" + Hint;
        var vol = new System.Text.StringBuilder(64);
        if (!GetVolumeNameForVolumeMountPoint(root, vol, (uint)vol.Capacity)) return null;
        // \\?\Volume{guid}\ → the bin settings Explorer keeps per volume (absent: never changed, default bin)
        var volStr = vol.ToString();
        if (volStr.Length <= 11) return null;
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\" + volStr[10..^1]);
        if (key?.GetValue("NukeOnDelete") is 1) return $"The Recycle Bin for {root.TrimEnd('\\')} is turned off" + Hint;
        if (key?.GetValue("MaxCapacity") is int mb && Size(full, mb * 1024L * 1024) > mb * 1024L * 1024)
            return $"{Path.GetFileName(full)} is larger than the Recycle Bin ({mb / 1024.0:0.#} GB)" + Hint;
        return null;
    }

    /// Bytes in a file or folder; stops counting once over `stop`.
    static long Size(string full, long stop)
    {
        if (File.Exists(full))
            try { return new FileInfo(full).Length; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
        if (!Directory.Exists(full)) return 0;
        long total = 0;
        foreach (var f in new DirectoryInfo(full).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
            try { if ((total += f.Length) > stop) break; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return total;
    }

    internal static string CheckName(string? name)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name) || name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith('.'))
            throw new ArgumentException("Invalid name");
        // device names: a file moved to "NUL" is gone, with a success reply (Windows 10 treats "nul.txt" the same)
        if (Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])\s*(\..*)?$", RegexOptions.IgnoreCase))
            throw new ArgumentException($"{name} is a name reserved by Windows");
        return name;
    }

    static IResult Guard(Func<IResult> f)
    {
        try { return f(); }
        catch (ArgumentException e) { return Results.BadRequest(new { error = e.Message }); }
        catch (UnauthorizedAccessException) { return Results.Json(new { error = "Access denied" }, statusCode: 403); }
        catch (DirectoryNotFoundException) { return Results.NotFound(new { error = "Path not found" }); }
        catch (FileNotFoundException) { return Results.NotFound(new { error = "File not found" }); }
        catch (IOException e) { return Results.Conflict(new { error = e.Message }); }
    }

    static async Task<IResult> GuardAsync(Func<Task<IResult>> f)
    {
        try { return await f(); }
        catch (ArgumentException e) { return Results.BadRequest(new { error = e.Message }); }
        catch (UnauthorizedAccessException) { return Results.Json(new { error = "Access denied" }, statusCode: 403); }
        catch (DirectoryNotFoundException) { return Results.NotFound(new { error = "Path not found" }); }
        catch (FileNotFoundException) { return Results.NotFound(new { error = "File not found" }); }
        catch (IOException e) { return Results.Conflict(new { error = e.Message }); }
    }

    static T? Safe<T>(Func<T> f) { try { return f(); } catch { return default; } }

    static byte[]? ShellImage(string path, int size) =>
        Apps.ShellImage.Png(path, size, iconOnly: false) ?? Apps.ShellImage.Png(path, size, iconOnly: true);

    /// Replaced in tests.
    internal static Func<string> Downloads = () => KnownFolder(new Guid("374DE290-123F-4565-9164-39C4925E467B")) ?? Path.Combine(Home, "Downloads");

    static string? KnownFolder(Guid id)
    {
        if (SHGetKnownFolderPath(id, 0, IntPtr.Zero, out var p) != 0) return null;
        try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
    }

    /// Directory.Move rejects case-only renames on NTFS ("foo" -> "Foo"): MoveFileW handles them atomically.
    internal static void MoveDir(string src, string dest)
    {
        if (string.Equals(src, dest, StringComparison.OrdinalIgnoreCase))
        {
            if (!MoveFile(src, dest)) throw new IOException($"Could not rename folder (error {Marshal.GetLastWin32Error()})");
            return;
        }
        Directory.Move(src, dest);
    }

    [DllImport("kernel32.dll", EntryPoint = "MoveFileW", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool MoveFile(string src, string dest);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool GetVolumeNameForVolumeMountPoint(string mountPoint, System.Text.StringBuilder name, uint size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern uint GetLongPathName(string path, System.Text.StringBuilder? buffer, uint size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr sa, uint disp, uint flags, IntPtr tmpl);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern uint GetFinalPathNameByHandle(IntPtr h, System.Text.StringBuilder? path, uint size, uint flags);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
}

/// SHFileOperation without any UI on the PC: recycle bin, cross-volume moves, collision renames.
static class Shell
{
    public const uint FO_MOVE = 1, FO_COPY = 2, FO_DELETE = 3;
    public const ushort FOF_SILENT = 0x4, FOF_RENAMEONCOLLISION = 0x8, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOCONFIRMMKDIR = 0x200, FOF_NOERRORUI = 0x400;

    public static async Task<string?> OperationAsync(uint func, string[] from, string? to, ushort flags, CancellationToken ct = default)
    {
        var op = new SHFILEOPSTRUCT
        {
            wFunc = func,
            pFrom = string.Join('\0', from) + "\0\0",
            pTo = to is null ? null : to + "\0\0",
            fFlags = (ushort)(flags | FOF_SILENT | FOF_NOCONFIRMATION | FOF_NOCONFIRMMKDIR | FOF_NOERRORUI),
        };
        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        // shell file operations want an STA thread; await off the ASP.NET thread with cooperative timeout/cancellation
        var t = new Thread(() =>
        {
            try
            {
                var r = SHFileOperation(ref op);
                string? error = null;
                if (r != 0) error = $"Operation failed (code 0x{r:X})" + (r is 5 or 0x78 ? ": access denied" : r == 0x20 ? ": file in use" : "");
                else if (op.fAnyOperationsAborted) error = "Operation aborted";
                tcs.TrySetResult(error);
            }
            catch (Exception ex) { tcs.TrySetException(ex); }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.IsBackground = true;
        t.Start();
        try
        {
            return await tcs.Task.WaitAsync(TimeSpan.FromSeconds(120), ct);
        }
        catch (TimeoutException)
        {
            return "Not finished after 2 minutes: it goes on in the background on the PC"; // the shell cannot be stopped from here
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref SHFILEOPSTRUCT op);
}
