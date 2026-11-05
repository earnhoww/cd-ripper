# Hardware acceptance

Status: **pending**. No optical drive was exposed by the development diagnostic. Record Windows version, app build, drive make/model/firmware, CD/edition and whether running as a normal user for each run. Keep `rip.log` with the results. Do not mark a synthetic fixture as a physical test.

- [ ] `diagnostics/CdRip.Diagnostics.exe drives` lists the drive on a normal user account.
- [ ] `toc D:` reports the expected count, offsets, durations, lead-out and Disc ID. Data-only discs give a readable error; mixed-mode and hidden-first-track layouts are explained/rejected.
- [ ] `rip D: C:\CD-Test` creates actual playable FLAC without internet or metadata-provider configuration. Exit code and per-track errors agree with the result.
- [ ] GUI workflow produces the expected number of playable files, in disc order, on the owner's actual CD.
- [ ] Multiple matching editions show a choice. For a multi-disc release, the selected medium alone supplies titles and disc number/count.
- [ ] Inspect title, album/track artists, date, disc number/count and embedded art in an independent player (for example foobar2000 or VLC). Check Korean, Chinese, Japanese and accented text.
- [ ] Independently run a FLAC integrity checker, e.g. an installed official `flac.exe -t` on every file. Compare durations to the TOC. Do not call this external rip-checksum verification.
- [ ] Listen across adjacent gapless tracks; confirm no added silence or duplicated/missing audio. Check the documented INDEX 01 split policy against a known disc with pregaps.
- [ ] Missing metadata, missing cover, disconnected internet and a provider service error permit manual editing and ripping. Local JPEG and PNG are embedded and saved with the correct extension.
- [ ] Cancel after at least one track completes. Completed files remain; no incomplete `.partial` file remains unless a cleanup error is explicitly reported. Open folder works.
- [ ] Close during extraction; the app waits for cancellation and releases the drive. Confirm the drive can be used again.
- [ ] Rip twice to the same destination. The second album gets a numbered folder; originals and unrelated files remain unchanged. Check reserved/invalid names and long destination errors.
- [ ] Remove/swap the disc after metadata review. Disc identity changes fail before audio extraction. A mid-rip removal/read failure cannot report unqualified success.
- [ ] Test a damaged disc. Retry exhaustion must fail affected tracks, including later tracks, and appear in the local log/result.
- [ ] Extract the portable zip on a clean Windows x64 machine with no separate .NET runtime, accounts or API keys. Both desktop and diagnostic start.

Report observed drive offset (the current build applies zero, uncalibrated), reading settings and verification actually performed. Record failures and unsupported layouts; do not infer archival accuracy from successful FLAC encoding.
