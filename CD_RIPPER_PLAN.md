# Account-free CD Ripper — Codex implementation plan

## 1. Goal and first-release boundary

Build a small desktop application for someone who owns an audio CD and wants properly named audio files with album artwork. The normal workflow is:

**Insert CD → retrieve album information → review → choose destination → rip.**

The user must not need an account, email address, subscription, API key, or metadata-provider setup. Metadata retrieval requires internet access; ripping with manually entered information must work offline.

Assume Windows 11 x64 for the first version. This is a proposed scope decision, not a confirmed requirement for all future versions. Use a local desktop app with no hosted backend. If an existing repository establishes a different platform or stack, inspect it and adapt before scaffolding.

Success means the owner's actual CD can be ripped to playable, correctly ordered FLAC files, with the selected metadata and artwork embedded when available. Do not promise complete database coverage or perfect edition recognition.

## 2. MVP requirements

- List optical drives and provide a Refresh button. Manual refresh is enough initially.
- Detect an inserted audio CD and read its track count, track offsets, durations, and lead-out position. Reject data-only discs with a clear message.
- Identify the disc using its MusicBrainz Disc ID, derived from its table of contents. Use an established implementation rather than inventing a hash.
- Retrieve album title, album artist, track titles, individual track artists, release date when present, and disc number/count when available.
- Retrieve the selected release's front artwork from Cover Art Archive when available.
- Display a metadata preview with editable album/artist fields and a track table. Preserve Korean, Chinese, Japanese, accented characters, and other Unicode text.
- If several releases match, present a compact release picker with available country, date, label, catalogue number, barcode, and artwork. The user chooses the edition; do not silently present one as certain.
- Provide album/artist text search when Disc ID lookup fails, plus fully manual entry and local JPEG/PNG artwork selection.
- Rip the whole inserted audio disc to one FLAC file per audio track. Track selection and other output formats can wait.
- Embed metadata and artwork; also save a cover image beside the tracks.
- Show real progress, cancellation, readable errors, and a final result with an Open folder action.
- Remember only the last destination folder and simple local preferences.

Explicitly defer acoustic fingerprinting, AI features, streaming integrations, cloud storage, music-library management, lyrics, batch disc queues, cross-platform support, and elaborate audio settings. AccurateRip/CTDB database verification is a later enhancement unless the selected engine already exposes it cleanly.

## 3. Proposed implementation

Use C# with WPF and .NET 10 LTS for the Windows desktop shell, async HTTP requests, and background operations. Keep the structure small: a desktop project, a core/service project if useful, and a test project. Do not add web servers, containers, databases, or generic plugin frameworks.

Use these components behind narrow interfaces:

| Component | Responsibility | Initial approach |
| --- | --- | --- |
| Disc reader | Enumerate drives and read disc layout/Disc ID | Windows-compatible libdiscid binding or maintained equivalent |
| Metadata client | Disc lookup, manual search, release details | MusicBrainz HTTP API |
| Artwork client | Fetch front cover or return unavailable | Cover Art Archive HTTP API |
| Rip engine | Read audio, expose progress/errors, support cancellation | Evaluate CUETools.Ripper.Console first |
| FLAC/tag writer | Encode if necessary, write tags and embedded artwork | Established FLAC encoder and maintained tagging library/tool |
| Output service | Safe names, staging, collision handling, finalization | Local filesystem |

Choose and pin actual dependencies after checking their documentation, compatibility, and licences. The ripping engine is a candidate until the first milestone proves it usable. Its documented console options do not establish that every integration requirement is available.

Do not write low-level optical-drive extraction or secure-ripping algorithms from scratch. If the console engine cannot provide controllable output and useful status, evaluate its reusable components or another maintained Windows-compatible engine. Record the concrete reason and chosen alternative. Do not automate another application's graphical interface.

## 4. Metadata and matching rules

1. Read the CD layout and generate its Disc ID locally. Ordinary lookup does not require uploading audio.
2. Query MusicBrainz for that Disc ID and fetch candidate release details. Its API supports TOC-based fuzzy lookup when an exact Disc ID is unknown; use this as a fallback and label approximate results.
3. Compare the returned medium with the inserted disc: audio track count, order, and durations. Handle the matching medium of a multi-disc release rather than flattening the entire box set.
4. Preselect a single plausible result for review. Require selection when several plausible editions remain. Never invent a confidence percentage.
5. Fetch the selected release's artwork. Missing artwork must not block ripping. For the MVP, offer a local image rather than silently borrowing another edition's cover.
6. Allow the user to edit the preview. Once edited, do not overwrite those fields during automatic refresh; offer an explicit reload action.

A matching recording does not prove an album edition, and a Disc ID can return multiple releases. Do not infer a title or artist from sound alone. Do not invent unavailable metadata.

MusicBrainz integration must use a meaningful application User-Agent, respect the documented maximum of one request per second per client application, cache repeated lookups, and use bounded retries with backoff for transient failures. Public lookup requires no user authentication or API key. The public service is free for noncommercial use; reassess service terms before commercial distribution.

Handle 404/no match separately from network failure or temporary service errors. Apply timeouts and cancellation. A failed artwork request must not clear valid text metadata.

## 5. Audio and output rules

- Preserve CD audio as 44.1 kHz, 16-bit stereo PCM encoded losslessly to FLAC. Apply no normalization, pitch adjustment, effects, or resampling.
- Use the engine's supported secure-reading mode where possible. Read errors or exhausted retries must produce a warning or failure, not an unqualified success.
- Preserve track ordering and contiguous audio boundaries using the engine's documented gap handling. Test adjacent gapless tracks. Detect and explain unsupported mixed-mode layouts or hidden audio rather than silently promising full archival support.
- Default folder layout: `Album Artist/Album/01 - Track Title.flac`. For multi-disc releases, insert `Disc 01` beneath the album directory. Let the user choose the root folder.
- Write standard FLAC fields: TITLE, ARTIST, ALBUM, ALBUMARTIST, TRACKNUMBER, TRACKTOTAL, DISCNUMBER, DISCTOTAL, and DATE when known. Preserve available MusicBrainz identifiers using the tagging tool's conventions. Keep track artist distinct from album artist for compilations.
- Store the cover as a front-cover picture block and as `cover.jpg` or `cover.png`, matching the actual image format.
- Sanitize filenames only; retain original Unicode metadata inside tags. Handle reserved Windows names, invalid characters, trailing spaces/dots, long paths, and filenames that collide after sanitization.
- Never silently overwrite existing files. Offer a fresh numbered album directory by default.
- Write into a unique staging directory on the destination volume. Finalize tracks only after extraction, encoding, tagging, and file validation succeed. Keep completed tracks on cancellation and remove incomplete files created by the current job. Never delete pre-existing files.
- Check output writability and reasonable temporary-space requirements before ripping. Release drive handles and stop child processes on cancellation or exit. Recheck disc identity before ripping if metadata lookup and extraction use separate drive sessions.
- Save a concise local rip log with engine/version, selected release, per-track results, warnings, and verification status.

Distinguish “FLAC file integrity checked” from “rip matched an external checksum database.” Successful encoding or a secure read alone is not proof of a bit-perfect rip. Display only checks actually performed. Do not guess a drive offset; record the engine's applied setting or unknown status.

## 6. Minimal interface

Use one main window: drive selector and Refresh at the top, artwork and editable album details beneath, a track table, destination picker, and Rip/Cancel controls. Show progress and results inline. Use one small secondary release-picker dialog only when needed.

Support these visible states: no drive, no disc, reading disc, fetching metadata, ready for review, no metadata found, ripping, completed, cancelled, and failed. Network failure should still allow manual metadata and ripping.

Keep network and disc work off the UI thread. Disable controls that would change the active disc or metadata during a rip. Start the real implementation with this functional layout; visual polish comes after the first complete rip.

## 7. Implementation milestones

### Milestone 1 — prove hardware and engine integration

Inspect the repository and existing instructions. Build a small diagnostic command/harness that reads the TOC and Disc ID and uses the candidate engine to extract real audio without accounts or metadata services. Verify output paths, dependencies, track boundaries, exit status, error reporting, progress, cancellation, and required runtime/permissions. Test on a normal user account where supported.

Deliver a short `docs/engine-decision.md` with reproducible commands, dependency versions, licences, and observed limitations. Do not invent CLI flags. If no physical drive is available in the development environment, prepare the diagnostic and clearly list the Windows commands the owner must run; hardware validation remains pending. Do not describe fixtures as a completed real rip.

### Milestone 2 — complete one real end-to-end rip

Create the basic window, read the disc, perform MusicBrainz lookup, allow release review, download available artwork, and rip to tagged FLAC in the selected folder. Prioritize making the owner's actual CD work through the whole path before adding fallback polish.

### Milestone 3 — make failure cases usable

Add manual search/editing, local artwork, offline behavior, cancellation, safe output handling, Unicode filenames, and clear no-match/error states. Add a small local metadata cache only as needed for retry and rate-limit behavior.

### Milestone 4 — package and document

Provide a Windows x64 build that includes redistributable dependencies where permitted, or precise setup instructions otherwise. Prefer a portable folder initially. Include third-party notices and required licence/source materials. Add concise build/run instructions and a manual hardware checklist. CI can build and run hardware-independent tests; optical-drive tests remain manual unless a real drive is available.

## 8. Validation and acceptance

Use focused automated tests for behavior that can corrupt output or select wrong metadata: disc-to-medium mapping, ambiguous releases, filename collisions/path safety, tag round trips, API retry/rate limiting, and cancellation cleanup. Use saved HTTP fixtures and a fake engine for deterministic tests; keep live-network checks optional.

Manual acceptance checklist:

- The owner's real CD produces the expected number of playable, correctly ordered tracks.
- Album/track artists, titles, disc numbers, and artwork appear correctly in an independent music player.
- FLAC integrity checks pass, and durations/track boundaries agree with the disc layout under the documented gap policy.
- Adjacent gapless tracks have no added silence or duplicated audio.
- Several matching releases require a visible choice.
- A missing metadata entry, missing cover, or disconnected internet still permits manual ripping.
- Unicode text survives filenames and embedded tags.
- Cancellation preserves completed files and removes incomplete current-job files.
- Existing files remain intact, and a removed disc or read error does not yield a false success.
- A fresh packaged run has no signup, email, subscription, API-key, or provider-configuration requirement.

Report what was actually tested, the hardware used, and all remaining unverified behavior. A simulated UI demonstration is not acceptance of the ripping feature.

## 9. Instructions for Codex

Use this file as the project brief. Inspect the repository and applicable AGENTS.md files first. Keep implementation limited to the MVP and preserve unrelated existing work.

Work through the milestones in order. Make reasonable routine choices and document them. Surface a blocker only when it prevents real progress. Do not build an elaborate interface before proving the extraction engine. Do not substitute mock ripping for the real feature or claim physical-drive tests passed in an environment without a drive.

Maintain this plan's milestone checkboxes/progress notes as implementation proceeds. After each milestone, state what works, what was tested, and the next concrete step. If a milestone needs hardware access unavailable to you, finish independent work and provide the smallest reproducible diagnostic for the owner.

## 10. Reference documentation

Checked November 4, 2026. Recheck dependency releases and service terms during implementation.

- [MusicBrainz API: authentication, rate limits, Disc ID and TOC lookup](https://musicbrainz.org/doc/MusicBrainz_API)
- [libdiscid: Disc IDs and supported platforms](https://musicbrainz.org/doc/libdiscid)
- [Cover Art Archive API](https://musicbrainz.org/doc/Cover_Art_Archive/API)
- [CUETools command-line tools](https://cue.tools/wiki/Command-line_Tools)
- [CUETools source repository](https://github.com/gchudov/cuetools.net)
- [FLAC encoding and integrity checking](https://xiph.org/flac/documentation_tools_flac.html)
- [.NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core)

## Progress

- [x] Milestone 1: diagnostic and engine decision prepared; physical-drive validation pending
- [ ] Milestone 2: first real tagged album rip
- [x] Milestone 3: fallback paths and robust output handling implemented and fixture-tested
- [x] Milestone 4: portable build, source/licence materials and documentation prepared

### Implementation notes — November 5, 2026

- Milestone 1: `src/CdRip.Diagnostics` reads TOC/Disc ID and runs the actual extraction/tagging pipeline without metadata services. The diagnostic reports **No optical drives found** in this environment. `docs/engine-decision.md` records commands, pinned dependencies/licences and the decision to use CUETools' reusable reader/Flake components instead of its console executable. Physical drive permissions, real errors, track boundaries and secure-read behavior remain unverified.
- Milestone 2: WPF desktop implementation is built: drive refresh, MusicBrainz lookup/TOC fallback, edition/medium picker, editable album/track information, front artwork, destination selection, real FLAC extraction, tagging/integrity validation, progress/cancellation and results. **No real album has been ripped here**, so this milestone remains unchecked. Next: run the diagnostic and GUI with the owner's CD, then inspect output in an independent player.
- Milestone 3: text search, manual/offline editing, local JPEG/PNG, same-disc edit preservation, Unicode names/tags, collision-safe staging, completed-track retention, disc identity checks and recoverable finalization errors are implemented. Twenty-one core checks pass with saved HTTP fixtures and synthetic PCM using the real FLAC codec/tagger; two WPF checks pass without optical or network I/O. Review found and resolved pre-open reader configuration, stale later-track error flags and cleanup/log recovery defects. A reported metadata HTTP 400 was reproduced live and fixed by removing `discids` from Disc ID requests while retaining it for release details; optional live checks pass for exact lookup, TOC fallback and release details. Physical removal/cancellation and damaged-disc acceptance remain pending.
- Milestone 4: build/test/portable-packaging scripts, Windows CI, dependency locks, licence texts, corresponding-source packaging, README and hardware checklist are implemented. Self-contained desktop and diagnostic publish successfully. The portable archive and source archive pass CRC validation; every listed SHA-256 checksum matches. The packaged desktop starts and closes normally (exit 0); packaged diagnostic exit codes are 2 for no drive and 1 for a nonexistent drive, with a readable Windows error. See `docs/validation.md`. A clean Windows machine without .NET remains a manual acceptance check.
