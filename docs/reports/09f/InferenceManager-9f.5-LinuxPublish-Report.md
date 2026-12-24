# 9f.5 Linux x64 acceptance candidate

22 Dec 2026 UTC, approximately 14:03:25–14:04:52. No prior ETA. Publish 14:04:14–14:04:20. Release build clean, 654 tests passed with zero failures or skips. Non-document source digest matched through packaging. Independent packaging time excluded from agent totals.

Embedded build `20261222140414974Z`, commit `8caac41`, dirty true. Self-contained output matched the release manifest. Verified SHA-256 of all 230 flat ZIP entries. One replacement retry after the empty backup path was rejected. Reverified all entries before overwriting the ZIP and checked the final archive hash. Size 59315464 bytes. No extra publish folders. Linux installation and acceptance outstanding.

Copy `publish/InferenceManager-linux-x64.zip` to `~/Downloads`. Once agents are idle, manually stop managed inference and close AIM. Run the following with Bash.

```bash
clear
(
  set -euo pipefail
  zip="$HOME/Downloads/InferenceManager-linux-x64.zip"
  printf '%s  %s\n' e8060948b61ce08b4798d35a0e21b38497ffb8f273fbeaa6300b19fbdb2b92e3 "$zip" | sha256sum -c -
  unzip -tq "$zip"
  cd "$HOME/Applications/InferenceManager"
  test "$(pwd -P)" = "$HOME/Applications/InferenceManager"
  unzip -oq "$zip"
  chmod +x InferenceManager.UI
  sha256sum -c <<'HASHES'
4aa4c6c53dea63eb836b1cd0d3fc73dfd5a14e415d1c216e0c38f6aa9a6b3149  InferenceManager.UI.dll
3582d819736cc7cf365aea3edbf9679d93ff557cf449e58ab6aad7f96a9edbcd  InferenceManager.Core.dll
HASHES
  for dll in InferenceManager.UI.dll InferenceManager.Core.dll; do
    unzip -p "$zip" "$dll" | cmp - "$dll"
  done
  echo 'Verified installation'
)
```

After Verified installation, launch manually with `cd "$HOME/Applications/InferenceManager" && ./InferenceManager.UI`. Match the footer to the candidate and keep inference stopped. Inspect both controls under Configuration → Inference settings. Follow the 9f.4a review checks.
