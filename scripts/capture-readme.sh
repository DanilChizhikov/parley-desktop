#!/usr/bin/env bash
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd -P)"
project="$root/scripts/ScreenshotCapture/Parley.Desktop.Screenshots.csproj"
output="$root/docs"
scenes=(showcase agents lead images usages)

usage() {
  echo 'Usage: capture-readme.sh [-s showcase|agents|lead|images|usages] [-o directory] [-h]'
  echo 'Renders README screenshots from isolated Parley preview scenarios.'
}

while getopts 's:o:h' option; do
  case "$option" in
    s) scenes=("$OPTARG") ;;
    o) output="$OPTARG" ;;
    h) usage; exit 0 ;;
    *) usage >&2; exit 2 ;;
  esac
done
shift $((OPTIND - 1))
if [[ $# -ne 0 || -z "$output" ]]; then
  usage >&2
  exit 2
fi
for scene in "${scenes[@]}"; do
  case "$scene" in
    showcase|agents|lead|images|usages) ;;
    *) usage >&2; exit 2 ;;
  esac
done

case "$output" in
  /*|[A-Za-z]:[\\/]*) ;;
  *) output="$root/$output" ;;
esac

workspace=$(mktemp -d /tmp/parley-readme.XXXXXX)
trap 'rm -rf -- "$workspace"' EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

cd "$root"
dotnet build "$project" --configuration Release
capture="$root/scripts/ScreenshotCapture/bin/Release/net10.0/Parley.Desktop.Screenshots.dll"
for scene in "${scenes[@]}"; do
  dotnet "$capture" "$scene" "$workspace" "$workspace/parley-$scene.png"
  test -s "$workspace/parley-$scene.png"
done

mkdir -p "$output"
for scene in "${scenes[@]}"; do
  target="$output/parley-$scene.png"
  if [[ -L "$target" || -d "$target" ]]; then
    echo "Not a regular screenshot destination: $target" >&2
    exit 1
  fi
done
for scene in "${scenes[@]}"; do
  cp "$workspace/parley-$scene.png" "$output/parley-$scene.png"
done
printf 'Screenshots written to %s\n' "$output"
