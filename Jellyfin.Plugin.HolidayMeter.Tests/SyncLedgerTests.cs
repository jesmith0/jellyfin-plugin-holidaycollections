using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.HolidayMeter.Sync;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.HolidayMeter.Tests;

public sealed class SyncLedgerTests : IDisposable
{
    private readonly string _dir = Path.Join(Path.GetTempPath(), "hm-ledger-" + Guid.NewGuid().ToString("N"));

    private string LedgerPath => Path.Join(_dir, "ledger.json");

    [Fact]
    public async Task SavesAndLoads()
    {
        var movie = Guid.NewGuid();
        var ledger = new SyncLedger { CollectionId = Guid.NewGuid() };
        ledger.Tags[movie] = ["Christmas movie"];
        await ledger.SaveAsync(LedgerPath, CancellationToken.None);

        var loaded = await SyncLedger.LoadAsync(LedgerPath, NullLogger.Instance, CancellationToken.None);
        Assert.Equal(ledger.CollectionId, loaded.CollectionId);
        Assert.Equal(["Christmas movie"], loaded.Tags[movie]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RemembersWhetherASyncFinished(bool completed)
    {
        await new SyncLedger { Completed = completed }.SaveAsync(LedgerPath, CancellationToken.None);

        Assert.Equal(completed, (await SyncLedger.LoadAsync(LedgerPath, NullLogger.Instance, CancellationToken.None)).Completed);
    }

    [Fact]
    public async Task NoLedgerOrOneFromBeforeTheMarkIsntFinished()
    {
        Assert.False((await SyncLedger.LoadAsync(LedgerPath, NullLogger.Instance, CancellationToken.None)).Completed);

        Directory.CreateDirectory(_dir);
        await File.WriteAllTextAsync(LedgerPath, "{\"Tags\":{},\"CollectionId\":null}");
        Assert.False((await SyncLedger.LoadAsync(LedgerPath, NullLogger.Instance, CancellationToken.None)).Completed);
    }

    [Fact]
    public async Task UninstallingForgetsTheSyncButKeepsTheTags()
    {
        SyncLedger.ForgetCompleted(LedgerPath);
        Assert.False(File.Exists(LedgerPath));

        var movie = Guid.NewGuid();
        var ledger = new SyncLedger { Completed = true, CollectionId = Guid.NewGuid() };
        ledger.Tags[movie] = ["Christmas movie"];
        await ledger.SaveAsync(LedgerPath, CancellationToken.None);
        SyncLedger.ForgetCompleted(LedgerPath);

        var loaded = await SyncLedger.LoadAsync(LedgerPath, NullLogger.Instance, CancellationToken.None);
        Assert.False(loaded.Completed);
        Assert.Equal(ledger.CollectionId, loaded.CollectionId);
        Assert.Equal(["Christmas movie"], loaded.Tags[movie]);
        Assert.Single(Directory.GetFiles(_dir));
    }

    [Theory]
    [InlineData("{\"Tags\":{\"8051156e")] // cut off mid-write
    [InlineData("null")]
    [InlineData("not json")]
    public async Task ADamagedLedgerIsSetAsideNotFatal(string contents)
    {
        Directory.CreateDirectory(_dir);
        await File.WriteAllTextAsync(LedgerPath, contents);

        var loaded = await SyncLedger.LoadAsync(LedgerPath, NullLogger.Instance, CancellationToken.None);

        Assert.Empty(loaded.Tags);
        Assert.False(File.Exists(LedgerPath));
        var aside = Assert.Single(Directory.GetFiles(_dir, "ledger.json.damaged-*"));
        Assert.Equal(contents, await File.ReadAllTextAsync(aside));
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }
}
