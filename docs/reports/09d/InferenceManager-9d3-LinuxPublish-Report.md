# AIM Task 9d.3 Linux acceptance build

20 December 2026 UTC. Inspection through archive verification 11:15:38–11:16:10 (~32s), publish 11:15:50–11:15:53. No ETA, retries or blockers. Independent Windows verification reused (433 passed, zero failed/skipped). Source checksums matched all 109 checked files. Packaging excluded from implementation time.

Self-contained linux-x64 build 20261220111550637Z, 0caa237+dirty verified in assembly metadata. Output matched manifest. All 230 archive entries verified by SHA-256. ZIP 47,817,085 bytes, hash checked after replacement. Linux visual tests pending. Duplicate PCI identifiers and ambiguous stable keys remain known synthetic edge cases.

Transfer .\publish\InferenceManager-linux-x64.zip to ~/Downloads. Once agents are idle and Richard has manually stopped inference and closed AIM, run on the Linux host:

```bash
clear
(
  set -euo pipefail
  archive="$HOME/Downloads/InferenceManager-linux-x64.zip"
  printf '%s  %s\n' db3aee56c97394f32edeca2fef8ca7f490e0aa7e7e7ef56eb9ebbf42ececdc11 "$archive" | sha256sum -c -
  unzip -tq "$archive"
  cd "$HOME/Applications/InferenceManager"
  test "$(pwd -P)" = "$HOME/Applications/InferenceManager"
  unzip -oq "$archive"
  chmod +x InferenceManager.UI
  sha256sum -c <<'HASHES'
2f88a78603a1dce8b18ad60ae5d94d8e9d335b2e5f3aca9f31af1a3e443db8ad  InferenceManager.UI.dll
e43b913ab629dd63af21a30ee96e98a9002247be7d37f469142dbe87bc0cae9d  InferenceManager.Core.dll
HASHES
  for dll in InferenceManager.UI.dll InferenceManager.Core.dll; do
    unzip -p "$archive" "$dll" | cmp - "$dll"
  done
  echo 'Verified installation'
)
```

Only after Verified installation, launch AIM manually:

```bash
clear
cd "$HOME/Applications/InferenceManager" || exit 1
nohup ./InferenceManager.UI > "$HOME/inference-manager.log" 2>&1 &
disown
```

Verify footer 20261220111550637Z and 0caa237+dirty. Keep inference stopped. Configuration → Manage profiles → select Verified baseline → Compare. Check GPU and metric labels, tooltip and contrast. Disable differences-only, scroll and resize to check pinned headings, port 1234 and directories. Reopen and verify focus and unchanged working settings. Do not save or apply.
