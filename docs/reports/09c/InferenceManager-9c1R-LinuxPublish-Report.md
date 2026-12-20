# AIM 9c.1R Linux acceptance package

19 December 2026 UTC. Agent inspection 14:58:58 to archive verification 14:59:37 (~39s through verification, no prior ETA, no retries or blockers). Publish 14:59:10–14:59:17. Reused separate Windows Release verification (372 passed, zero failed/skipped). Git inventory matched, no later implementation timestamps and five untracked C# hashes matched. Git diff check passed. No Linux runtime checks yet.

Self-contained linux-x64 Release. Verified UI assembly metadata BuildId 20261219145910942Z, SourceCommit ad3fcd7, SourceDirty true. Archive 47,799,701 bytes, 230 entries. Launcher at root. SHA-256 checked every archived file against fresh output.

.\publish\InferenceManager-linux-x64.zip

Richard transfers this ZIP to ~/Downloads. Only after agents are idle and Richard manually stops inference and closes AIM, run on the Linux host:

```bash
clear
(
  set -euo pipefail
  archive="$HOME/Downloads/InferenceManager-linux-x64.zip"
  printf '%s  %s\n' b16589ccdc36c4e62022ebda6f99b00a51083eff20d2bb4c5a6393749f30b06d "$archive" | sha256sum -c -
  unzip -tq "$archive"
  cd "$HOME/Applications/InferenceManager"
  test "$(pwd -P)" = "$HOME/Applications/InferenceManager"
  unzip -oq "$archive"
  chmod +x InferenceManager.UI
  sha256sum InferenceManager.UI.dll InferenceManager.Core.dll
  sha256sum -c <<'HASHES'
f215a8e5b4d122bed303ec69f3570433eb5cd0a8efa1ce74024222446fac5cbd  InferenceManager.UI.dll
d06b22ba964b3a84d0a0320c74633cb8ed6bb647b8f9f50e12a9455dd0bef386  InferenceManager.Core.dll
HASHES
  for dll in InferenceManager.UI.dll InferenceManager.Core.dll; do
    unzip -p "$archive" "$dll" | cmp - "$dll"
  done
  echo 'Verified installation'
)
```

Only after success launch AIM manually and match the footer to the metadata above. No model start required. Follow PROJECT_STATUS.md smoke checks.
