#!/usr/bin/env bash
set -euo pipefail
if (( $# < 3 )); then
    echo "Usage: compare-game.sh image.nes Game.dll frames [frame=buttons ...]" >&2
    exit 2
fi
here=$(cd "$(dirname "$0")" && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
"$here/record-dendy.sh" "$1" "$work/reference" "${@:3}"
dotnet "$2" "$1" --record "$work/generated" "${@:3}"
status=0
python3 "$here/compare.py" "$work/reference" "$work/generated" "$3" || status=1
"$here/compare-pcm.sh" "$work/reference" "$work/generated" "$3" || status=1
exit "$status"
