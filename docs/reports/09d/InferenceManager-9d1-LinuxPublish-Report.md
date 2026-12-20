# AIM 9d.1 Linux acceptance build

20 December 2026 UTC. Inspection 09:23:45 to package verification 09:24:29 (~45s). Publish 09:23:57–09:24:05. No advance ETA, retries or blockers. Reused independent 19 December Release verification (425 passed, zero failed/skipped, clean build). 109 source checksums matched Windows build symbols. No change to implementation time.

Verified embedded metadata 20261220092357387Z, def4041+dirty. Self-contained linux-x64. Output matched publish manifest, SHA-256 verified all 230 ZIP entries against output and rechecked ZIP after replacement. 47,814,817 bytes. Linux acceptance pending.

Transfer .\publish\InferenceManager-linux-x64.zip to ~/Downloads. When agents are idle and Richard has manually stopped inference and closed AIM, run on the Linux host:

```bash
clear
(
  set -euo pipefail
  archive="$HOME/Downloads/InferenceManager-linux-x64.zip"
  printf '%s  %s\n' da00a5ad60008e5e941fabe600495b7d9d597865318bdac717ebe6d89d69b312 "$archive" | sha256sum -c -
  unzip -tq "$archive"
  cd "$HOME/Applications/InferenceManager"
  test "$(pwd -P)" = "$HOME/Applications/InferenceManager"
  unzip -oq "$archive"
  chmod +x InferenceManager.UI
  sha256sum -c <<'HASHES'
79fb524d0a7d9d4989347c64a01b8defb6ac107f311849e1ee86dfd52cce0a2d  InferenceManager.UI.dll
5dbfe8034fa007f12fddf04cd8b137d287c85ef89a54a636c01a1e9be3f284e5  InferenceManager.Core.dll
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

Confirm footer 20261220092357387Z and def4041+dirty. Keep inference stopped. Configuration → Manage profiles → select Verified baseline → Compare. Verify left baseline and right live source, three columns, filtering, current unsaved values, resizing and repeat opening without applying or saving. Known ambiguity if a profile is named exactly Current settings (live).
