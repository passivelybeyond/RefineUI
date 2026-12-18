<div align="center">
  <img src="RefineUI/Assets/Refine.png" width="108" height="108" alt="Refine icon" />

  <h1>Refine</h1>

  <p>
    <strong>Clean, modern Windows media downloader</strong><br />
    Powered by .NET 10, WPF-UI (Mica / Fluent Design), and yt-dlp.
  </p>

  <p>
    <a href="https://github.com/passivelybeyond/RefineUI/releases/latest">Latest Release</a> ·
    <a href="#features">Features</a> ·
    <a href="#supported-sites">Supported Sites</a> ·
    <a href="#build-from-source">Build from Source</a>
  </p>
</div>

---

## Install

Download from the **[Releases](https://github.com/passivelybeyond/RefineUI/releases/latest)** page:

- **Installer (recommended):** `RefineSetup.exe` — installs per-user into `%LocalAppData%\Refine` (no admin rights needed), creates shortcuts, and updates automatically via **Velopack** delta patches.
- **Portable:** `Refine-<version>-win-x64-portable.zip` — extract anywhere and run `Refine.exe` (no installation required; user data still stays cleanly in `%AppData%` / `%LocalAppData%`).

> **First launch:** Refine automatically downloads and SHA-256-verifies `yt-dlp`, `FFmpeg`/`ffprobe`, and `Deno` (for full-resolution YouTube support) into `%LocalAppData%\Refine\tools\`.

---

## Features

- **Effortless default workflow** — paste or drag-and-drop a link, preview thumbnail/site/duration/resolution, choose format & quality, and click **Download**.
- **Smart format & portrait support** — defaults to **MP4 (H.264 — Compatible)** and uses `yt-dlp`'s `-S res:<q>` sorting so both landscape (`1920×1080`) and portrait (`1080×1920` TikTok/Shorts/Reels) videos stay full resolution. Also supports `MP4 (Best)`, `MKV`, `WebM`, `MP3`, `M4A`, `FLAC`, `WAV`, and `Opus`.
- **Queue & playlists** — run 1–4 concurrent downloads with live speed/ETA, per-item cancel & retry, and a built-in playlist item picker.
- **Searchable history** — open file, show in folder, copy to clipboard, or reload a URL straight from history.
- **Extras & clipping** *(collapsed by default to keep the UI clean)* — embed thumbnails, metadata & chapters, English subtitles, SponsorBlock sponsor removal, and optional start/end clip trimming.
- **Cookies / Auth** — Netscape `cookies.txt` import or Firefox cookies for age-restricted or login-gated media. *(Chrome/Edge on Windows use App-Bound Encryption, so export `cookies.txt` from Chromium browsers.)*
- **Fluent theming & tray support** — System / Dark / Light themes with Windows 11 Mica backdrop (solid fallback on Windows 10), clipboard auto-detect (opt-in), optional minimize-to-tray, and completion notifications.
- **Reliable, decoupled updates** —
  - App updates ship via **Velopack** (atomic install, delta `.nupkg` patches, rollback, non-blocking startup check).
  - Media tools update **independently** of the app (daily `yt-dlp` checks, Stable/Nightly channel toggle, one-click `yt-dlp` rollback, and SHA-256 verification).

---

## Supported Sites

Powered by `yt-dlp`, **1,000+ sites** work out of the box:

| Platform | Notes |
| :--- | :--- |
| **YouTube** (videos, Shorts, playlists) | Full resolution powered by bundled `Deno` JS runtime |
| **TikTok** | Video & audio in full portrait resolution *(image slideshows unsupported)* |
| **Instagram** | Reels & public posts *(cookies may be needed for private/login-gated content)* |
| **X (Twitter)** | Public videos & broadcasts |
| **Reddit** | Merges `v.redd.it` video + audio via FFmpeg |
| **Twitch** | VODs & clips *(sub-only VODs require cookies)* |
| **Vimeo, SoundCloud, Bandcamp, Dailymotion, Bilibili, Facebook, Kick & more** | Inherited automatically from `yt-dlp` |

*DRM-protected platforms (e.g., Netflix, Spotify, Disney+) are not supported.*

---

## Data Locations

Updates never overwrite your settings, history, or downloaded media:

| Data | Path |
| :--- | :--- |
| Settings | `%AppData%\Refine\settings.json` |
| History | `%LocalAppData%\Refine\history.json` |
| Managed tools (`yt-dlp`, `FFmpeg`, `Deno`) | `%LocalAppData%\Refine\tools\` |
| Rotating logs (5 MB × 3 files) | `%LocalAppData%\Refine\logs\` |
| Default downloads | `%UserProfile%\Videos\Refine\` *(configurable)* |

---

## Architecture

| Project | Responsibility |
| :--- | :--- |
| **`Refine.Core`** | Pure C# class library: `ToolManager`, `MetadataService`, `YtdlpCommandBuilder` (`ArgumentList`-only), `ProgressParser`, `DownloadQueueService`, `ProcessJobObject`, `SettingsService`, `HistoryService`. |
| **`RefineUI`** | WPF / `WPF-UI 4.3` desktop app using `CommunityToolkit.Mvvm`, DI, Serilog, Velopack, and System/Dark/Light theming. |
| **`Refine.Tests`** | xUnit test suite for URL validation, command building, progress parsing, settings migration, checksum verification, Zip-Slip protection, and metadata parsing. |

---

## Build from Source

Requires the **.NET 10 SDK** (or newer — `global.json` rolls forward cleanly).

```powershell
dotnet restore RefineUI.slnx
dotnet build RefineUI.slnx -c Release -p:Platform=x64
dotnet test Refine.Tests/Refine.Tests.csproj -c Release
```

## Releases

Push a `v*` tag (for example `v2.0.0`) to trigger [.github/workflows/release.yml](.github/workflows/release.yml), which builds, tests, packages **both** Velopack installer/delta assets and a portable `.zip`, and publishes them to GitHub Releases.

---

<div align="center">
  <sub>Licensed as configured in the repository · Made with C# &amp; WPF-UI</sub>
</div>
