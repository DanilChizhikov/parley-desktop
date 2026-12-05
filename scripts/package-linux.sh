#!/usr/bin/env bash
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
runtime=''
version=''

usage() {
  echo 'Usage: package-linux.sh -r linux-x64|linux-arm64 -v <version> [-h]'
  echo 'Packages the Release publish output as a Debian package in artifacts/parley-desktop/deb/.'
}

while getopts 'r:v:h' option; do
  case "$option" in
    r) runtime="$OPTARG" ;;
    v) version="$OPTARG" ;;
    h) usage; exit 0 ;;
    *) usage >&2; exit 2 ;;
  esac
done
shift $((OPTIND - 1))
case "$runtime" in
  linux-x64) architecture=amd64 ;;
  linux-arm64) architecture=arm64 ;;
  *) usage >&2; exit 2 ;;
esac
if [[ $# -ne 0 || ! "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-beta\.[0-9]+)?$ ]]; then
  usage >&2
  exit 2
fi

published="$root/artifacts/parley-desktop/Release/$runtime"
destination="$root/artifacts/parley-desktop/deb"
package="$destination/parley-desktop_${version}_${architecture}.deb"
test -x "$published/Parley.Desktop"

staging=$(mktemp -d)
trap 'rm -rf "$staging"' EXIT
tree="$staging/parley-desktop"
mkdir -p "$tree/DEBIAN" "$tree/opt/parley-desktop" "$tree/usr/bin" "$destination"
cp -R "$published/." "$tree/opt/parley-desktop/"
ln -s ../../opt/parley-desktop/Parley.Desktop "$tree/usr/bin/parley-desktop"
install -Dm644 "$root/packaging/parley-desktop.desktop" "$tree/usr/share/applications/parley-desktop.desktop"
install -Dm644 "$root/packaging/Parley.Desktop.png" "$tree/usr/share/icons/hicolor/512x512/apps/parley-desktop.png"
install -Dm644 "$root/LICENSE" "$tree/usr/share/doc/parley-desktop/copyright"

cat > "$tree/DEBIAN/control" <<EOF
Package: parley-desktop
Version: ${version/-beta./~beta.}
Section: devel
Priority: optional
Architecture: $architecture
Maintainer: Danil Chizhikov <DanilChizhikov@users.noreply.github.com>
Depends: ca-certificates, libc6, libegl1, libfontconfig1, libgcc-s1, libgl1, libgssapi-krb5-2, libice6, libicu76 | libicu74 | libicu72, libsm6, libssl3t64 | libssl3, libstdc++6, libx11-6, tzdata, zlib1g
Recommends: libsecret-tools
Homepage: https://github.com/DanilChizhikov/parley-desktop
Description: Desktop workspace for coding agents
EOF

dpkg-deb --root-owner-group -Zxz --build "$tree" "$staging/package.deb"
test "$(dpkg-deb --field "$staging/package.deb" Architecture)" = "$architecture"
mv -f "$staging/package.deb" "$package"
