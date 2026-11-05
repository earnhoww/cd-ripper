# Third-party notices

CD Rip links the following components as separate, replaceable assemblies. Their original notices are retained; the application's own source is GPL-2.0-or-later. No external ripping executables, native codec downloads or accounts are needed for the packaged application.

| Component | Version/source | Licence |
| --- | --- | --- |
| CUETools.CDImage, CUETools.Ripper, CUETools.Ripper.SCSI | 2.2.6; `f2ec33486c233827c39d782111bbcb657f24a7e9` | GPL-2.0-or-later; see original headers and `vendor/CUETools/License.txt` |
| CUETools.Codecs | Same CUETools commit | LGPL-2.1-or-later; `vendor/CUETools/CUETools.Codecs/License.txt` |
| Bwg.Logging, Bwg.Scsi | CUETools-pinned BwgBurn source, Jack W. Griffin, Jr. | GPL-2.0-or-later; original file headers |
| CUETools.Codecs.Flake | Same CUETools commit; includes Flake/FFmpeg-derived codec code and notices | LGPL-2.1-or-later; `vendor/CUETools/CUETools.Codecs.Flake/COPYING` and source headers |
| TagLibSharp | 2.3.0; `b5ae84f2e84087bf160bb0471420200dd2b5d809` | LGPL-2.1-only (NuGet declaration); original source headers and COPYING retained in source archive |
| Newtonsoft.Json | 13.0.3; `0a2e291c0d9c0c7675d445703e51750363a549ef` | MIT; `licenses/Newtonsoft.Json-MIT.txt` |
| Microsoft .NET runtime / WPF | 10.0.14 resolved by SDK 10.0.403; see packaged runtime files | MIT and third-party terms; `licenses/dotnet-LICENSE.txt`, `licenses/dotnet-ThirdPartyNotices.txt`, `licenses/dotnet-Runtime-ThirdPartyNotices.txt`, `licenses/WPF-LICENSE.txt` |

CUETools: Copyright (C) 2006–2008 Moitah; Copyright (C) 2008–2025 Gregory S. Chudov and individual contributors. BwgBurn: Copyright (C) 2006 Jack W. Griffin. TagLibSharp: Copyright (C) 2006–2007 Brian Nickel and other contributors. Newtonsoft.Json: Copyright (C) James Newton-King.

Full GPL and LGPL texts are supplied in `licenses/`. The portable distribution's `source/` contains the complete CD Rip source (including the modified CUETools subset and build scripts), the pinned TagLibSharp source, and the pinned Newtonsoft.Json source. See `vendor/CUETools/README.md` for modifications and `scripts/dependency-sources.json` for source URLs and SHA-256 hashes. Rebuild the app using `scripts/build.ps1`; upstream dependency archives include their own build instructions. Separate DLLs permit replacing/rebuilding the libraries. No restriction is imposed on reverse engineering for debugging such modifications.

MusicBrainz and Cover Art Archive are services rather than bundled libraries. Public metadata lookup requires no user authentication. The MusicBrainz public API allows noncommercial use under its service terms; reassess those terms before commercial distribution. Artwork rights remain with the respective rights holders. See https://musicbrainz.org/doc/MusicBrainz_API and https://musicbrainz.org/doc/Cover_Art_Archive/API.
