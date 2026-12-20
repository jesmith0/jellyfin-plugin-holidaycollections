# Holiday Meter for Jellyfin

Holiday movie scores and seasonal collections from [Is It a Holiday Movie?](https://isitaholidaymovie.com), right in your Jellyfin library.

> **Early development.** This version installs and has a settings page, but doesn't sync anything yet.

## What it will do

- Tag movies that voters agree are holiday movies, such as `Christmas movie`.
- Add shape tags that say *how* a movie belongs to a holiday, such as `Christmas vibes` or `Set at Christmas`.
- Keep one "In season" collection that follows the calendar: Halloween in October, Christmas in December.
- Link each movie to its page on isitaholidaymovie.com.
- Later: vote from any Jellyfin app by adding movies to a playlist.

It reads the site's public [holiday lists API](https://isitaholidaymovie.com/developers): it downloads one list per holiday and matches it to your movies by TMDb ID, so your library never leaves your server.

## Requirements

- Jellyfin 10.11
- Movies with TMDb IDs, which Jellyfin's default metadata provider adds

## Building

You need the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0).

```shell
dotnet build --configuration Release
```

Copy `Jellyfin.Plugin.HolidayMeter/bin/Release/net9.0/Jellyfin.Plugin.HolidayMeter.dll` into a folder named `HolidayMeter` in your server's `plugins` directory, then restart Jellyfin.

This project started from [jellyfin/jellyfin-plugin-template](https://github.com/jellyfin/jellyfin-plugin-template).

## License

GPLv3. See [LICENSE](LICENSE).
