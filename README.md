# Yoink! for Windows

A simple, native Windows (.NET 10 / WPF) video downloader. Paste or drag-and-drop a link from YouTube, TikTok, Instagram, X, Reddit, Vimeo, and other sites supported by `yt-dlp` to download it in high quality.

This is the native Windows port of [`cheisfiend/yoink`](https://github.com/cheisfiend/yoink) (macOS SwiftUI).

## Features

- **Native Windows GUI** — clean WPF interface with automatic Light/Dark mode (including matching title bar via DWM), Per-Monitor V2 DPI scaling, keyboard shortcuts, and tabbed Settings (`Ctrl+,`).
- **Simple Paste & Download** — paste button (`Ctrl+Shift+V`), URL auto-validation, drag-and-drop link support, and automatic preview fetching (thumbnail, title, uploader, duration, max resolution).
- **High-Quality Options** — Best Available, 4K (2160p), 1080p HD, 720p HD, 480p, or Audio Only. Video formats: MP4 (Compatible), MOV (QuickTime), WebM, MKV, or Original. Audio formats: M4A (AAC), MP3 (Low — 128 kbps), MP3 (High — 320 kbps), or Lossless (FLAC).
- **Progress Queue** — live download progress bars with percentage, size, speed, ETA, cancel (kills child `ffmpeg` process tree), retry, open video/audio, and reveal in File Explorer actions.
- **Smart Tool Detection** — automatically locates `yt-dlp.exe`, `ffmpeg.exe`, `winget`, and JS runtimes (`deno`/`node`) across `PATH`, WinGet Links & Packages, Scoop, and Chocolatey, with one-click WinGet install/update inside the app.

## Requirements

- Windows 10 (1809+) or Windows 11 (x64)
- [`yt-dlp`](https://github.com/yt-dlp/yt-dlp) (`winget install --id yt-dlp.yt-dlp -e` or click **Install** inside the app)
- [`ffmpeg`](https://ffmpeg.org) (optional, recommended for merging 4K/HD video and audio into MP4 — `winget install --id Gyan.FFmpeg -e` or click **Install** inside the app)
- If downloading the **framework-dependent** build, the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). The **self-contained** build requires no .NET runtime install.

## Download Prebuilt Binaries

Every push to `main` and every `v*` tag builds both packages automatically via GitHub Actions:

1. **`Yoink-win-x64-self-contained.zip`** — standalone single `.exe`, no .NET runtime required.
2. **`Yoink-win-x64-framework-dependent.zip`** — smaller single `.exe`, requires .NET 10 Desktop Runtime.

Check the **Actions** tab (or **Releases** for tagged versions) to download the latest build.

## Build from Source (Windows)

```powershell
# Run core unit tests
dotnet test tests/Yoink.Core.Tests/Yoink.Core.Tests.csproj -c Release

# Build and run the WPF app
dotnet run --project src/Yoink.App/Yoink.App.csproj
```

To publish a standalone single-file executable:

```powershell
dotnet publish src/Yoink.App/Yoink.App.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -o publish/self-contained
```

### Regenerating the App Icon

```bash
python3 scripts/generate_icon.py src/Yoink.App/Assets/Yoink.ico
```

Requires `pillow` (`pip install pillow`).

## Keyboard Shortcuts

- `Ctrl+Enter` — Start Download
- `Ctrl+Shift+V` — Paste Video Link from Clipboard
- `Ctrl+O` — Choose Download Folder
- `Ctrl+,` — Open Settings
