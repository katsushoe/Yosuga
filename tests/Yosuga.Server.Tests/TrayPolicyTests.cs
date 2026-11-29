using Xunit;
using Yosuga.Core;

namespace Yosuga.Server.Tests;

public sealed class TrayPolicyTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("yosuga-logs-").FullName;
    private static readonly DateTimeOffset T0 = new(2026, 11, 29, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ThirdFailureWithinFiveMinutesDisablesRestart()
    {
        var policy = new RestartPolicy();
        Assert.True(policy.RecordFailure(T0));
        Assert.True(policy.RecordFailure(T0.AddMinutes(2)));
        Assert.False(policy.RecordFailure(T0.AddMinutes(4).AddSeconds(59)));
        Assert.True(policy.Disabled);
        Assert.False(policy.RecordFailure(T0.AddMinutes(30)));
    }

    [Fact]
    public void FailuresOlderThanWindowAreDropped()
    {
        var policy = new RestartPolicy();
        Assert.True(policy.RecordFailure(T0));
        Assert.True(policy.RecordFailure(T0.AddMinutes(3)));
        // The first failure is exactly five minutes old and leaves the window.
        Assert.True(policy.RecordFailure(T0.AddMinutes(5)));
        Assert.False(policy.RecordFailure(T0.AddMinutes(6)));
    }

    [Fact]
    public void ManualStartResetsPolicy()
    {
        var policy = new RestartPolicy();
        policy.RecordFailure(T0);
        policy.RecordFailure(T0);
        policy.RecordFailure(T0);
        policy.Reset();
        Assert.False(policy.Disabled);
        Assert.True(policy.RecordFailure(T0.AddSeconds(1)));
        Assert.True(policy.RecordFailure(T0.AddSeconds(2)));
    }

    [Fact]
    public void DeletesOnlyExpiredLogFiles()
    {
        var now = new DateTime(2026, 11, 29, 0, 0, 0, DateTimeKind.Utc);
        string Create(string name, DateTime written)
        {
            var path = Path.Combine(root, name);
            File.WriteAllText(path, "x");
            File.SetLastWriteTimeUtc(path, written);
            return path;
        }
        var old = Create("tray-2026-10-01.log", now.AddDays(-31));
        var boundary = Create("server-2026-10-30.log", now.AddDays(-30));
        var fresh = Create("proxy-2026-11-28.log", now.AddDays(-1));
        var other = Create("settings.json", now.AddDays(-90));

        Assert.Equal(1, LogRetention.DeleteExpired(root, now));
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(boundary));
        Assert.True(File.Exists(fresh));
        Assert.True(File.Exists(other));
        Assert.Equal(0, LogRetention.DeleteExpired(Path.Combine(root, "missing"), now));
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
}
