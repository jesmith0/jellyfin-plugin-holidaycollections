# Holiday Meter for Jellyfin

Holiday movie scores and seasonal collections from [Is It a Holiday Movie?](https://isitaholidaymovie.com), right in your Jellyfin library.

> **Early development.** Version 0.1: holiday tags, specialty tags, the "In season" collection and site links work. Voting is still to come.

## What it does

- **Tags** movies that count for a holiday, such as `Christmas movie`, so you can filter and sort by them in any Jellyfin app.
- Adds **specialty tags** that say *how* a movie relates to a holiday, even one that doesn't count for it:
  - `Technically Christmas`: the holiday is on screen, but the movie doesn't feel festive. Die Hard, Batman Returns, Iron Man 3.
  - `Halloween vibes`: the movie feels like the holiday without showing it or being about it. Ghostbusters, Corpse Bride, Sleepy Hollow.
- Keeps one **"In season" collection** that follows the calendar, such as `In season: Christmas` in December. It goes away when no holiday is coming up.
- **Links** each movie to its page on isitaholidaymovie.com, beside the IMDb and TMDB links.

It uses every holiday on the site, including ones the site adds later, except any you turn off; or you can pick only the holidays you want. Turning a holiday off removes the tags Holiday Meter added for it.

A movie counts when at least 60% of voters agree, once it has 5 or more votes. With fewer votes, a holiday score of 70 or more from people's answers counts instead; a score that's only an AI estimate never does. You can change all of these in the plugin's settings.

Specialty tags come from the site's five-part holiday score: how much the holiday shows on screen, whether the story needs it, and whether the movie feels like it. Most of those scores are AI estimates until enough people answer the site's questions, and voters' answers replace the estimates as they come in. They describe what a movie is like rather than claim it counts for the holiday, so they use the estimates. Each kind has its own switch in the settings, separate from the holiday tags, so you can keep any mix.

It syncs daily at 3 AM and after each library scan. To sync now, run **Sync holiday lists** under Dashboard → Scheduled Tasks.

### It only changes what it added

The plugin keeps a record of the tags and the collection it added, and only ever removes those. A tag you typed yourself stays, even if it's the same as one the plugin uses. A movie whose Tags field is locked is left alone. If the site can't be reached, the sync stops before changing anything.

## Still to come

- Voting from any Jellyfin app by adding movies to a playlist.

It reads the site's public [holiday lists API](https://isitaholidaymovie.com/developers): it downloads one list per holiday and matches it to your movies by TMDb ID, so your library never leaves your server.

## Installing

1. In Jellyfin, go to **Dashboard → Plugins → Repositories** (in some versions, **Catalog** and then the ⚙️ button) and add a repository:
   - Name: `Holiday Meter`
   - URL: `https://github.com/jesmith0/jellyfin-plugin-holidaymeter/releases/latest/download/manifest.json`
2. Find **Holiday Meter** in the catalog under Metadata and install it.
3. Restart Jellyfin.

Updates appear in the same catalog. The first sync runs after the next library scan; to sync now, run **Sync holiday lists** under Scheduled Tasks.

## Requirements

- Jellyfin 10.11
- Movies with TMDb IDs, which Jellyfin's default metadata provider adds

## Building

You need the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0).

```shell
dotnet build --configuration Release
dotnet test --configuration Release
```

To try a build without releasing it, copy `Jellyfin.Plugin.HolidayMeter/bin/Release/net9.0/Jellyfin.Plugin.HolidayMeter.dll` into a folder named `HolidayMeter` in your server's `plugins` directory, then restart Jellyfin.

## Releasing

1. In `build.yaml`, set `version` to the new version, with four parts (`0.2.0.0`), and write its `changelog`.
2. Merge that to `master`, then tag it with three parts and push the tag:

   ```shell
   git tag v0.2.0
   git push origin v0.2.0
   ```

The release workflow tests and builds the plugin, then publishes a GitHub release with the plugin's zip and a new `manifest.json`. That manifest lists the new version and every earlier one, and the repository URL above always serves the latest release's copy.

This project started from [jellyfin/jellyfin-plugin-template](https://github.com/jellyfin/jellyfin-plugin-template).

## License

GPLv3. See [LICENSE](LICENSE).
