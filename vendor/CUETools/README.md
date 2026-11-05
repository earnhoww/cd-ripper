# Vendored CUETools components

Upstream: https://github.com/gchudov/cuetools.net

Pinned commit: `f2ec33486c233827c39d782111bbcb657f24a7e9` (2.2.6).

Only Bwg.Logging, Bwg.Scsi, CUETools.CDImage, CUETools.Codecs, CUETools.Ripper, CUETools.Ripper.SCSI and CUETools.Codecs.Flake are included. They are compiled as separate replaceable assemblies. Original copyright headers, resources and licence files remain. The upstream licence overview includes components outside this subset; those components are not bundled here.

Local changes:

- SDK project files target .NET 10 and reference the included projects. Original projects are retained as `.csproj.upstream`; shared settings are in `Directory.Build.props`.
- `Bwg.Scsi/WinDev.cs`: compare handles directly against `new IntPtr(-1)` instead of narrowing them with `ToInt32()`.
- `Bwg.Scsi/ModeTable.cs` and `WriteBufferStream.cs`: use `IntPtr.Add` for pointer arithmetic. These prevent truncation/overflow on Windows x64.
- `CUETools.Ripper.SCSI/SCSIDrive.cs`: report the device's saved Win32 open error rather than consulting a last-error value that intervening managed calls can overwrite. This prevents an open failure being described as "The operation completed successfully."

The SCSI command layouts, secure-reading algorithm and FLAC codec algorithms are unchanged. Warnings from upstream code are retained in builds. See the root `THIRD-PARTY-NOTICES.md` and `licenses` folder.
