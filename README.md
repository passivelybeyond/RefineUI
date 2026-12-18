# Refine

Modern, minimal Windows desktop media downloader built on **.NET 10**, **WPF-UI (Mica / Fluent Design)**, and **yt-dlp**.

Supports **1,000+ sites** out of the box — YouTube (videos, Shorts, playlists), TikTok (video), Instagram (Reels/posts), X (Twitter), Reddit, Twitch (VODs/clips), Vimeo, SoundCloud, Bandcamp, and more. *(DRM-protected services and TikTok image slideshows are not supported.)*

## Features

- **Simple default view** — paste or drop a link, preview thumbnail/site/duration/resolution, pick format & quality, click **Download**.
- **Smart format defaults** — `MP4 (H.264 — Compatible)` by default, using `yt-dlp`'s `-S res:<q>` sorting so both landscape (`1920×1080`) and portrait (`1080×1920` TikTok/Shorts) videos stay full resolution. Also supports `MP4 (Best)`, `MKV`, `WebM`, `MP3`, `M4A`, `FLAC`, `WAV`, and `Opus`.
- **Queue & concurrent downloads** — download 1–4 items simultaneously with per-item progress, cancel, retry, and playlist selection.
- **History** — searchable local history (`%LocalAppData%\Refine\history.json`) with Open, Show in Folder, Copy File, and Re-download.
- **Extras & clip range** — optional thumbnail/metadata/chapter embedding, English subtitles, SponsorBlock sponsor removal, and start/end clip trimming.
- **Cookies / Auth** — Netscape `cookies.txt` import or Firefox cookie integration for age-restricted or login-gated media *(Chrome/Edge on Windows use App-Bound Encryption, so exporting `cookies.txt` is recommended for Chromium browsers)*.
- **Rock-solid updates** —
  - App updates delivered via **Velopack** + GitHub Releases (delta updates, atomic install, rollback, non-blocking startup check).
  - Media tools (`yt-dlp`, `FFmpeg`/`ffprobe`, and `Deno` JS runtime for full YouTube quality) live in `%LocalAppData%\Refine\tools\`, verified with SHA-256 checksums + `--version` smoke checks, and update independently of the app (with one-click `yt-dlp` rollback).
- **Clean user data separation** —
  - Settings: `%AppData%\Refine\settings.json`
  - History: `%LocalAppData%\Refine\history.json`
  - Tools: `%LocalAppData%\Refine\tools\`
  - Logs: `%LocalAppData%\Refine\logs\` (rotating daily logs, 5 MB cap × 3 files)

## Architecture

| Project | Purpose |
| :--- | :--- |
| `Refine.Core` | Pure C# class library: `ToolManager`, `MetadataService`, `YtdlpCommandBuilder` (`ArgumentList` only, no shell injection), `ProgressParser`, `DownloadQueueService`, `ProcessJobObject`, `SettingsService`, `HistoryService`. |
| `RefineUI` | WPF / `WPF-UI 4.3` desktop shell using `CommunityToolkit.Mvvm`, DI, Serilog, Velopack, and System/Dark/Light theming. |
| `Refine.Tests` | xUnit unit test suite covering URL validation, command building, progress parsing, settings migration, checksum verification, Zip-Slip protection, and metadata parsing. |

## Build & Test from Source

Requires the **.NET 10 SDK** (or newer — `global.json` rolls forward cleanly).

```powershell
dotnet restore RefineUI.slnx
dotnet build RefineUI.slnx -c Release -p:Platform=x64
dotnet test Refine.Tests/Refine.Tests.csproj -c Release
```

## Releases

Tagging `v*` triggers [.github/workflows/release.yml](.github/workflows/release.yml), which builds, tests, generates Velopack delta packages against the previous release, and publishes `RefineSetup.exe`, `.nupkg` (full + delta), and `releases.json` to GitHub Releases.
