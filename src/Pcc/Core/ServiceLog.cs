using System.Diagnostics;

namespace Pcc.Core;

/// Lightweight rotating file logger in <DataDir>\logs\service.log + global crash hook for the Windows service.
/// Never throws: logging must never crash startup or OS shutdown (e.g. when Windows EventLog stops first).
public static class ServiceLog
{
    const long MaxBytes = 1024 * 1024;
    static readonly Lock Gate = new();
    static int _hooksInstalled;

    public static string LogPath(string dataDir) => Path.Combine(dataDir, "logs", "service.log");

    public static void InstallCrashHandlers(string dataDir)
    {
        if (Interlocked.Exchange(ref _hooksInstalled, 1) != 0) return;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            WriteLine(dataDir, "CRIT", "UnhandledException", $"terminating={e.IsTerminating}", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            WriteLine(dataDir, "WARN", "UnobservedTask", "unobserved task exception", e.Exception);
            e.SetObserved();
        };
    }

    public static void WriteFatal(string dataDir, Exception ex) =>
        WriteLine(dataDir, "CRIT", "Service", "fatal service error", ex);

    internal static void WriteLine(string dataDir, string level, string category, string message, Exception? ex = null)
    {
        try
        {
            var path = LogPath(dataDir);
            var dir = Path.GetDirectoryName(path)!;
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {category}: {message}" +
                (ex is not null ? $"{Environment.NewLine}{ex}" : "") + Environment.NewLine;
            lock (Gate)
            {
                Directory.CreateDirectory(dir);
                if (File.Exists(path) && new FileInfo(path).Length >= MaxBytes)
                {
                    var prev = Path.Combine(dir, "service.prev.log");
                    File.Move(path, prev, overwrite: true);
                }
                File.AppendAllText(path, line);
            }
        }
        catch { }
    }
}

public sealed class ServiceLogProvider(string dataDir) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new FileLogger(dataDir, categoryName);
    public void Dispose() { }

    sealed class FileLogger(string dataDir, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel is >= LogLevel.Information and < LogLevel.None;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            var lvl = logLevel switch
            {
                LogLevel.Warning => "WARN",
                LogLevel.Error => "ERR ",
                LogLevel.Critical => "CRIT",
                _ => "INFO",
            };
            ServiceLog.WriteLine(dataDir, lvl, category, formatter(state, exception), exception);
        }
    }
}

/// EventLog logger that swallows EventLog write failures (e.g. during OS shutdown if EventLog service stops).
public sealed class SafeEventLogProvider(string source = "pcc") : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new SafeLogger(source, categoryName);
    public void Dispose() { }

    sealed class SafeLogger(string source, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel is >= LogLevel.Information and < LogLevel.None;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            try
            {
                var type = logLevel switch
                {
                    LogLevel.Error or LogLevel.Critical => EventLogEntryType.Error,
                    LogLevel.Warning => EventLogEntryType.Warning,
                    _ => EventLogEntryType.Information,
                };
                var msg = $"Category: {category}\nEventId: {eventId.Id}\n\n{formatter(state, exception)}" +
                    (exception is not null ? $"\n\n{exception}" : "");
                if (msg.Length > 30_000) msg = msg[..30_000];
                EventLog.WriteEntry(source, msg, type, eventId.Id & 0xFFFF);
            }
            catch { } // EventLog service unavailable during shutdown/restart must never crash pcc.exe
        }
    }
}
