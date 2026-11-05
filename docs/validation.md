# Validation record — November 5, 2026

The software implementation and portable package are prepared. **The first real tagged album rip is not accepted yet.** The development diagnostic enumerates no optical drives, and no physical drive model or CD can be reported. Run `hardware-checklist.md` with the owner's CD.

## Checks performed

- .NET SDK 10.0.403 builds the solution in Release mode. Self-contained Windows x64 desktop and diagnostic publish with .NET/WPF runtime 10.0.14. NuGet restore succeeds in locked mode. Clean compilation reports six retained warnings in upstream CUETools code (unused field, exception rethrow and bounded-loop stack allocation); application code builds without warnings.
- Twenty core checks pass via `dotnet run --project tests/CdRip.Tests -c Release`. These exercise the real Flake codec and TagLibSharp with synthetic contiguous PCM: Unicode tags, embedded artwork, FLAC decoded PCM/MD5 and CRC integrity, corruption rejection, boundaries/sample counts, numbered album folders, multi-disc layout, cancellation retaining completed audio, read errors, changed-disc rejection, log/cleanup/finalization failure recovery, safe Windows names and the official Disc ID example vector.
- Tests exercise the real CUETools adapter's construction order and live later-track retry state without opening a drive. These are regressions for defects identified in code review.
- Saved MusicBrainz JSON and a stub HTTP handler exercise correct medium mapping, multiple editions, artist join phrases, wrong order/duration/data-track rejection, labelled TOC fallback, bounded service retries, one-request-per-second pacing, session caching, User-Agent identification, artwork 404 and cancellation. These are deterministic fixtures; no live provider lookup was used for acceptance.
- Two WPF checks pass via `dotnet run --project tests/CdRip.UiTests -c Release`. Production windows/styles are instantiated without showing a window. Checks cover no-drive state, no-match manual fallback, Unicode edits, unchanged-disc refresh preservation and failed-refresh invalidation. No optical hardware or live network is accessed by these tests.
- The published desktop executable starts, remains running through initialization and closes normally with exit 0. This is a startup check, not interactive workflow or visual acceptance.
- The published diagnostic reports `No optical drives found` with exit 2. `toc Z:` against a nonexistent drive returns a readable file-not-found error with exit 1. No drive permissions or extraction were validated by this negative check.
- Portable and source ZIP entry CRCs pass, listed SHA-256 checksums match, and the source ZIP uses standard slash-separated paths. The package includes application/vendor source, build scripts, locked dependencies, notices/licences and checksum-pinned corresponding-source archives for TagLibSharp and Newtonsoft.Json.
- The delegated read-only code review found three consequential issues (reader initialization, cached later-track errors, output recovery after I/O failure). All were fixed and reviewed again; no remaining consequential findings were reported.

## Still unverified

The owner's actual CD producing the expected playable/tagged files; normal-user optical-drive permissions; real secure-reading retries/progress/cancellation and handle release; disc removal during extraction; damaged-disc behavior; hidden/special layouts; gapless listening and physical boundaries; metadata/artwork display in an independent player; live provider coverage/availability; and a fresh packaged run on a separate clean Windows machine.

File integrity checks compare FLAC to the PCM returned by the engine. No AccurateRip/CTDB comparison is implemented. The applied drive offset is zero and uncalibrated. Neither synthetic tests nor successful encoding establish bit-perfect physical extraction.
