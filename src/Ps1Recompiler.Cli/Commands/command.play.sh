#!/usr/bin/env bash
set -euo pipefail

project_dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
disc="game.chd"
if [[ -f $project_dir/command.release.settings ]]; then
  source "$project_dir/command.release.settings"
fi

cd "$project_dir"
exec dotnet run -c Release --project Game.csproj -- "$disc" --play "$@"
