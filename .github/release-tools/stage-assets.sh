#!/usr/bin/env bash
set -euo pipefail
shopt -s nullglob

feed="packages/releases.$CHANNEL.json"
package=$(jq -er --arg id "Parley.Desktop-$RID" --arg version "$VERSION" '
  .Assets | select(length == 1) | .[0] |
  select(.PackageId == $id and .Version == $version) |
  .FileName | select(test("^[A-Za-z0-9._-]+-full\\.nupkg$"))
' "$feed")
installers=(packages/*."$INSTALLER")
if [[ "$INSTALLER" == Setup.exe ]]; then
  installers=(packages/*-Setup.exe)
fi
if [[ ${#installers[@]} != 1 || ! -s "${installers[0]}" || ! -s "packages/$package" ]]; then
  echo "::error::Expected one $INSTALLER and a full update package for $CHANNEL."
  exit 1
fi

actual_size=$(wc -c < "packages/$package" | tr -d '[:space:]')
expected_size=$(jq -er '.Assets[0].Size' "$feed")
expected_hash=$(jq -er '.Assets[0].SHA256 | select(test("^[A-Fa-f0-9]{64}$")) | ascii_downcase' "$feed")
if command -v sha256sum >/dev/null 2>&1; then
  hash=$(sha256sum < "packages/$package")
else
  hash=$(shasum -a 256 < "packages/$package")
fi
if [[ "$actual_size" != "$expected_size" || "${hash%% *}" != "$expected_hash" ]]; then
  echo "::error::The package size or SHA-256 does not match the feed for $CHANNEL."
  exit 1
fi

mkdir -p dist
cp "$feed" "packages/$package" dist/
suffix=".$INSTALLER"
if [[ "$INSTALLER" == Setup.exe ]]; then
  suffix="-$INSTALLER"
fi
cp "${installers[0]}" "dist/Parley.Desktop-$VERSION-$RID$suffix"
