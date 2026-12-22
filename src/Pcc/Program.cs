using Pcc;

var o = Options.Parse(args);
if (o.Mode is "run" or "service" or "user" or "desktop")
    Pcc.Core.ProcessHardening.Apply(o.Mode, disableExtensionPoints: o.Mode == "service");
switch (o.Mode)
{
    case "run":
    case "service":
        if (o.IsService)
        {
            Setup.SecureDir(o.DataDir);
            Pcc.Core.ServiceLog.InstallCrashHandlers(o.DataDir);
        }
        try
        {
            var app = Server.Build(o);
            if (o.Portable) Portable(app, o);
            else if (!o.IsService) Console.WriteLine($"PC Control Center: http://127.0.0.1:{o.Port}  data: {o.DataDir}");
            await app.RunAsync();
            return 0;
        }
        catch (Exception e) when (o.IsService)
        {
            Pcc.Core.ServiceLog.WriteFatal(o.DataDir, e);
            throw;
        }
    case "user":
    case "desktop":
        return await HelperHost.Run(o);
    case "ctl":
        return await Pcc.Agents.ControlCli.RunControlAsync(o, args);
    case "mcp":
        return await Pcc.Agents.McpServer.RunStdioAsync(o, args);
    case "token":
        return Pcc.Agents.ControlCli.RunToken(o, args);
    case "install":
    case "uninstall":
    case "reset-password":
    case "setup-code":
        return Setup.Run(o, args);
    default:
        Console.Error.WriteLine("usage: pcc [run|ctl|mcp|token|install|uninstall [--purge]|reset-password|setup-code] [--port N]");
        return 2;
}

// the console window is the portable app's only UI on the PC: address, one-time setup code, how to quit
static void Portable(WebApplication app, Options o)
{
    var url = $"http://127.0.0.1:{o.Port}/";
    var code = Path.Combine(o.DataDir, "setup-code.txt");
    Console.Title = "PC Control Center (portable)";
    Console.WriteLine($"PC Control Center (portable) {Pcc.Core.Updates.Current}");
    Console.WriteLine($"Address: {url}");
    Console.WriteLine($"Data: {o.DataDir}");
    if (File.Exists(code)) Console.WriteLine($"Setup code: {File.ReadAllText(code).Trim()}");
    Console.WriteLine("Close this window to quit.");
    app.Lifetime.ApplicationStarted.Register(() =>
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); } catch (System.ComponentModel.Win32Exception) { } // no default browser: the address is printed
    });
}
