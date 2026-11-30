#!/usr/bin/env bash
set -euo pipefail

# Experimental: run only on a disposable Linux CI runner, never on a developer machine.
if [[ "${GITHUB_ACTIONS:-}" != "true" || "$(uname -s)" != "Linux" ]]; then
  echo 'This activation script requires a disposable GitHub-hosted Linux runner.' >&2
  exit 1
fi
for secret in UNITY_LICENSE UNITY_EMAIL UNITY_PASSWORD; do
  if [[ -z "${!secret:-}" ]]; then
    echo "::error::Missing repository secret: $secret"
    exit 1
  fi
done

umask 077
license_dir="$RUNNER_TEMP/unity-personal-activation"
mkdir -p "$license_dir"
trap 'rm -f "$license_dir/Unity_lic.ulf"' EXIT
printf '%s' "$UNITY_LICENSE" > "$license_dir/Unity_lic.ulf"

editor_root=$(unity editors path 6000.6.5f1 --format human --quiet)
editor=''
for candidate in "$editor_root" "$editor_root/Unity" "$editor_root/Editor/Unity"; do
  if [[ -f "$candidate" && -x "$candidate" ]]; then
    editor="$candidate"
    break
  fi
done
if [[ -z "$editor" ]]; then
  echo '::error::Cannot resolve the installed Unity Editor executable.'
  exit 1
fi

# Raw logs can contain account/license information and must never be uploaded.
if ! timeout 300 "$editor" -batchmode -nographics -quit \
  -manualLicenseFile "$license_dir/Unity_lic.ulf" \
  -logFile "$license_dir/import.log" > "$license_dir/import-console.log" 2>&1; then
  echo '::error::Personal .ulf import failed. This file may not be valid on this runner. Tests and build were not started.'
  exit 1
fi

# A real Editor launch must succeed; importing a file alone is not proof of activation.
if ! timeout 300 "$editor" -batchmode -nographics -quit \
  -username "$UNITY_EMAIL" -password "$UNITY_PASSWORD" \
  -createProject "$license_dir/probe" \
  -logFile "$license_dir/probe.log" > "$license_dir/probe-console.log" 2>&1; then
  echo '::error::Personal license verification failed. Check the account, .ulf file and activation limits. Tests and build were not started.'
  exit 1
fi
unity license status --quiet
echo 'Personal license import and Editor launch completed.'
