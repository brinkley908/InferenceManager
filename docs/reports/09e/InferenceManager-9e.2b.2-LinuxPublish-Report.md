# Task 9e.2b.2 Linux x64 acceptance package

21 December 2026 UTC, 17:50:59–17:52:07. Publish 17:51:23–17:51:29. No prior ETA, retries or blocking failures. Packaging excluded from implementation time. Windows Release build clean and 530 passed with zero failures or skips. Source digest unchanged from build through packaging.

Verified embedded ID 20261221175123963Z, source 790a3b5+dirty. Self-contained output matched the current manifest. All 230 entries matched the output by SHA-256. Rechecked final archive hash after replacement. ZIP size 47843842 bytes. Existing publish layout preserved. No deployment, inference actions or Linux acceptance yet.

Transfer publish/InferenceManager-linux-x64.zip to ~/Downloads. Once agents are idle, manually stop inference and close AIM before installation. Windows reference hashes are embedded below.

```bash
clear
(
  set -euo pipefail
  archive="$HOME/Downloads/InferenceManager-linux-x64.zip"
  printf '%s  %s\n' 5b74abe5e35c558a386d550babadb390638e2707f09ef86d44562b3ddb37355e "$archive" | sha256sum -c -
  unzip -tq "$archive"
  cd "$HOME/Applications/InferenceManager"
  test "$(pwd -P)" = "$HOME/Applications/InferenceManager"
  unzip -oq "$archive"
  chmod +x InferenceManager.UI
  sha256sum -c <<'HASHES'
897ecc1d1f2452e83cc56599566ecac1ecec3ef50d208074e012da6aeb192ae3  InferenceManager.UI.dll
8dde7e45811253901fca34e3b756564f4bb33e4edaeedffa6c1c111e8d45bbf9  InferenceManager.Core.dll
HASHES
  for dll in InferenceManager.UI.dll InferenceManager.Core.dll; do
    unzip -p "$archive" "$dll" | cmp - "$dll"
  done
  echo 'Verified installation'
)
```

Only after Verified installation, launch manually.

```bash
cd "$HOME/Applications/InferenceManager" && ./InferenceManager.UI
```

Check sidebar ID and source. Keep inference stopped. Export Verified baseline to a disposable JSON name with spaces, #, literal %20 and Unicode. Check one confirmation, refusal and acceptance. Reimport with a unique name, review warnings and live comparison, check cancellation, selection without application, focus and unchanged unsaved edits.
