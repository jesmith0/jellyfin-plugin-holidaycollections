using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.HolidayCollections.Sync;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.HolidayCollections.Tests;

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
    [InlineData("0.1.3.0")]
    [InlineData(null)]
    public async Task RemembersWhichVersionFinishedASync(string? version)
    {
        await new SyncLedger { CompletedBy = version }.SaveAsync(LedgerPath, CancellationToken.None);

        Assert.Equal(version, (await SyncLedger.LoadAsync(LedgerPath, NullLogger.Instance, CancellationToken.None)).CompletedBy);
    }

    [Fact]
    public async Task NoLedgerOrOneFromAnOlderVersionIsntFinished()
    {
        Assert.Null((await SyncLedger.LoadAsync(LedgerPath, NullLogger.Instance, CancellationToken.None)).CompletedBy);

        Directory.CreateDirectory(_dir);
        await File.WriteAllTextAsync(LedgerPath, "{\"Tags\":{},\"CollectionId\":null,\"Completed\":true}");
        Assert.Null((await SyncLedger.LoadAsync(LedgerPath, NullLogger.Instance, CancellationToken.None)).CompletedBy);
    }

    [Fact]
    public async Task UninstallingForgetsTheSyncButKeepsTheTags()
    {
        SyncLedger.ForgetCompleted(LedgerPath);
        Assert.False(File.Exists(LedgerPath));

        var movie = Guid.NewGuid();
        var ledger = new SyncLedger { CompletedBy = "0.1.3.0", CollectionId = Guid.NewGuid() };
        ledger.Tags[movie] = ["Christmas movie"];
        await ledger.SaveAsync(LedgerPath, CancellationToken.None);
        SyncLedger.ForgetCompleted(LedgerPath);

        var loaded = await SyncLedger.LoadAsync(LedgerPath, NullLogger.Instance, CancellationToken.None);
        Assert.Null(loaded.CompletedBy);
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

    [Fact]
    public async Task ItsTagsAreOnlyRecognizedWhenTheRecordIsMissingOrDamaged()
    {
        var movie = Guid.NewGuid();
        string[] tags = ["heist", "iiahm: christmas movie", "iiahm: my own"];
        var recognized = new HashSet<string> { "iiahm: christmas movie", "iiahm: christmas vibes" };
        Task<SyncLedger> Load() => SyncLedger.LoadAsync(LedgerPath, NullLogger.Instance, CancellationToken.None);

        var missing = await Load();
        missing.Recognize(movie, tags, recognized);
        Assert.Equal(["iiahm: christmas movie"], missing.Tags[movie]);

        await new SyncLedger().SaveAsync(LedgerPath, CancellationToken.None);
        var intact = await Load();
        intact.Recognize(movie, tags, recognized);
        Assert.Empty(intact.Tags);

        await File.WriteAllTextAsync(LedgerPath, "not json");
        var damaged = await Load();
        damaged.Recognize(movie, tags, recognized);
        Assert.Equal(["iiahm: christmas movie"], damaged.Tags[movie]);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }
}
