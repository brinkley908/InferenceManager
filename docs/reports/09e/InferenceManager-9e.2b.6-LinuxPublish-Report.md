# 9e.2b.6 Linux x64 acceptance build

21 December 2026 UTC, 20:47:44–20:48:21. Publish 20:48:06–20:48:12. No prior ETA, retries or blockers. Packaging excluded from implementation time. Release build clean, 558 passed with zero failures or skips. Source digest matched through packaging.

Embedded build 20261221204806985Z, source 790a3b5+dirty. Self-contained release manifest matched output. All 230 archive files verified by SHA-256 and final archive hash rechecked after replacement. ZIP size 47847675 bytes. No additional publish folders. No Linux deployment or inference actions.

Transfer publish/InferenceManager-linux-x64.zip to ~/Downloads. Once agents are idle, manually stop inference and close AIM before installation. Windows hashes are embedded below.

```bash
clear
(
  set -euo pipefail
  archive="$HOME/Downloads/InferenceManager-linux-x64.zip"
  printf '%s  %s\n' c2de0440ba7adfea9e75d413a7acdf1df0108ba0c34a8790e4b75f9bb3b59192 "$archive" | sha256sum -c -
  unzip -tq "$archive"
  cd "$HOME/Applications/InferenceManager"
  test "$(pwd -P)" = "$HOME/Applications/InferenceManager"
  unzip -oq "$archive"
  chmod +x InferenceManager.UI
  sha256sum -c <<'HASHES'
b558b457452e6dc103fe0aaddf2f6913b6e231b8d6a643f58a66df064eb7f9b0  InferenceManager.UI.dll
c8b0d5465542a5f2e1ea474d3b95fa224cebfbbcf26d169b62818a9fb534084b  InferenceManager.Core.dll
HASHES
  for dll in InferenceManager.UI.dll InferenceManager.Core.dll; do
    unzip -p "$archive" "$dll" | cmp - "$dll"
  done
  echo 'Verified installation'
)
```

After Verified installation, launch manually.

```bash
cd "$HOME/Applications/InferenceManager" && ./InferenceManager.UI
```

Check footer. Keep inference stopped. Inspect the suggested filename for Verified baseline. Test invalid and edited names, cancellation of Browse, Cancel, Escape and window close before writing. Then verify a new disposable file, one overwrite prompt, refusal with unchanged bytes, acceptance and reimport.
