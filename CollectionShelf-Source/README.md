# CollectionShelf

A Windows desktop app for saving accessible posts from a Patreon collection. Paste a collection link, review the post list and save the files you choose. Each collection has its own download history.

![CollectionShelf showing a fictional photography collection with selectable posts, a locked audio post and a video quality menu](docs/preview.png)

*The screenshot uses fictional posts. CollectionShelf is an independent project with no affiliation with Patreon or Plex.*

## Quick start

1. On **64-bit Windows** with **.NET Framework 4.8**, extract the project ZIP, open the `dist` folder and double-click `CollectionShelf.exe`. No build is required. If your copy contains only the source code, download the executable from a trusted release or [build it yourself](#build-and-test).
2. For video, install **FFmpeg and ffprobe** from a source you trust. Put `ffmpeg.exe` and `ffprobe.exe` in a `tools` folder beside the app, or add their folder to `PATH`. Restart the app and look for **Video tools ready**. The other file types work without these tools.
3. Paste a link such as `https://www.patreon.com/collection/123` or just the collection number. Select **Scan collection**. You can start with the member field empty.
4. If you have access to member posts, you can enter your own `session_id` in the masked field and scan again. **Treat it like a password.** Use only a trusted build. Never share the value, paste it into a support request or enter your account password here.
5. Choose the content type and output folder, then adjust the checkboxes. Select **Download selected**. Use **Open folder** to inspect the results. **Cancel** stops the current operation and keeps completed files.

Use CollectionShelf only to archive content or add it to your personal media library. Respect creator permissions and Patreon's terms. The app checks post access again before saving. A membership does not grant permission to redistribute creator content.

## How saving works

| Option | Behavior |
| --- | --- |
| All content | Saves supported files and the post body as plain UTF-8 text when present. |
| Videos | Saves supported direct video and unencrypted on-demand HLS streams. FFprobe checks the output. FFmpeg combines streamed tracks into MP4 without re-encoding. |
| Audio, Images, Attachments | Saves available individual files linked to each post. Files classified as attachments use the Attachments filter. |
| Post text | Converts the body to plain text. Formatting, embedded players and comments are omitted. |
| Up to 1080p, Up to 720p | Chooses the highest advertised HLS resolution within that limit. There is no upscaling. Direct files retain their original quality. |
| Best available | Chooses the highest advertised HLS resolution. |
| Plex TV naming | Saves video posts as episodes under a show and season folder. |

The table shows each post's main type. A post may contain several kinds of files, so the app checks for matching files when saving. Changing the content type, destination or naming options resets the selection. **Select unsaved** uses the history for the current options.

The default location is the user's Videos folder under `CollectionShelf`. Each collection and post folder includes its numeric ID. Files with unrecognized or executable extensions may receive a `.download` suffix. Treat all downloaded files as untrusted.

The app stages transfers in the output folder and keeps existing files intact. Leave room for both the stream tracks and the final video. If a post is marked **Partial**, hover over the status to see the error. Retry after fixing the problem. Completed files with matching paths and sizes can be reused. This check cannot detect same-size edits. To save another quality of the same video, use a different folder.

### Plex example

Turn on **Plex TV naming**, enter a show title and choose a season from 1 to 99. Choose the folder that contains your TV shows. A sample result is `Field Notes\Season 01\Field Notes - S01E01 - The first cut.mp4`.

The first batch assigns numbers to selected video posts from oldest to newest. Later additions get the next available number within this collection, show and season. If a post has multiple videos, later parts receive a part suffix. Numbering is local and may differ from a particular TV database. The app does not connect to your Plex server.

## Startup and privacy

- **Check this collection at startup** is off by default. When enabled, the app remembers one collection and checks its public listing on launch. It flags new post IDs after the first scan. Member-only visibility can require a manual scan with a fresh session. A startup scan never downloads media.
- The optional session stays in the current window until cleared or closed. The app sends it only to `www.patreon.com` for page and metadata requests. It does not inspect your browser, write the session to settings, pass it on the command line or include it in a video tool invocation.
- Local history in `%LOCALAPPDATA%\CollectionShelf\history` contains collection and post IDs, file paths, sizes and episode assignments. Opting in creates `startup.json` with the last collection ID and options. Uncheck the box to remove that preference.
- To reset all history, close the app and remove the local settings folder. This also resets Plex numbering. Keep your media in a separate folder.
- See [Security and issue reports](SECURITY.md) before sharing any diagnostics.

## Compatibility and troubleshooting

CollectionShelf uses Patreon's web responses. Their format and availability can change. Compatibility varies across creators and file hosts. A successful scan confirms that the post list was readable. Individual files can still be unavailable.

| What you see | What to do |
| --- | --- |
| Locked or access denied | Open the post on Patreon and confirm your access. If necessary, use your own current session and scan again. |
| Could not check Patreon | Check connectivity and the collection URL. If Patreon has limited requests, wait before trying again. |
| No matching files | Try All content or inspect the original post with **Open on Patreon**. |
| Video tools needed | Install both video tools, then reopen the app. |
| Existing files kept | The app found an existing name it could not verify for these settings. Use a new destination if another copy is needed. |
| Unsupported or protected stream | Watch through the original player. Encrypted streams, live streams, some playlist layouts and third-party embeds are outside the supported formats. |

## Build and test

From a Windows x64 machine with .NET Framework 4.8, open PowerShell in the extracted project folder and run the following command.

```powershell
.\build.ps1 -Test
```

The script uses the included Windows .NET Framework C# compiler and writes `dist\CollectionShelf.exe`. It also builds and runs offline checks using fictional data and a hidden desktop window. No account, browser, Node.js installation or package restore is needed. Run `.\build.ps1` to build the app alone. If local script execution is restricted, use a trusted release or the included Windows CI workflow.

For the optional media test, install FFmpeg and ffprobe on `PATH`, then run these commands from the same folder.

```powershell
[void][IO.Directory]::CreateDirectory((Join-Path $PWD 'dist'))
$env:SHELF_TEST_CLIP = Join-Path $PWD 'dist\sample.ts'
ffmpeg.exe -nostdin -n -v error -f lavfi -i 'color=size=320x180:rate=25:color=teal' -f lavfi -i 'sine=frequency=440:sample_rate=48000' -t 2 -c:v libx264 -pix_fmt yuv420p -c:a aac -f mpegts $env:SHELF_TEST_CLIP
.\build.ps1 -Test
Remove-Item Env:\SHELF_TEST_CLIP
```

This test supplies the generated clip through a simulated HLS transport and verifies that the app produces a playable MP4 with audio. Live Patreon requests and third-party services are outside the offline test suite.

For repository setup and release packaging, see [Publishing a release](docs/RELEASING.md).
