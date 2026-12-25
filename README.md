# Holiday Collections for Jellyfin

Holiday movie scores and seasonal collections from [Is It a Holiday Movie?](https://isitaholidaymovie.com), right in your Jellyfin library.

> **Early development.** Version 0.1: holiday tags, specialty tags, the "Seasonal" collection, site links and voting work.

## What it does

- **Tags** movies that count for a holiday, such as `iiahm: christmas movie`, so you can filter and sort by them in any Jellyfin app.
- Adds **specialty tags** that say *how* a movie relates to a holiday, even one that doesn't count for it:
  - `iiahm: technically christmas`: the holiday is on screen, but the movie doesn't feel festive. Die Hard, Batman Returns, Iron Man 3.
  - `iiahm: halloween vibes`: the movie feels like the holiday without showing it or being about it. Ghostbusters, Corpse Bride, Sleepy Hollow.
- Starts its tags with `iiahm:`, short for Is It a Holiday Movie?, so they can't be mixed up with your own. You can change or remove that under **Tag prefix** in the settings, and the tags change at the next sync.
- Keeps one **"Seasonal" collection** that follows the calendar, such as `Seasonal: Christmas` in December. It goes away when no holiday is coming up. Its poster, backdrops and thumb are made from the images of its top movies, and it has its own logo. If you change or remove one of these images, the plugin leaves that one alone.
  - Movies you add to it stay, and ones you take out stay out, until the holiday is over, even if you replace their files. The same goes for its description if you change it.
  - It has the strictest rating of the movies in it, so people whose parental limit is lower don't see it. They still find the other movies by their tags. If you block unrated movies for someone, they can still see the collection, but not the unrated movies in it; its images leave those out.
- **Links** each movie to its page on isitaholidaymovie.com, beside the IMDb and TMDB links.

It uses every holiday on the site, including ones the site adds later, except any you turn off; or you can pick only the holidays you want. Turning a holiday off removes the tags Holiday Collections added for it.

A movie counts when at least 60% of voters agree, once it has 5 or more votes. With fewer votes, a holiday score of 70 or more from people's answers counts instead; a score that's only an AI estimate never does. You can change all of these in the plugin's settings.

Specialty tags come from the site's five-part holiday score: how much the holiday shows on screen, whether the story needs it, and whether the movie feels like it. Most of those scores are AI estimates until enough people answer the site's questions, and voters' answers replace the estimates as they come in. They describe what a movie is like rather than claim it counts for the holiday, so they use the estimates. Each kind has its own switch in the settings, separate from the holiday tags, so you can keep any mix.

It syncs once when Jellyfin first starts after installing or updating it, then daily at 3 AM and after each library scan. To sync now, run **Sync holiday lists** under Dashboard → Scheduled Tasks.

### It only changes what it added

The plugin keeps a record of the tags and the collection it added, and only ever removes those. A tag that was there first stays yours, even if it's the same as one the plugin uses, but one the plugin added is removed when the movie stops counting, even if you wanted it too. If the record is ever lost, the plugin finds its own tags again by their prefix, and can't tell ones you typed exactly the same from its own. A movie whose Tags field is locked is left alone. If the site can't be reached, the sync stops before changing anything.

## Voting from Jellyfin

Anyone on your server can vote on isitaholidaymovie.com from any Jellyfin app, by adding movies to a playlist. Each person votes as themselves, with their own account on the site.

1. Send people the address under **Voting** in the plugin's settings. It's your server's address followed by `/HolidayCollections/Link`.
2. They open it in a browser where they're signed in to Jellyfin, and link their account. Your server gets a key that can only vote, never their password.
3. While a holiday is in season, they have two private playlists, such as `🎄 Vote: a Christmas movie` and `🎄 Vote: not a Christmas movie`. The one they add a movie to is their answer.

Adding a movie to the other playlist changes the vote, and taking it out takes the vote back. Deleting a movie from your library, or a whole voting playlist, doesn't take back any votes. Votes are sent every 15 minutes; to send them now, run **Send votes** under Scheduled Tasks.

The playlists appear when a holiday's season starts and go away a week after the holiday. The votes stay on the site. People can unlink on the same page, or on their profile on the site, and you can unlink anyone in the settings. People's keys only ever go to the site they came from, so if you change the Site setting, votes wait until it's changed back. If a link stops working, votes that weren't sent yet wait up to 30 days after the season for the person to link again.

## What it sends

It reads the site's public [holiday lists API](https://isitaholidaymovie.com/developers): it downloads one list per holiday and matches it to your movies by TMDb ID, so your library never leaves your server.

Voting sends only what people choose to send: the TMDb ID of each movie they vote on, the holiday and their answer. Linking also sends their Jellyfin user name and your server's name, so they can recognise the link on their profile. Their keys are kept in the plugin's data folder, and are never shown. On Linux and macOS only the server's own account can read that file; on Windows it has the same permissions as the rest of Jellyfin's data folder.

## Installing

1. In Jellyfin, go to **Dashboard → Plugins → Repositories** (in some versions, **Catalog** and then the ⚙️ button) and add a repository:
   - Name: `Holiday Collections`
   - URL: `https://github.com/jesmith0/jellyfin-plugin-holidaycollections/releases/latest/download/manifest.json`
2. Find **Holiday Collections** in the catalog under Metadata and install it.
3. Restart Jellyfin. The first sync runs by itself once it's back up.

Updates appear in the same catalog.

## Requirements

- Jellyfin 10.11
- Movies with TMDb IDs, which Jellyfin's default metadata provider adds

## Building

You need the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0).

```shell
dotnet build --configuration Release
dotnet test --configuration Release
```

To try a build without releasing it, copy `Jellyfin.Plugin.HolidayCollections/bin/Release/net9.0/Jellyfin.Plugin.HolidayCollections.dll` into a folder named `HolidayCollections` in your server's `plugins` directory, then restart Jellyfin.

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
