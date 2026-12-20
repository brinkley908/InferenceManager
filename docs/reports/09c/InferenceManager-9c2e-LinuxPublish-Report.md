# AIM 9c.2e independent verification and Linux acceptance package

19 December 2026 UTC. Inspection 20:20:46 to package verification 20:21:35. Release build 0.96s, 0 warnings/errors. 399 passed, 0 failed or skipped, runner 6s. Git diff check passed with LF/CRLF advisory on MonitoringSettings.cs. Working files unchanged by tests. Compiled assembly probe A→B→B→A→B at index 0 verified all five visibility flags and a single warning on B only. Test counter observes first GPU utilisation changes in the varying synthetic workload. This does not guarantee completion of every field update at the instant it increments.

Verified embedded metadata 20261219202121716Z, 33d13b4+dirty. Self-contained linux-x64. All 230 output files matched the manifest, archive entries verified by SHA-256. No retries. Linux acceptance pending.

Transfer .\publish\InferenceManager-linux-x64.zip to ~/Downloads. After agents are idle and Richard manually stops inference and closes AIM, run on the Linux host:

```bash
clear
(
  set -euo pipefail
  archive="$HOME/Downloads/InferenceManager-linux-x64.zip"
  printf '%s  %s\n' eb5eb718d5463f7c1daf436e342b7d64d6a87303a2d92ab5d622df92c40fff56 "$archive" | sha256sum -c -
  unzip -tq "$archive"
  cd "$HOME/Applications/InferenceManager"
  test "$(pwd -P)" = "$HOME/Applications/InferenceManager"
  unzip -oq "$archive"
  chmod +x InferenceManager.UI
  sha256sum -c <<'HASHES'
636b1ab66f3d8b054f0f365420e188e742c1b987a97ca198fa00d81c92f3a4f3  InferenceManager.UI.dll
a7cf96b14f72cf0a6d1c13dd2517cd94ef49e34c4fc42906069e9f6617ea5a98  InferenceManager.Core.dll
HASHES
  for dll in InferenceManager.UI.dll InferenceManager.Core.dll; do
    unzip -p "$archive" "$dll" | cmp - "$dll"
  done
  echo 'Verified installation'
)
```

After success launch AIM manually and check the footer. Keep inference stopped. Mark only the RTX 3070 fan unreliable. Verify one warning on that GPU only across several updates. Enable global fan warning, then clear it. Both should warn while global is enabled, then only the 3070. Check CPU, memory and GPU utilisation warnings and restore prior working values without saving.
