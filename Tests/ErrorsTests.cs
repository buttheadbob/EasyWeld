using System;
using System.Collections.Generic;
using PluginSdk.Logging;
using Xunit;

namespace EasyWeld.Tests;

[Collection("Game")] // the log and the game's own state are shared
public sealed class ErrorsTests : IDisposable
{
    private readonly List<string> messages = [];
    private readonly Func<DateTime> clock = Errors.Now;
    private DateTime now = DateTime.UtcNow;

    public ErrorsTests()
    {
        Errors.Clear();
        Errors.Now = () => now;
        Logger.EntryEmitted += Listen;
    }

    public void Dispose()
    {
        Logger.EntryEmitted -= Listen;
        Errors.Now = clock;
        Errors.Clear();
    }

    private void Listen(LogEntry entry) => messages.Add(entry.Message);

    [Fact]
    public void AnErrorThatComesBackIsLoggedOnceAMinute()
    {
        for (int i = 0; i < 100; i++)
            Errors.Report("Test", new InvalidOperationException());
        Assert.Equal(["Test"], messages);

        Errors.Report("Test", new NotSupportedException()); // another error
        Assert.Equal(["Test", "Test"], messages);

        now += Errors.LogPause;
        Errors.Report("Test", new InvalidOperationException());
        Assert.Equal(["Test", "Test", "Test"], messages);
    }

    [Fact]
    public void AFullSuitCanTakeAPart() => Assert.True(FullSuit.IsSupported);
}
