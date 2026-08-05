using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

namespace FaceWah.Core;

/// <summary>
/// Thread-safe file logger.  Writes to <c>FaceWah.log</c> in the same folder
/// as the plugin DLL.  Never throws — all I/O errors are silently swallowed so
/// the audio host is never destabilised by logging failures.
/// </summary>
public static class PluginLogger
{
    private static readonly object _lock = new();
    private static string? _logPath;
    private static bool    _initialized;

    // -----------------------------------------------------------------------
    // Initialisation
    // -----------------------------------------------------------------------

    /// <summary>
    /// Call once (e.g. from <c>FaceWahPlugin</c> constructor) with the folder
    /// that contains the plugin DLL so the log file lands next to it.
    /// </summary>
    public static void Initialize(string dllFolder)
    {
        lock (_lock)
        {
            if (_initialized) return;
            _logPath     = Path.Combine(dllFolder, "FaceWah.log");
            _initialized = true;
        }

        // Rotate: keep last 500 KB
        try
        {
            var fi = new FileInfo(_logPath);
            if (fi.Exists && fi.Length > 500 * 1024)
                File.Delete(_logPath);
        }
        catch { /* ignore */ }

        Info("════════════════════════════════════════════════════════");
        Info($"FaceWah Plugin  —  log started  {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        Info($"DLL folder      : {dllFolder}");
        Info($"OS              : {Environment.OSVersion}");
        Info($"CLR             : {Environment.Version}");
        Info($"Machine         : {Environment.MachineName}  ({Environment.ProcessorCount} cores)");
        Info($"Process         : {Environment.ProcessPath}");
        Info("════════════════════════════════════════════════════════");
    }

    // -----------------------------------------------------------------------
    // Public API
    // -----------------------------------------------------------------------

    public static void Info   (string msg,
        [CallerMemberName] string member = "",
        [CallerFilePath]   string file   = "",
        [CallerLineNumber] int    line   = 0)
        => Write("INFO ", msg, null, member, file, line);

    public static void Warning(string msg,
        [CallerMemberName] string member = "",
        [CallerFilePath]   string file   = "",
        [CallerLineNumber] int    line   = 0)
        => Write("WARN ", msg, null, member, file, line);

    public static void Error  (string msg, Exception? ex = null,
        [CallerMemberName] string member = "",
        [CallerFilePath]   string file   = "",
        [CallerLineNumber] int    line   = 0)
        => Write("ERROR", msg, ex, member, file, line);

    // -----------------------------------------------------------------------
    // Implementation
    // -----------------------------------------------------------------------

    private static void Write(string level, string msg, Exception? ex,
                              string member, string file, int line)
    {
        if (!_initialized) return;
        try
        {
            var sb = new StringBuilder();
            string ts       = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
            string shortFile = Path.GetFileNameWithoutExtension(file);
            sb.AppendLine($"[{ts}] [{level}] [{shortFile}.{member}:{line}] {msg}");

            if (ex != null)
            {
                sb.AppendLine($"           Exception : {ex.GetType().FullName}: {ex.Message}");
                // inner exceptions
                var inner = ex.InnerException;
                while (inner != null)
                {
                    sb.AppendLine($"           Inner     : {inner.GetType().FullName}: {inner.Message}");
                    inner = inner.InnerException;
                }
                sb.AppendLine($"           StackTrace:");
                foreach (var stackLine in (ex.StackTrace ?? "").Split('\n'))
                    sb.AppendLine($"             {stackLine.TrimEnd()}");
            }

            lock (_lock)
                File.AppendAllText(_logPath!, sb.ToString(), Encoding.UTF8);
        }
        catch { /* never throw from logger */ }
    }
}
