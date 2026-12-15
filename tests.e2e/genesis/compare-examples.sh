#!/bin/bash
set -eo pipefail
here=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$here/../.." && pwd)
roms=$(cd "${GENESIS_ROMS:-$repo/resources.roms.genesis}" && pwd)
out=$(mkdir -p "$1" && cd "$1" && pwd)
shift
games=("$@")
if [[ ${#games[@]} -eq 0 ]]; then
  for image in "$roms"/*.bin; do
    [[ -f $image ]] || { echo "No .bin files in $roms" >&2; exit 2; }
    name=${image##*/}
    games+=("${name%.bin}")
  done
fi
dotnet build -c Release "$here/comparator" --nologo -v:q
failed=0
for game in "${games[@]}"; do
  mkdir "$out/$game"
  if summary=$(dotnet "$here/comparator/bin/Release/net10.0/genesis-compare.dll" "$roms/$game.bin" "$here/script.examples.txt" "$out/$game"); then
    :
  else
    failed=1
  fi
  echo "$summary" | grep -v "^report and" | sed "s/^/$game: /"
done
exit $failed
