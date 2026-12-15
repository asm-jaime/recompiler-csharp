#!/bin/bash
set -eo pipefail
here=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$here/../.." && pwd)
roms=$(cd "${GENESIS_ROMS:-$repo/resources.roms.genesis}" && pwd)
out=$(mkdir -p "$1" && cd "$1" && pwd)
shift
record=false
resources=false
while [[ ${1:-} == --* ]]; do
  case $1 in
    --record) record=true ;;
    --resources) resources=true ;;
    *) echo "unknown option $1"; exit 2 ;;
  esac
  shift
done
games=("$@")
if [[ ${#games[@]} -eq 0 ]]; then
  for image in "$roms"/*.bin; do
    [[ -f $image ]] || { echo "No .bin files in $roms" >&2; exit 2; }
    name=${image##*/}
    games+=("${name%.bin}")
  done
fi
dotnet build -c Release "$repo/src/GenesisRecompiler.Cli" --nologo -v:q
for game in "${games[@]}"; do
  mkdir "$out/$game"
  dotnet "$repo/src/GenesisRecompiler.Cli/bin/Release/net10.0/genesis-recompile.dll" "$roms/$game.bin" "$out/$game"
  dotnet build -c Release --nologo -v:q "$out/$game"
done
for game in "${games[@]}"; do
  projects=("$out/$game"/*.csproj)
  dll=$out/$game/bin/Release/net10.0/$(basename "${projects[0]}" .csproj).dll
  shots=$out/shots-$game
  mkdir "$shots"
  result=$(cd "$out/$game" && dotnet "$dll" --script "$here/script.examples.txt" "$shots" "$roms/$game.bin" --original)
  baseline=$repo/resources.games.genesis/validation/baseline/$game.sha1
  if [[ $result == *"stopped at"* ]]; then
    echo "$game: CRASH $result" >&2
    exit 1
  elif $record; then
    mkdir -p "$(dirname "$baseline")"
    (cd "$shots" && sha1sum *.png) > "$baseline"
    echo "$game: baseline recorded ($result)"
  elif [[ ! -f $baseline ]]; then
    echo "$game: plays, no baseline yet ($result)"
  elif (cd "$shots" && sha1sum *.png) | diff -q - "$baseline" > /dev/null; then
    echo "$game: shots equal"
  else
    echo "$game: SHOTS DIFFER" >&2
    exit 1
  fi
  if $resources; then
    copy=$out/rom-$game
    mkdir -p "$copy"
    cp "$roms/$game.bin" "$copy/$game.bin"
    if [[ ! -f $copy/resources/resources.txt || ! -f $copy/resources/sounds.txt ]]; then
      (cd "$out/$game" && dotnet "$dll" --extract "$here/script.examples.txt" "$copy/resources" "$copy/$game.bin" 2>&1) | grep -E "^resources in|^sounds in" | sed "s/^/$game: extracted /"
    fi
    shots=$out/shots-resources-$game
    mkdir "$shots"
    log=$( (cd "$out/$game" && dotnet "$dll" --script "$here/script.examples.txt" "$shots" "$copy/$game.bin" 2>&1) )
    echo "$log" | grep -E "refused|^resources in|^pixels drawn|^sounds played|^68000 sound writes|stopped at" | sed "s/^/$game: /"
    if cmp -s "$out/shots-$game/sound.wav" "$shots/sound.wav"; then
      echo "$game: sound with resources equal"
    else
      echo "$game: SOUND WITH RESOURCES DIFFERS" >&2
      exit 1
    fi
    if diff -q <(cd "$out/shots-$game" && sha1sum *.png) <(cd "$shots" && sha1sum *.png) > /dev/null; then
      echo "$game: shots with resources equal"
    else
      echo "$game: SHOTS WITH RESOURCES DIFFER" >&2
      exit 1
    fi
  fi
done
