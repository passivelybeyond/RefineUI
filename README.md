<div align="center">
  <img src="RefineUI/Assets/Refine.png" width="104" height="104" alt="Refine icon" />
  <h1>Refine</h1>
  <p>Windows media downloader built with .NET 10, WPF-UI, and yt-dlp.</p>
  <p>
    <a href="https://github.com/passivelybeyond/RefineUI/releases/latest">Latest Release</a> ·
    <a href="#features">Features</a> ·
    <a href="#supported-sites">Sites</a> ·
    <a href="#build">Build</a>
  </p>
</div>

## Install

Download from **[Releases](https://github.com/passivelybeyond/RefineUI/releases/latest)**:

- **Installer:** `RefineSetup.exe` (per-user install, auto-updates via Velopack)
- **Portable:** `Refine-<version>-win-x64-portable.zip` (extract and run `Refine.exe`)

On first launch, Refine downloads and verifies `yt-dlp`, `FFmpeg`/`ffprobe`, and `Deno` into `%LocalAppData%\Refine\tools\`.

## Features

- Paste or drop a link, preview it, pick format and quality, and download.
- Portrait-safe quality selection (`-S res:<q>` keeps `1080x1920` TikToks and Shorts full resolution).
- Video formats: `MP4 (H.264)`, `MP4 (Best)`, `MKV`, `WebM`.
- Audio formats: `MP3`, `M4A`, `FLAC`, `WAV`, `Opus`.
- Optional FFmpeg re-encoding under **Extras & Clip**: `H.264`, `H.265 / HEVC`, `AV1`, `DNxHR HQ (MOV)`, and `ProRes 422 (MOV)`, with optional GPU encoding (`NVENC`, `QSV`, `AMF`) and CPU fallback.
- Queue (1-4 concurrent downloads), cancel/retry, and playlist item picker.
- Keyboard shortcuts (`Ctrl+V` quick paste, `Ctrl+1-4` switch tabs) and Windows taskbar progress.
- Searchable history with open, show in folder, copy, and reload.
- Optional extras: thumbnails, metadata/chapters, English subtitles, SponsorBlock skip, clip range, and cookies (`cookies.txt` or Firefox).
- System / Dark / Light themes, optional tray mode, and notifications.
- Separate update tracks: Velopack for the app, daily `yt-dlp` checks (Stable/Nightly) with SHA-256 verification and rollback.

## Supported Sites

Works with 1,000+ sites via `yt-dlp`: YouTube, YouTube Music, TikTok (video), Instagram, X/Twitter, Reddit, Twitch, Kick, Vimeo, Dailymotion, Facebook, Threads, Bluesky, SoundCloud, Bandcamp, Bilibili, Imgur, Pinterest, Tumblr, and direct media links.

*Not supported: DRM services (Netflix, Spotify, Disney+, etc.) and TikTok photo slideshows.*
Full list: https://github.com/yt-dlp/yt-dlp/blob/master/supportedsites.md

## Data Locations

- Settings: `%AppData%\Refine\settings.json`
- History: `%LocalAppData%\Refine\history.json`
- Tools: `%LocalAppData%\Refine\tools\`
- Logs: `%LocalAppData%\Refine\logs\` (5 MB x 3 rotating)
- Downloads: `%UserProfile%\Videos\Refine\` (configurable)

## Build

Requires the .NET 10 SDK or newer (`global.json` rolls forward).

```powershell
dotnet restore RefineUI.slnx
dotnet build RefineUI.slnx -c Release -p:Platform=x64
dotnet test Refine.Tests/Refine.Tests.csproj -c Release
```

Pushing a `v*` tag triggers [release.yml](.github/workflows/release.yml) to publish the Velopack installer, delta packages, and portable `.zip`.
