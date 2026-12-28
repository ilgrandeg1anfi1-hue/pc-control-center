namespace Pcc.Files;

/// Files and folders by name, the ones nearest to the starting folder first. Links are not followed: they would lead round in circles, or out of the disk.
public static class Search
{
    public const int Max = 200;
    public static readonly TimeSpan Limit = TimeSpan.FromMinutes(1);
    /// Dir: the folder it is in.
    public sealed record Hit(string Dir, string Name, bool IsDir, long Size, long Modified);

    /// Every word must be in the name. Stops, without an error, when `ct` says so.
    public static IEnumerable<Hit> Find(string root, string[] words, bool hidden, Func<string, bool> skip, CancellationToken ct)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = hidden ? 0 : FileAttributes.Hidden | FileAttributes.System };
        var next = new Queue<string>([root]);
        while (next.TryDequeue(out var dir))
        {
            if (skip(dir)) continue;
            using var all = Entries(dir, options).GetEnumerator();
            while (!ct.IsCancellationRequested && Next(all) is { } e)
            {
                var isDir = e.Attributes.HasFlag(FileAttributes.Directory);
                if (isDir && !IsLink(e)) next.Enqueue(e.FullName);
                if (!words.All(w => e.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase)) || isDir && skip(e.FullName)) continue;
                long modified = 0;
                try { modified = new DateTimeOffset(e.LastWriteTimeUtc).ToUnixTimeMilliseconds(); } catch (ArgumentOutOfRangeException) { }
                yield return new Hit(dir, e.Name, isDir, e is FileInfo f ? f.Length : 0, modified);
            }
            if (ct.IsCancellationRequested) yield break;
        }
    }

    /// An iterator, so that a folder that has gone is found out in Next and not here.
    static IEnumerable<FileSystemInfo> Entries(string dir, EnumerationOptions options) { foreach (var e in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", options)) yield return e; }

    /// null at the end, or when the folder has gone meanwhile.
    static FileSystemInfo? Next(IEnumerator<FileSystemInfo> all)
    {
        try { return all.MoveNext() ? all.Current : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// Not every reparse point: the folders of OneDrive are some, and are folders like the others.
    static bool IsLink(FileSystemInfo e)
    {
        if (!e.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        try { return e.LinkTarget is not null; }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { return true; }
    }
}
