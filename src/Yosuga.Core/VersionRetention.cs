namespace Yosuga.Core;

/// <summary>
/// 更新完了後に残す版ディレクトリを現行版と1つ前の版に限定する（SPEC「更新と中断復旧」手順7）。
/// </summary>
public static class VersionRetention
{
    /// <summary>
    /// <c>app</c> 直下の版ディレクトリのうち <paramref name="current"/> と <paramref name="previous"/> 以外を削除し、
    /// <c>updates</c> 直下の DB 移行証跡（<c>*.db-ready</c>）も削除する。版名として正規でないディレクトリやファイルには触れない。
    /// 更新状態が Idle のとき（更新処理が証跡や版ディレクトリを必要としないとき）だけ呼び出す。
    /// </summary>
    /// <returns>削除できなかった項目の例外。使用中などで残った項目は次回の Idle 到達時に再試行される。</returns>
    public static IReadOnlyList<Exception> Prune(string root, string current, string? previous)
    {
        var failures = new List<Exception>();
        var app = new DirectoryInfo(Path.Combine(root, "app"));
        if (app.Exists)
        {
            foreach (var directory in app.EnumerateDirectories())
            {
                var name = directory.Name;
                if (!Version.TryParse(name, out var parsed) || parsed.ToString() != name ||
                    name == current || name == previous)
                    continue;
                Try(failures, () => directory.Delete(recursive: true));
            }
        }
        var updates = new DirectoryInfo(Path.Combine(root, "updates"));
        if (updates.Exists)
        {
            foreach (var proof in updates.EnumerateFiles("*.db-ready", SearchOption.TopDirectoryOnly))
                Try(failures, proof.Delete);
        }
        return failures;
    }

    private static void Try(List<Exception> failures, Action delete)
    {
        try { delete(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { failures.Add(error); }
    }
}
