using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.HolidayCollections.Sync;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharp;
using Xunit;

namespace Jellyfin.Plugin.HolidayCollections.Tests;

public sealed class SeasonArtworkTests : IDisposable
{
    private static readonly ImageType[] _kinds = [ImageType.Logo, ImageType.Primary, ImageType.Thumb, ImageType.Backdrop];

    private readonly string _dir = Directory.CreateTempSubdirectory("hm-season-").FullName;
    private readonly BoxSet _collection;
    private readonly List<BaseItem> _movies;
    private readonly SeasonArtwork _artwork;
    private int _saves;
    private int _failAt = -1;
    private Exception _failure = new IOException("Disk full");

    public SeasonArtworkTests()
    {
        var paths = Fake.Of<IServerApplicationPaths>((_, _) => Path.Join(_dir, "internal"));
        BaseItem.ConfigurationManager = Fake.Of<IServerConfigurationManager>((_, _) => paths);
        BaseItem.LibraryManager = Fake.Of<ILibraryManager>((m, _) => m.ReturnType == typeof(Task) ? Task.CompletedTask : null);
        BaseItem.FileSystem = Fake.Of<IFileSystem>((m, a) =>
        {
            if (m.Name == nameof(IFileSystem.DeleteFile))
            {
                File.Delete((string)a[0]!);
            }

            return m.ReturnType == typeof(DateTime) ? File.GetLastWriteTimeUtc((string)a[0]!) : null;
        });

        _collection = new BoxSet { Id = Guid.NewGuid(), Path = Directory.CreateDirectory(Path.Join(_dir, "box")).FullName };
        _movies = Enumerable.Range(0, 5).Select(i => (BaseItem)new Movie { Id = Guid.NewGuid(), Name = $"Movie {i}" }).ToList();
        for (var i = 0; i < _movies.Count; i++)
        {
            Give(_movies[i], ImageType.Primary, Image((byte)(40 * i)));
            Give(_movies[i], ImageType.Backdrop, Image((byte)((40 * i) + 20)));
        }

        _artwork = new SeasonArtwork(Fake.Of<IProviderManager>(Save), NullLogger<SeasonArtwork>.Instance);
    }

    [Fact]
    public async Task SetsEveryKindOnceAndThenLeavesThem()
    {
        await ApplyAsync();
        Assert.Equal([1, 1, 1, 4], Counts());

        var saves = _saves;
        await ApplyAsync();
        Assert.Equal(saves, _saves);
    }

    // Seven images are saved: logo, poster, thumb and four backdrops
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARunCutShortAtAnyImageIsFinishedByTheNext(bool cancelled)
    {
        _failure = cancelled ? new OperationCanceledException() : new IOException("Disk full");
        for (var replacing = 0; replacing < 2; replacing++)
        {
            for (var at = 0; at < 7; at++)
            {
                var holiday = $"Holiday {replacing}{at}";
                if (replacing == 1)
                {
                    await ApplyAsync();
                    foreach (var movie in _movies)
                    {
                        Touch(movie);
                    }
                }
                else
                {
                    Clear();
                }

                (_saves, _failAt) = (0, at);
                var error = await Record.ExceptionAsync(() => ApplyAsync(holiday));
                Assert.Equal(cancelled, error is OperationCanceledException);

                _failAt = -1;
                await ApplyAsync(holiday);
                Assert.Equal([1, 1, 1, 4], Counts());
                _saves = 0;
                await ApplyAsync(holiday);
                Assert.Equal(0, _saves);
            }
        }
    }

    [Fact]
    public async Task AnImageSomeonePickedAfterACutShortRunIsLeftAlone()
    {
        _failAt = 1;
        await ApplyAsync();
        _failAt = -1;
        var own = Image(250);
        Give(_collection, ImageType.Primary, own);

        await ApplyAsync();

        Assert.Equal(own, _collection.GetImageInfo(ImageType.Primary, 0).Path);
    }

    [Fact]
    public async Task ImagesWithNothingToMakeThemFromGoAndComeBack()
    {
        await ApplyAsync();
        var bare = _movies.Select(m => (BaseItem)new Movie { Id = m.Id, ImageInfos = m.GetImages(ImageType.Primary).ToArray() }).ToList();

        await _artwork.ApplyAsync(_collection, ["Thanksgiving"], bare, CollectionRecord.Load(_collection.Path), CancellationToken.None);
        Assert.Equal([1, 1, 0, 0], Counts());

        await ApplyAsync();
        Assert.Equal([1, 1, 1, 4], Counts());
    }

    [Fact]
    public async Task SomeonesOwnImageStaysWithNothingToMakeOneFrom()
    {
        await ApplyAsync();
        var own = Image(250);
        _collection.RemoveImages(_collection.GetImages(ImageType.Thumb).ToList());
        Give(_collection, ImageType.Thumb, own);

        await _artwork.ApplyAsync(_collection, ["Thanksgiving"], [], CollectionRecord.Load(_collection.Path), CancellationToken.None);

        Assert.Equal([1, 0, 1, 0], Counts());
        Assert.Equal(own, _collection.GetImageInfo(ImageType.Thumb, 0).Path);
    }

    [Fact]
    public async Task UnreadableImagesArePassedOver()
    {
        // Cut off halfway, and not an image at all
        var poster = _movies[0].GetImageInfo(ImageType.Primary, 0).Path;
        await File.WriteAllBytesAsync(poster, (await File.ReadAllBytesAsync(poster))[..^400]);
        await File.WriteAllTextAsync(_movies[0].GetImageInfo(ImageType.Backdrop, 0).Path, "<svg/>");

        await ApplyAsync();

        Assert.Equal([1, 1, 1, 4], Counts());
        using var made = SKBitmap.Decode(_collection.GetImageInfo(ImageType.Primary, 0).Path);
        Assert.InRange(made.GetPixel(20, 20).Red, 25, 55);
        Assert.InRange(made.GetPixel(980, 1480).Red, 145, 175);

        _saves = 0;
        await ApplyAsync();
        Assert.Equal(0, _saves);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static void Give(BaseItem item, ImageType kind, string path) => item.AddImage(new ItemImageInfo { Path = path, Type = kind });

    private static void Touch(BaseItem movie)
    {
        foreach (var path in new[] { ImageType.Primary, ImageType.Backdrop }.Select(k => movie.GetImageInfo(k, 0).Path))
        {
            File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddSeconds(1));
        }
    }

    private Task ApplyAsync(string holiday = "Christmas") => _artwork.ApplyAsync(_collection, [holiday], _movies, CollectionRecord.Load(_collection.Path), CancellationToken.None);

    private int[] Counts() => _kinds.Select(k => _collection.GetImages(k).Count(i => File.Exists(i.Path))).ToArray();

    private void Clear()
    {
        _collection.ImageInfos = [];
        Directory.Delete(_collection.Path, recursive: true);
        Directory.CreateDirectory(_collection.Path);
    }

    // As Jellyfin's does, in the collection's folder
    private object? Save(System.Reflection.MethodInfo method, object?[] args)
    {
        Assert.Equal(nameof(IProviderManager.SaveImage), method.Name);
        if (_saves++ == _failAt)
        {
            return Task.FromException(_failure);
        }

        var path = Path.Join(_collection.Path, $"{args[3]}{args[4]}");
        using (var file = File.Create(path))
        {
            ((Stream)args[1]!).CopyTo(file);
        }

        Give(_collection, (ImageType)args[3]!, path);
        return Task.CompletedTask;
    }

    private string Image(byte red)
    {
        using var bitmap = new SKBitmap(100, 150);
        for (var y = 0; y < 150; y++)
        {
            for (var x = 0; x < 100; x++)
            {
                bitmap.SetPixel(x, y, new SKColor(red, (byte)(x * y % 251), (byte)((x + y) % 251)));
            }
        }

        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var path = Path.Join(_dir, Guid.NewGuid().ToString("N") + ".png");
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }
}
