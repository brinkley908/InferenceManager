# Linux x64 deployment (AIGEN10 / Ubuntu)

## Producing the deployment (from Windows)

For an approved acceptance build, wait until coding agents are idle. Gate publishing on a successful Release build and full Release suite for the same source, including the expected test count in PROJECT_STATUS.md. Stop on failure or mismatch. Never reuse an earlier archive. From the project root:

```powershell
$buildId = [DateTime]::UtcNow.ToString("yyyyMMddHHmmssfff") + "Z"
.\publish-linux-x64.ps1 -BuildId $buildId
```

This cross-publishes a **self-contained** build of `InferenceManager.UI` for
`linux-x64` into the existing `publish\linux-x64`. Overwrite the existing files and
`publish\InferenceManager-linux-x64.zip` in place. Do not create additional publish
folders. Check for stale files before packaging. The output includes the complete .NET 10
runtime, so no separate .NET installation is required on the target machine.

Published binaries are excluded from Git.

## Launching on Ubuntu

After a successful publish, package the output contents at the root of `InferenceManager-linux-x64.zip`. Display the embedded build ID, source commit, dirty state and Windows SHA-256 hashes of the ZIP, InferenceManager.UI.dll and InferenceManager.Core.dll. Use these values directly in programmatic comparisons. No separate checksum file or manual checksum entry is required.

Richard transfers the ZIP to `~/Downloads` on AIGEN10. Check archive integrity and compare its hash against Windows before extraction. Once agents are idle, Richard manually stops inference and closes AIM. Verify the destination below before extracting. Compare both installed DLLs byte-for-byte with their archive entries and check their hashes against Windows. Stop on any failure. Only then launch manually:

```bash
clear
cd "$HOME/Applications/InferenceManager" || exit 1
chmod +x InferenceManager.UI || exit 1
./InferenceManager.UI
```

Match the sidebar build ID and source information to the Windows record before acceptance. This requires no inference start. The application starts in its normal mode
and does **not** auto-start any inference server or hardware service; starting
the managed llama-server remains a manual action in the GUI.

Notes:

- Ubuntu desktop installs normally provide the system libraries the app needs
  (libfontconfig, libx11). On a headless or minimal install, the standard
  desktop packages are sufficient; no drivers, firmware or services are
  modified by this application.
- On Linux the app selects the real process-management implementations
  (`LinuxProcessRunner`, `LinuxExternalProcessScanner`) at runtime; the
  simulated mode used for Windows development is Linux-only bypassed.
- This build has not yet been executed on Linux; runtime behaviour on AIGEN10
  is pending verification.
