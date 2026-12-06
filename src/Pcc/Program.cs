using Pcc;

var o = Options.Parse(args);
switch (o.Mode)
{
    case "run":
    case "service":
        if (o.IsService) Setup.SecureDir(o.DataDir);
        var app = Server.Build(o);
        if (o.Portable) Portable(app, o);
        else if (!o.IsService) Console.WriteLine($"PC Control Center: http://127.0.0.1:{o.Port}  data: {o.DataDir}");
        await app.RunAsync();
        return 0;
    case "user":
    case "desktop":
        return await HelperHost.Run(o);
    case "install":
    case "uninstall":
    case "reset-password":
    case "setup-code":
        return Setup.Run(o, args);
    default:
        Console.Error.WriteLine("uso: pcc [run|install|uninstall [--purge]|reset-password|setup-code] [--port N]");
        return 2;
}

// the console window is the portable app's only UI on the PC: address, one-time setup code, how to quit
static void Portable(WebApplication app, Options o)
{
    var url = $"http://127.0.0.1:{o.Port}/";
    var code = Path.Combine(o.DataDir, "setup-code.txt");
    Console.Title = "PC Control Center (portable)";
    Console.WriteLine($"PC Control Center (portable) {Pcc.Core.Updates.Current}");
    Console.WriteLine($"Indirizzo / Address: {url}");
    Console.WriteLine($"Dati / Data: {o.DataDir}");
    if (File.Exists(code)) Console.WriteLine($"Codice di configurazione / Setup code: {File.ReadAllText(code).Trim()}");
    Console.WriteLine("Chiudi questa finestra per uscire. / Close this window to quit.");
    app.Lifetime.ApplicationStarted.Register(() =>
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); } catch (System.ComponentModel.Win32Exception) { } // no default browser: the address is printed
    });
}
