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

cd "$root"
if [[ -z "$runtime" ]]; then
  exec dotnet build Parley.slnx --configuration "$configuration"
fi

output="$root/artifacts/parley-desktop/$configuration/$runtime"
set -- dotnet publish "$project" --configuration "$configuration" --runtime "$runtime" \
  --self-contained true --output "$output"
if [[ -n "$version" ]]; then
  set -- "$@" "-p:ParleyDesktopVersion=$version"
fi
exec "$@"
