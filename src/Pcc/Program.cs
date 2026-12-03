using Pcc;

var o = Options.Parse(args);
switch (o.Mode)
{
    case "run":
    case "service":
        if (o.IsService) Setup.SecureDir(o.DataDir);
        var app = Server.Build(o);
        if (!o.IsService) Console.WriteLine($"PC Control Center: http://127.0.0.1:{o.Port}  data: {o.DataDir}");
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
