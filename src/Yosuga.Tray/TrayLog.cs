using System.Diagnostics;

namespace Yosuga.Tray;

internal static class TrayLog
{
    internal static void Error(string root, Exception error)
    {
        try
        {
            var directory = Path.Combine(root, "logs");
            Directory.CreateDirectory(directory);
            File.AppendAllText(Path.Combine(directory, $"tray-{DateTime.UtcNow:yyyy-MM-dd}.log"),
                $"{DateTimeOffset.UtcNow:O} [E] {error}{Environment.NewLine}");
        }
        catch (Exception loggingError) when (loggingError is IOException or UnauthorizedAccessException)
        {
            Trace.TraceError("{0}; {1}", error, loggingError);
        }
    }
}
