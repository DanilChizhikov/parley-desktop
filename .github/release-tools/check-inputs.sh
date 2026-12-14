#!/usr/bin/env bash
set -euo pipefail

missing=0
for path in Parley.slnx Directory.Build.props lib/Parley.Core.dll src/Parley.Desktop/Parley.Desktop.csproj \
  packaging/Parley.Desktop.ico packaging/Parley.Desktop.icns packaging/Parley.Desktop.png; do
  if [[ ! -s "$path" ]]; then
    echo "::error file=$path::Missing Desktop release input: $path"
    missing=1
  fi
done
exit "$missing"
