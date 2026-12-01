using System.Text.RegularExpressions;

namespace Yosuga.Core;

/// <summary>
/// Hands the installed server's failure code to the launcher. The server runs without a console and
/// outlives the launcher, so its standard error cannot be read; the code goes through a file in logs instead.
/// </summary>
public static partial class StartFailure
{
    /// <summary>The file whose first line is the failure code of the last server process that exited with an error.</summary>
    public static string PathFor(string root) => Path.Combine(root, "logs", "server-error.txt");

    /// <summary>Removes a record left by an earlier process so that it is not reported for the next launch.</summary>
    public static void Clear(string root)
    {
        var path = PathFor(root);
        if (File.Exists(path)) File.Delete(path);
    }

    /// <summary>Writes the error code (first line of the message) followed by the full exception for diagnosis.</summary>
    public static void Record(string root, Exception error)
    {
        var path = PathFor(root);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var code = error.Message.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "";
        File.WriteAllText(path, $"{code}\n{DateTimeOffset.Now:yyyy-MM-ddTHH:mm:ss.fffzzz}\n{error}\n");
    }

    /// <summary>Returns the recorded code when it is a defined code such as CONFIG_INVALID; otherwise null.</summary>
    public static string? ReadCode(string root)
    {
        var path = PathFor(root);
        if (!File.Exists(path)) return null;
        var code = File.ReadLines(path).FirstOrDefault()?.Trim();
        return code is not null && Code().IsMatch(code) ? code : null;
    }

    [GeneratedRegex("^[A-Z][A-Z0-9_]{2,63}$")]
    private static partial Regex Code();
}
