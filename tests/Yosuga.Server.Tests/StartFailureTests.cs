using Xunit;
using Yosuga.Core;

namespace Yosuga.Server.Tests;

public sealed class StartFailureTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("yosuga-start-").FullName;

    [Fact]
    public void ReadCode_AfterRecordOfDefinedCode_ReturnsCode()
    {
        StartFailure.Record(root, new InvalidOperationException("CONFIG_INVALID"));
        Assert.Equal("CONFIG_INVALID", StartFailure.ReadCode(root));
        Assert.Contains("InvalidOperationException", File.ReadAllText(StartFailure.PathFor(root)));
    }

    [Fact]
    public void ReadCode_WhenMessageIsNotCode_ReturnsNull()
    {
        StartFailure.Record(root, new IOException("Failed to bind to address http://127.0.0.1:1."));
        Assert.Null(StartFailure.ReadCode(root));
    }

    [Fact]
    public void ReadCode_AfterClear_ReturnsNull()
    {
        StartFailure.Record(root, new InvalidOperationException("DATABASE_MISSING"));
        StartFailure.Clear(root);
        StartFailure.Clear(root);
        Assert.Null(StartFailure.ReadCode(root));
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
}
