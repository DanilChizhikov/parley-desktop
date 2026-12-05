#!/usr/bin/env bash
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
version=''

usage() {
  echo 'Usage: aur-recipe.sh -v <stable version> [-h] <directory with Debian packages>'
  echo 'Writes a PKGBUILD with SHA-256 checks for the amd64 and arm64 packages to stdout.'
}

while getopts 'v:h' option; do
  case "$option" in
    v) version="$OPTARG" ;;
    h) usage; exit 0 ;;
    *) usage >&2; exit 2 ;;
  esac
done
shift $((OPTIND - 1))
if [[ $# -ne 1 || ! "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
  usage >&2
  exit 2
fi

packages="$1"
amd64=$(sha256sum < "$packages/parley-desktop_${version}_amd64.deb")
arm64=$(sha256sum < "$packages/parley-desktop_${version}_arm64.deb")
sed -e "s/@VERSION@/$version/g" -e "s/@AMD64_SHA256@/${amd64%% *}/g" \
  -e "s/@ARM64_SHA256@/${arm64%% *}/g" "$root/packaging/aur/PKGBUILD.in"
