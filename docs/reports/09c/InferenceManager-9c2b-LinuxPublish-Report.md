# AIM 9c.2b independent review and Linux package

19 December 2026 UTC. Verification and packaging 18:43:33–18:44:33, separate from local implementation. Windows Release build 1.03s, zero warnings/errors. 381 passed, none failed/skipped, runner 3s. Git diff check passed with LF/CRLF advisory for MonitoringSettings.cs. Source unchanged during tests.

Before publishing, verified old 9c.1R Core hash and read synthetic settings and profile using both assemblies. Both retained reliability and explicit states. Absent state inherits Off on new build, reads Displayed on old. No live data used.

Self-contained linux-x64 build 20261219184407322Z, 33d13b4+dirty verified from assembly. All 230 output files matched manifest and ZIP by content. ZIP replacement retried after empty backup path error, final SHA-256 verified. Transfer .\publish\InferenceManager-linux-x64.zip to ~/Downloads.

Only when agents idle, inference manually stopped and AIM closed, run on the Linux host:

```bash
clear
(
  set -euo pipefail
  archive="$HOME/Downloads/InferenceManager-linux-x64.zip"
  printf '%s  %s\n' 9c840f3791fc494e5b1150b2bb7b5569456884bc4c7ac44f10f0453cc06361f0 "$archive" | sha256sum -c -
  unzip -tq "$archive"
  cd "$HOME/Applications/InferenceManager"
  test "$(pwd -P)" = "$HOME/Applications/InferenceManager"
  unzip -oq "$archive"
  chmod +x InferenceManager.UI
  sha256sum -c <<'HASHES'
f530510e1a0b60292b6cb39bebb34fa521a5e2c5656d14e983d30e22d4d0f7d7  InferenceManager.UI.dll
a7cf96b14f72cf0a6d1c13dd2517cd94ef49e34c4fc42906069e9f6617ea5a98  InferenceManager.Core.dll
HASHES
  for dll in InferenceManager.UI.dll InferenceManager.Core.dll; do
    unzip -p "$archive" "$dll" | cmp - "$dll"
  done
  echo 'Verified installation'
)
```

After success manually launch AIM, verify footer, check switch alignment at reduced width, global Off and reliability independence, per-GPU overrides, profile refresh and baseline restoration. Keep inference stopped. Linux acceptance pending.
