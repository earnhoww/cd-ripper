# CD Rip

A small Windows desktop app for **insert CD → retrieve album information → review → choose destination → rip**. It saves one lossless FLAC per audio track, with Unicode metadata, optional embedded front artwork and a local rip log. It uses MusicBrainz and Cover Art Archive without accounts or API keys. Manual entry and ripping work offline.

**Hardware acceptance is pending.** The application builds and hardware-independent tests pass, but this development environment exposes no optical drive. A successful synthetic test does not demonstrate a real-CD rip. Run the [hardware checklist](docs/hardware-checklist.md) with your CD before relying on the results.

## Run the portable build

Extract the Windows x64 package and open `CdRip.exe`. The .NET runtime is included. Connect an optical drive, insert an audio CD and select **Refresh disc**. Review the album edition and edit titles/artists; blank track artists use the album artist. Choose an existing destination folder, then **Rip whole CD**. Progress, cancellation and results appear in the same window. **Open folder** opens the resulting album folder.

If several editions match, choose the appropriate release in the edition dialog. TOC matches are labelled approximate. If lookup fails, enter title/artist and use **Search by title / artist**, or use **Enter manually**. Choose a local JPEG/PNG when artwork is absent. **Reload metadata** explicitly replaces the preview when an edition is applied; refreshing an unchanged disc preserves your edits.

Files use `Album Artist/Album/01 - Track Title.flac`; multi-disc albums add `Disc 01`. An existing album gets a fresh numbered folder. Completed tracks are preserved on cancellation or failure; incomplete current-job audio is removed when possible. The result shows any cleanup/finalization errors and where files remain. `cover.jpg`/`cover.png`, `metadata.json` and `rip.log` accompany the audio. The only saved preference is the last destination, in `%LOCALAPPDATA%\AccountFreeCdRip\preferences.json`; metadata HTTP caching is in memory for the current session.

## Build and check

Windows 11 x64 and [.NET SDK 10.0.403](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) are required to build. No Visual Studio installation is required. From PowerShell at the repository root:

```powershell
./scripts/build.ps1
./scripts/build.ps1 -Package
```

The script uses `.tools/dotnet/dotnet.exe` if present, otherwise `dotnet` on PATH. Restore downloads the two pinned NuGet libraries. Packaging also downloads SHA-256-checked corresponding-source archives, includes the runtime, documentation, licences and sources, and writes a new `.artifacts/CdRip-win-x64-*/` folder and zip. Existing builds are preserved. The repository does not require Docker: WPF and native optical-drive access run on Windows.

For development:

```powershell
dotnet run --project src/CdRip.Desktop
dotnet run --project tests/CdRip.Tests
dotnet run --project tests/CdRip.UiTests
dotnet run --project src/CdRip.Diagnostics -- drives
dotnet run --project src/CdRip.Diagnostics -- toc D:
dotnet run --project src/CdRip.Diagnostics -- rip D: C:\YourExistingDestination
```

Optional live metadata check (requires internet, reads no CD):

```powershell
dotnet run --project tests/CdRip.Tests -- --live-metadata
```

This checks a known example Disc ID, TOC fallback and release details against MusicBrainz. It is excluded from the normal offline test run.

The standalone `diagnostics/CdRip.Diagnostics.exe` in the portable folder accepts the same arguments. It rips with manual track names and no metadata requests. Ctrl+C cancels. See [the engine decision](docs/engine-decision.md) for exit codes and integration details.

## Audio behavior and limits

- CUETools secure reading at quality 1; C2 disabled. Read errors fail the affected track.
- Original 44.1 kHz, 16-bit stereo audio; no normalization, resampling or effects. Tracks split at TOC INDEX 01 boundaries; inter-track pregaps stay at the end of the preceding track.
- FLAC is decoded and compared against the extracted PCM MD5 after tagging. Sample count, format, CRC, tags and embedded artwork are checked. This is **file integrity checking**, with no AccurateRip/CTDB comparison and no claim of a bit-perfect physical rip.
- The applied drive offset is zero and uncalibrated. Mixed-mode discs, a nonzero first-track start/hidden audio, and TOC pre-emphasis are rejected. Subchannel-only special layouts are not fully detected. Use an archival tool for such discs.
- Cancelling may wait for a native drive command to finish (configured 10-second read timeout). Closing waits for the worker to release handles.
- Filenames are sanitized while tag text is preserved. To avoid legacy Windows path issues, the album directory path must fit 140 characters; select a shorter destination if prompted. Titles in filenames are capped at 64 UTF-16 units without splitting surrogate pairs.
- Metadata coverage and edition identification are not guaranteed. MusicBrainz requests are paced to at most one per second per process, cached in memory and retried at most three times. Network errors keep the manual preview available.

See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) and [LICENSE](LICENSE) for redistribution terms.
