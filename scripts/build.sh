#!/usr/bin/env bash
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
project="$root/src/Parley.Desktop/Parley.Desktop.csproj"
configuration=Release
runtime=''
version=''

usage() {
  echo 'Usage: build.sh [-c Debug|Release] [-r runtime [-v version]] [-h]'
  echo 'Builds the solution or publishes a self-contained Desktop for the specified runtime.'
}

while getopts 'c:r:v:h' option; do
  case "$option" in
    c) configuration="$OPTARG" ;;
    r) runtime="$OPTARG" ;;
    v) version="$OPTARG" ;;
    h) usage; exit 0 ;;
    *) usage >&2; exit 2 ;;
  esac
done
shift $((OPTIND - 1))
case "$configuration" in
  Debug|Release) ;;
  *) usage >&2; exit 2 ;;
esac
case "$runtime" in
  ''|win-x64|win-arm64|osx-x64|osx-arm64|linux-x64|linux-arm64) ;;
  *) usage >&2; exit 2 ;;
esac
if [[ $# -ne 0 || ( -n "$version" && -z "$runtime" ) ]]; then
  usage >&2
  exit 2
fi

core_version=0.5.2
core_sha256=7995b8fc1e205a4885d238e5dbc2f9480ce0e291eaecfaa030c12609e46e9de7
package="Parley.Core.$core_version.nupkg"
feed="$root/.local/nuget"

verify_package() {
  local hash
  [[ -f "$1" ]] || return 1
  if command -v sha256sum >/dev/null 2>&1; then
    hash=$(sha256sum < "$1") || return 1
  else
    hash=$(shasum -a 256 < "$1") || return 1
  fi
  [[ "${hash%% *}" == "$core_sha256" ]]
}

if ! verify_package "$feed/$package"; then
  mkdir -p "$feed"
  temporary=$(mktemp "$feed/$package.XXXXXX")
  trap 'rm -f "$temporary"' EXIT
  curl --fail --silent --show-error --location --retry 2 \
    "https://github.com/DanilChizhikov/parley-core/releases/download/$core_version/$package" \
    --output "$temporary"
  if ! verify_package "$temporary"; then
    echo 'error: Parley Core package checksum mismatch' >&2
    exit 1
  fi
  mv -f "$temporary" "$feed/$package"
  trap - EXIT
fi

cd "$root"
if [[ -z "$runtime" ]]; then
  exec dotnet build Parley.slnx --configuration "$configuration"
fi

output="$root/artifacts/parley-desktop/$configuration/$runtime"
set -- dotnet publish "$project" --configuration "$configuration" --runtime "$runtime" \
  --self-contained true --output "$output"
if [[ -n "$version" ]]; then
  set -- "$@" "-p:Version=$version"
fi
exec "$@"
