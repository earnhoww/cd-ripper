# Extraction decision

The first version uses CUETools' reusable `CDDriveReader` and managed Flake FLAC encoder/decoder, compiled for .NET 10. The original SCSI/secure-reading algorithms are retained. No GUI automation or custom sector extraction is used.

## Why the console executable was not selected

The [documented console options](https://cue.tools/wiki/Command-line_Tools#CUETools.Ripper.Console.exe_.28former_CUETools.ConsoleRipper.exe.29) expose drive and reading options but no controlled output path or track output. Inspection of `CUETools.Ripper.Console/Program.cs` at the commit below shows that it generates a whole-disc WAV filename from optional CTDB metadata, performs online CTDB/AccurateRip queries, and catches errors without setting a failure exit status. Integrating the reusable reader gives the app explicit file ownership, offline operation, per-track validation and cancellation.

## Pinned dependencies

- [CUETools source](https://github.com/gchudov/cuetools.net/tree/f2ec33486c233827c39d782111bbcb657f24a7e9): commit `f2ec33486c233827c39d782111bbcb657f24a7e9`, version 2.2.6. Reader and Bwg.Logging/Bwg.Scsi GPL-2.0-or-later; Flake LGPL-2.1-or-later. File headers retain authorship. Relevant source is in `vendor/CUETools`.
- Newtonsoft.Json 13.0.3 (MIT), used by CUETools settings attributes.
- TagLibSharp 2.3.0 (LGPL-2.1-only per NuGet package declaration), FLAC Vorbis comments and picture blocks.
- .NET SDK 10.0.403; target .NET 10, Windows x64 portable deployment.

The checked-in vendor project files retarget these components to .NET 10 with local project references. Original project files are retained as `.csproj.upstream`. Source changes, if any, are listed in `vendor/CUETools/README.md`.

## Policy and limitations

Secure correction quality 1 reads blocks twice, with C2 disabled. The applied read offset is explicitly zero and **uncalibrated**. The app neither guesses the drive's offset nor claims external checksum verification. Unrecoverable sectors fail the affected track. Each completed file is decoded after tagging, its CRC and PCM MD5 are checked against extracted PCM, and its sample count, format and tags are verified.

Tracks run from their TOC INDEX 01 to the next INDEX 01 (last track to lead-out). Inter-track pregaps therefore remain at the end of the preceding file. There is no added silence or resampling. Mixed-mode CDs, a nonzero first-track start/hidden audio, and TOC pre-emphasis are rejected. Subchannel-only hidden features and unsupported drive firmware are not proven detectable; this is not a complete archival tool.

Cancellation is checked between buffers and at the engine's progress callbacks. In-flight native SCSI commands use the engine's 10-second timeout, so cancellation can take time on a stalled drive. All handles are disposed when the worker unwinds. No child ripping process is launched.

## Reproduce the hardware diagnostic

From the repository with the pinned SDK installed (or use `.tools/dotnet/dotnet.exe` in place of `dotnet`):

```powershell
dotnet run --project src/CdRip.Diagnostics -- drives
dotnet run --project src/CdRip.Diagnostics -- toc D:
New-Item -ItemType Directory -Force C:\CD-Test
dotnet run --project src/CdRip.Diagnostics -- rip D: C:\CD-Test
```

The `rip` command writes a manual-metadata album into a fresh folder, saves its TOC and per-track log, and uses no metadata service. Press Ctrl+C during extraction to test cancellation. Exit codes: 0 completed, 1 failure/usage, 2 no optical drive, 130 cancellation. Then test the GUI with the same disc and checklist in `docs/hardware-checklist.md`. Run as a normal user first; access errors are reported rather than silently retried with administrator rights.

## Observations in this development environment

The diagnostic builds and `drives` returns **No optical drives found**. Synthetic PCM tests exercise actual FLAC encoding, decoding, tagging, corruption detection, track boundaries and cancellation cleanup. They do not exercise physical extraction. No physical drive model or real CD was available to the diagnostic. Normal-user drive permissions, real secure-reading progress/errors, lead-out behavior and gapless playback remain pending hardware acceptance.
