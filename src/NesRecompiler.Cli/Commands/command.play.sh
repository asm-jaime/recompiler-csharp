#!/usr/bin/env bash
set -uo pipefail

project_dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
pause_after=1

if [[ ${1:-} == --run ]]; then
  shift
elif [[ ${1:-} == --no-terminal ]]; then
  pause_after=0
  shift
elif [[ ! -t 1 ]] && command -v x-terminal-emulator >/dev/null 2>&1; then
  exec x-terminal-emulator -e bash "$project_dir/${BASH_SOURCE[0]##*/}" --run "$@"
fi

cd -- "$project_dir"

result=0
dotnet run -c Release -p:UseAppHost=false --project Game.csproj -- rom.nes --play "$@" || result=$?
if (( result == 0 )); then
  printf '\nGame stopped.\n'
else
  printf '\nGame stopped with exit code %d.\n' "$result" >&2
fi
if (( pause_after )) && [[ -t 0 ]]; then
  printf 'Press Enter to close this window...'
  read -r _
fi
exit "$result"
