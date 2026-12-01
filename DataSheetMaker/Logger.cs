using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace DataSheetMaker
{
    /// <summary>
    /// Writes a plain-text log to %AppData%\DataSheetMaker\Logs when logging is turned on in Settings.
    /// One file per day. API keys are never written.
    /// </summary>
    public static class Logger
    {
        private static readonly object _lock = new object();

        public static string LogFolder { get; } = Path.Combine(AppSettings.AppDataFolder, "Logs");

        public static string CurrentLogPath =>
            Path.Combine(LogFolder, $"DataSheetMaker_{DateTime.Now:yyyy-MM-dd}.txt");

        public static bool Enabled => AppSettings.Current.LoggingEnabled;

        public static void Info(string message) => Write("INFO ", message);

        public static void Warn(string message) => Write("WARN ", message);

        public static void Error(string message, Exception? ex = null) =>
            Write("ERROR", ex == null ? message : $"{message}{Environment.NewLine}{ex}");

        /// <summary>Logs a large block of text (prompt, response, etc.) with clear begin/end markers.</summary>
        public static void Block(string title, string? content)
        {
            if (!Enabled) return;
            Write("DATA ",
                $"{title} ({content?.Length ?? 0} chars){Environment.NewLine}" +
                $"----- BEGIN {title} -----{Environment.NewLine}" +
                $"{content}{Environment.NewLine}" +
                $"----- END {title} -----");
        }

        /// <summary>Writes a header with app and system details. Called on startup and when logging is switched on.</summary>
        public static void LogEnvironment()
        {
            if (!Enabled) return;
            var version = Assembly.GetExecutingAssembly().GetName().Version;
            Info("==================== DataSheetMaker session ====================");
            Info($"App version: {version}");
            Info($"Exe path: {Environment.ProcessPath}");
            Info($"OS: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
            Info($".NET runtime: {RuntimeInformation.FrameworkDescription}");
        }

        private static void Write(string level, string message)
        {
            if (!Enabled) return;
            try
            {
                lock (_lock)
                {
                    Directory.CreateDirectory(LogFolder);
                    File.AppendAllText(CurrentLogPath,
                        $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}");
                }
            }
            catch
            {
                // Logging must never crash the app.
            }
        }
    }
}
