#!/usr/bin/env bash
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
configuration=Release
skip_build=false

usage() {
  echo 'Usage: run.sh [-c Debug|Release] [-s] [-h] [-- <app arguments>]'
  echo 'Builds and starts Desktop. Use -s to start an existing build.'
}

while getopts 'c:sh' option; do
  case "$option" in
    c) configuration="$OPTARG" ;;
    s) skip_build=true ;;
    h) usage; exit 0 ;;
    *) usage >&2; exit 2 ;;
  esac
done
shift $((OPTIND - 1))

case "$configuration" in
  Debug|Release) ;;
  *) usage >&2; exit 2 ;;
esac

if [[ "$skip_build" == false ]]; then
  "$root/scripts/build.sh" -c "$configuration"
fi

cd "$root"
exec dotnet run --project src/Parley.Desktop --configuration "$configuration" --no-build -- "$@"
