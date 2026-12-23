using Yosuga.Core;

namespace Yosuga.Tray;

internal static class TrayLog
{
    internal static void Info(string root, string text) => EventLog.Info(root, "tray", text);

    internal static void Error(string root, Exception error) => EventLog.Error(root, "tray", error);
}
