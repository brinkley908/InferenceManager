# Linux x64 deployment (AIGEN10 / Ubuntu)

## Producing the deployment (from Windows)

From the project root:

```powershell
.\publish-linux-x64.ps1
```

This cross-publishes a **self-contained** build of `InferenceManager.UI` for
`linux-x64` into `publish\linux-x64`. The output includes the complete .NET 10
runtime, so no separate .NET installation is required on the target machine.

Published binaries are excluded from Git.

## Launching on Ubuntu

Transfer the entire `publish\linux-x64` directory to the target machine (for
example with `scp -r`), then on AIGEN10:

```bash
cd /path/to/publish/linux-x64
chmod +x InferenceManager.UI
./InferenceManager.UI
```

That is the minimal launch sequence. The application starts in its normal mode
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