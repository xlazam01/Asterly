#!/usr/bin/env bash
# Runs the credential store contract tests against a real Secret Service on Linux (docs/credentials.md).
# Needs: dotnet-sdk-8.0, libsecret-tools (secret-tool), gnome-keyring, dbus (dbus-run-session).
#   Ubuntu: sudo apt install dotnet-sdk-8.0 libsecret-tools gnome-keyring dbus
# It starts a private D-Bus session with a throwaway keyring, so the user's own keyring is not touched.
set -euo pipefail
cd "$(dirname "$0")/.."

for tool in dotnet secret-tool gnome-keyring-daemon dbus-run-session; do
  command -v "$tool" >/dev/null || { echo "missing: $tool" >&2; exit 2; }
done

export XDG_DATA_HOME="$(mktemp -d)"
trap 'rm -rf "$XDG_DATA_HOME"' EXIT

dbus-run-session -- bash -c '
  set -euo pipefail
  printf "asterly-test" | gnome-keyring-daemon --unlock --components=secrets >/dev/null
  dotnet test tests/Planner.Core.Tests --filter "FullyQualifiedName~SecretServiceCredentialStoreTests" --logger "console;verbosity=normal"
'
