using System.Diagnostics;

namespace Yosuga.Core;

/// <summary>
/// Appends one entry to logs\&lt;component&gt;-&lt;UTC date&gt;.log. Starts and exits are recorded there so that a process
/// that was terminated from outside is recognizable: its start has no matching exit.
/// </summary>
public static class EventLog
{
    public static void Info(string root, string component, string text) => Append(root, component, 'I', text);

    public static void Error(string root, string component, Exception error) =>
        Append(root, component, 'E', error.ToString());

    private static void Append(string root, string component, char level, string text)
    {
        try
        {
            var directory = Path.Combine(root, "logs");
            Directory.CreateDirectory(directory);
            File.AppendAllText(Path.Combine(directory, $"{component}-{DateTime.UtcNow:yyyy-MM-dd}.log"),
                $"{DateTimeOffset.UtcNow:O} [{level}] {text}{Environment.NewLine}");
        }
        catch (Exception loggingError) when (loggingError is IOException or UnauthorizedAccessException)
        {
            // Logging must never stop the Tray or the server.
            Trace.TraceError("{0}; {1}", text, loggingError);
        }
    }
}
