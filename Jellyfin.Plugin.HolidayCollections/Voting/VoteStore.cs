using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.HolidayCollections.Voting;

/// <summary>
/// Keeps <see cref="VoteState"/> in the plugin's data folder. It holds people's keys, so it's kept out of the plugin's
/// settings, which the dashboard shows to admins. On Linux and macOS only the server's own account can read the file; on
/// Windows it's as private as the rest of Jellyfin's data folder.
/// </summary>
public sealed class VoteStore : IDisposable
{
    private static readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

    private readonly ILogger<VoteStore> _logger;
    private readonly string? _path;
    private readonly SemaphoreSlim _loadLock = new(1, 1);
    private VoteState? _state;

    /// <summary>
    /// Initializes a new instance of the <see cref="VoteStore"/> class.
    /// </summary>
    /// <param name="logger">The logger.</param>
    public VoteStore(ILogger<VoteStore> logger)
    {
        _logger = logger;
    }

    internal VoteStore(ILogger<VoteStore> logger, string path)
        : this(logger)
    {
        _path = path;
    }

    // Gets the lock to hold while changing the state and saving it.
    internal SemaphoreSlim Lock { get; } = new(1, 1);

    private string FilePath => _path ?? Path.Join((Plugin.Instance ?? throw new InvalidOperationException("Holiday Collections isn't loaded")).DataFolderPath, "votes.json");

    /// <inheritdoc />
    public void Dispose()
    {
        Lock.Dispose();
        _loadLock.Dispose();
    }

    // Gets the state, read from disk the first time.
    internal async Task<VoteState> GetAsync(CancellationToken cancellationToken)
    {
        if (_state is not null)
        {
            return _state;
        }

        await _loadLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return _state ??= await LoadAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _loadLock.Release();
        }
    }

    // Saves the state. Call with Lock held.
    internal async Task SaveAsync()
    {
        if (_state is null)
        {
            return;
        }

        var path = FilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Written beside the old file first, so a crash mid-write can't lose people's links
        var temp = path + ".tmp";
        File.Delete(temp);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Options = FileOptions.Asynchronous };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        var stream = new FileStream(temp, options);
        await using (stream.ConfigureAwait(false))
        {
            await JsonSerializer.SerializeAsync(stream, _state, _jsonOptions, CancellationToken.None).ConfigureAwait(false);
        }

        File.Move(temp, path, overwrite: true);
    }

    private async Task<VoteState> LoadAsync(CancellationToken cancellationToken)
    {
        var path = FilePath;
        if (!File.Exists(path))
        {
            return new VoteState();
        }

        try
        {
            var stream = File.OpenRead(path);
            await using (stream.ConfigureAwait(false))
            {
                return await JsonSerializer.DeserializeAsync<VoteState>(stream, _jsonOptions, cancellationToken).ConfigureAwait(false)
                    ?? throw new JsonException("The file is empty");
            }
        }
        catch (JsonException ex)
        {
            // People link again, and their playlists are picked up where they were
            var aside = $"{path}.damaged-{DateTime.UtcNow:yyyyMMddHHmmss}";
            File.Move(path, aside, overwrite: true);
            _logger.LogWarning(ex, "Holiday Collections' record of linked accounts was damaged, so it was moved to {Aside}. People who vote need to link again.", aside);
            return new VoteState();
        }
    }
}
