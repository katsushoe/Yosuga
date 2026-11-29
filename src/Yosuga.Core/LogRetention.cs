namespace Yosuga.Core;

public static class LogRetention
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);

    /// <summary>
    /// Deletes *.log files directly under <paramref name="directory"/> last written before
    /// <paramref name="utcNow"/> minus <see cref="MaxAge"/>. Files in use or otherwise not deletable are kept.
    /// </summary>
    public static int DeleteExpired(string directory, DateTime utcNow)
    {
        if (!Directory.Exists(directory)) return 0;
        var deleted = 0;
        foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*.log", SearchOption.TopDirectoryOnly))
        {
            if (utcNow - file.LastWriteTimeUtc <= MaxAge) continue;
            try
            {
                file.Delete();
                deleted++;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // A log still held open by another component is retried at the next Tray start.
            }
        }
        return deleted;
    }
}
