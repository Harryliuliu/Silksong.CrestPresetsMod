#!/bin/bash
# Downloads the community libraries this mod compiles against into lib/ (from nuget.org).
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p lib
fetch() { # id version
  local id_lc; id_lc=$(echo "$1" | tr 'A-Z' 'a-z')
  local tmp; tmp=$(mktemp -d)
  curl -fsSL -o "$tmp/p.nupkg" "https://api.nuget.org/v3-flatcontainer/$id_lc/$2/$id_lc.$2.nupkg"
  unzip -q -o "$tmp/p.nupkg" "lib/netstandard2.1/$1.dll" -d "$tmp"
  cp "$tmp/lib/netstandard2.1/$1.dll" lib/
  rm -rf "$tmp"
  echo "lib/$1.dll ($2)"
}
fetch Silksong.DataManager 1.2.2
