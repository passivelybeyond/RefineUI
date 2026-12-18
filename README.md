<div align="center">
  <img src="RefineUI/Assets/Refine.png" width="104" height="104" alt="Refine icon" />
  <h1>Refine</h1>
  <p>Minimal Windows media downloader built on .NET 10, WPF-UI (Mica), and yt-dlp.</p>
  <p>
    <a href="https://github.com/passivelybeyond/RefineUI/releases/latest">Latest Release</a> ·
    <a href="#features">Features</a> ·
    <a href="#supported-sites">Supported Sites</a> ·
    <a href="#build-from-source">Build</a>
  </p>
</div>

## Install

Download from **[Releases](https://github.com/passivelybeyond/RefineUI/releases/latest)**:

- **Installer:** `RefineSetup.exe` (recommended, per-user, automatic delta updates via Velopack)
- **Portable:** `Refine-<version>-win-x64-portable.zip` (extract and run `Refine.exe`, shows a banner when a new release is available)

On first launch, Refine downloads and verifies `yt-dlp`, `FFmpeg`/`ffprobe`, and `Deno` into `%LocalAppData%\Refine\tools\`.

## Features

- Simple default flow: paste or drop a link, preview, pick format/quality, download.
- Portrait-safe quality sorting (`-S res:<q>` keeps `1080×1920` TikToks and Shorts crisp).
- Video formats: `MP4 (H.264)`, `MP4 (Best)`, `MKV`, `WebM`.
- Audio formats: `MP3`, `M4A`, `FLAC`, `WAV`, `Opus`.
- Optional FFmpeg re-encoding (in **Extras & Clip**): **H.264**, **H.265/HEVC**, **AV1**, **DNxHR HQ (MOV)**, and **ProRes 422 (MOV)** with optional GPU acceleration (`NVENC`, `QSV`, `AMF`) and CPU fallback.
- Queue (1 to 4 concurrent downloads), cancel/retry, and playlist picker.
- Searchable local history with open, reveal, copy, and reload.
- Optional extras: thumbnail/metadata/chapters, English subtitles, SponsorBlock skip, clip range, and cookies (`cookies.txt` or Firefox).
- System / Dark / Light themes with subtle Fluent animations, optional minimize-to-tray, and completion notifications.
- Decoupled updates: app updates via Velopack, daily `yt-dlp` updates (Stable/Nightly) with SHA-256 checks and rollback.

## Supported Sites

Powered by `yt-dlp` (1,000+ sites): YouTube, YouTube Music, TikTok (video), Instagram, X/Twitter, Reddit, Twitch, Kick, Vimeo, Dailymotion, Facebook, Threads, Bluesky, SoundCloud, Bandcamp, Bilibili, Imgur, Pinterest, Tumblr, and direct media links.

*Not supported: DRM services (Netflix, Spotify, Disney+, etc.) and TikTok photo slideshows.*
Full list: https://github.com/yt-dlp/yt-dlp/blob/master/supportedsites.md

## Data Locations

- Settings: `%AppData%\Refine\settings.json`
- History: `%LocalAppData%\Refine\history.json`
- Tools: `%LocalAppData%\Refine\tools\`
- Logs: `%LocalAppData%\Refine\logs\` (5 MB × 3 rotating)
- Downloads: `%UserProfile%\Videos\Refine\` (configurable)

## Build from Source

Requires .NET 10 SDK or newer (`global.json` rolls forward).

```powershell
dotnet restore RefineUI.slnx
dotnet build RefineUI.slnx -c Release -p:Platform=x64
dotnet test Refine.Tests/Refine.Tests.csproj -c Release
```

Pushing a `v*` tag triggers [release.yml](.github/workflows/release.yml) to publish both Velopack assets and the portable `.zip`.
