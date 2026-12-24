#!/usr/bin/env bash
set -euo pipefail
cd -- "$(dirname -- "${BASH_SOURCE[0]}")"
target_host=""
target_folder=""
target_runtime="win-x64"
if [[ -f command.release.settings ]]; then
  source ./command.release.settings
fi

usage() {
  echo "Usage: ./command.release.sh [release|push|package|show] [--host USER@HOST|local] [--folder GAME_DIR] [--runtime win-x64|linux-x64]"
  echo "package builds a DLL and JSON ZIP only. release (default) also installs and approves this mod."
}

action=release
if [[ $# -gt 0 && $1 != --* && $1 != -h ]]; then
  action=$1
  shift
fi
while [[ $# -gt 0 ]]; do
  case $1 in
    --host) target_host=$2; shift 2 ;;
    --folder) target_folder=$2; shift 2 ;;
    --runtime) target_runtime=$2; shift 2 ;;
    --help|-h) usage; exit 0 ;;
    *) usage >&2; exit 2 ;;
  esac
done
if [[ $target_host == local ]]; then
  target_host=""
fi

shopt -s nullglob
projects=(*.csproj)
if [[ ${#projects[@]} != 1 ]]; then
  echo "Expected one mod project beside this script." >&2
  exit 2
fi
name=${projects[0]%.csproj}
if [[ ! $name =~ ^[a-zA-Z0-9_][a-zA-Z0-9_.-]*$ || ! -f $name.json ]]; then
  echo "Expected a simple project name and matching $name.json profile." >&2
  exit 2
fi
case $action in
  show)
    printf 'mod: %s\nhost: %s\nfolder: %s\nruntime: %s\n' "$name" "${target_host:-local}" "${target_folder:-none}" "$target_runtime"
    exit 0 ;;
  package) ;;
  release|push)
    if [[ -z $target_folder || ( $target_runtime != linux-x64 && $target_runtime != win-x64 ) ]]; then
      usage >&2
      exit 2
    fi
    if [[ -n $target_host && ( ! $target_host =~ ^[a-zA-Z0-9_][a-zA-Z0-9_.@-]*$ || ! $target_folder =~ ^[a-zA-Z0-9_./:\ -]+$ ) ]]; then
      echo "Invalid SSH target or game folder." >&2
      exit 2
    fi ;;
  *) usage >&2; exit 2 ;;
esac

mkdir -p artifacts
work=$(mktemp -d artifacts/build.XXXXXXXX)
trap 'rm -rf "$work"' EXIT
dotnet build "$name.csproj" -c Release -warnaserror -o "$work" -v quiet
digest=$(sha256sum "$work/$name.dll" | cut -d' ' -f1)
archive="artifacts/$name.zip"
zip -jq "$work/$name.zip" "$work/$name.dll" "$name.json"
mv "$work/$name.zip" "$archive"
printf 'package: %s/%s\nDLL SHA-256: %s\n' "$PWD" "$archive" "$digest"
if [[ $action == package ]]; then
  exit 0
fi

install_mod() {
  local folder=$1 package=$2 mod=$3 hash=$4
  local trust="$folder/trusted-mods.txt"
  mkdir -p "$folder/mods" "$folder/mods-disabled"
  unzip -oq "$package" -d "$folder/mods"
  [[ $(sha256sum "$folder/mods/$mod.dll" | cut -d' ' -f1) == "$hash" ]] || return 1
  if [[ ! -f $trust ]] || ! grep -iqx "$hash[[:space:]]*" "$trust"; then
    printf '\n%s\n' "$hash" >> "$trust"
  fi
}

if [[ -z $target_host ]]; then
  install_mod "$target_folder" "$archive" "$name" "$digest"
else
  upload="$target_folder/$name-${work##*/}.zip"
  scp -q -o BatchMode=yes "$archive" "$target_host:$upload"
  if [[ $target_runtime == win-x64 ]]; then
    command=$(cat <<PS
\$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath '$target_folder'
New-Item -ItemType Directory -Force -Path mods,mods-disabled | Out-Null
Expand-Archive -LiteralPath '$upload' -DestinationPath mods -Force
if ((Get-FileHash -LiteralPath 'mods/$name.dll').Hash -ne '$digest') { throw 'DLL mismatch' }
if (!(Test-Path trusted-mods.txt) -or (Get-Content trusted-mods.txt) -notcontains '$digest') {
    Add-Content -Path trusted-mods.txt -Value @('','$digest') -Encoding Ascii
}
Remove-Item -LiteralPath '$upload'
PS
)
    ssh -o BatchMode=yes "$target_host" "powershell -NoProfile -NonInteractive -Command \"${command//$'\n'/;}\""
  else
    {
      declare -f install_mod
      printf "install_mod '%s' '%s' '%s' '%s'\nrm -- '%s'\n" "$target_folder" "$upload" "$name" "$digest" "$upload"
    } | ssh -o BatchMode=yes "$target_host" 'bash -es'
  fi
fi
echo "Installed and approved $name in ${target_host:-local}:$target_folder/mods. Restart the game."
