using System.Text.Json;
using System.Text.Json.Nodes;

namespace Yosuga.Core;

/// <summary>
/// Replaces a JSON state file (such as config\install-state.json) atomically. Readers like the launcher, the CLI
/// and antivirus scanners open the file without allowing deletion, which makes a replacement fail with
/// "access denied" or a sharing violation while they read; the replacement is retried until they finish.
/// </summary>
public static class StateFile
{
    private static readonly TimeSpan DefaultWait = TimeSpan.FromSeconds(5);

    public static void Write(string path, JsonObject state, TimeSpan? wait = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, state);
                file.Flush(flushToDisk: true);
            }
            Replace(temporary, path, wait ?? DefaultWait);
        }
        finally { File.Delete(temporary); }
    }

    private static void Replace(string source, string destination, TimeSpan wait)
    {
        var deadline = DateTime.UtcNow + wait;
        var delay = 10;
        while (true)
        {
            try
            {
                File.Move(source, destination, overwrite: true);
                return;
            }
            catch (Exception error) when (IsTransient(error) && DateTime.UtcNow < deadline)
            {
                Thread.Sleep(delay);
                delay = Math.Min(delay * 2, 100);
            }
        }
    }

    // ERROR_ACCESS_DENIED surfaces as UnauthorizedAccessException; ERROR_SHARING_VIOLATION (32) and
    // ERROR_LOCK_VIOLATION (33) as IOException.
    private static bool IsTransient(Exception error) =>
        error is UnauthorizedAccessException || error is IOException && (error.HResult & 0xFFFF) is 32 or 33;
}
