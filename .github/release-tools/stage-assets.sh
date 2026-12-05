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
if [[ "$actual_size" != "$expected_size" ]]; then
  echo "::error::The package size does not match the feed for $CHANNEL."
  exit 1
fi

mkdir -p dist
cp "$feed" "packages/$package" dist/
suffix=".$INSTALLER"
if [[ "$INSTALLER" == Setup.exe ]]; then
  suffix="-$INSTALLER"
fi
cp "${installers[0]}" "dist/Parley.Desktop-$VERSION-$RID$suffix"
