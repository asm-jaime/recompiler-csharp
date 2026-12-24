#!/usr/bin/env bash
set -euo pipefail

target_host=""
target_folder=""
target_runtime="win-x64"

project_dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
cd "$project_dir"
if [[ -f command.release.settings ]]; then
  source ./command.release.settings
fi

usage() {
  cat <<EOF
command.release.sh [COMMAND] [OPTIONS]

COMMANDS
  release            (default) build this mod, copy it into the game and approve it
  push               alias for release
  package            build artifacts/release/NAME.tar only
  show               print the target

OPTIONS (defaults come from command.release.settings next to this script)
  --host USER@HOST   ssh target, or local for a folder on this machine   (now: ${target_host:-local})
  --folder PATH      folder that holds the game executable               (now: ${target_folder:-none})
  --runtime RID      win-x64 or linux-x64                                (now: $target_runtime)
  --force            replace files that were edited in the game folder

The mod folder holds one NAME.csproj and mods/. NAME.dll goes into the first
mods folder that has the mod's name, set as mod_name in the settings.
EOF
}

mod_name=${mod_name:-}
action=release
if [[ $# -gt 0 && $1 != -* ]]; then
  action=$1
  shift
fi
force=0
while [[ $# -gt 0 ]]; do
  case $1 in
    --host) target_host=$2; shift 2 ;;
    --folder) target_folder=$2; shift 2 ;;
    --runtime) target_runtime=$2; shift 2 ;;
    --force) force=1; shift ;;
    -h|--help) usage; exit 0 ;;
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
if [[ ! $name =~ ^[a-zA-Z0-9_][a-zA-Z0-9_.-]*$ || ! $mod_name =~ ^[a-zA-Z0-9_]+$ || ! -d mods/$mod_name ]]; then
  echo "Expected a simple project name and mod_name in command.release.settings with a matching mods folder." >&2
  exit 2
fi

case $action in
  show)
    printf 'mod:     %s (%s)\nhost:    %s\nfolder:  %s\nruntime: %s\n' "$mod_name" "$name" "${target_host:-local}" "${target_folder:-none}" "$target_runtime"
    exit 0 ;;
  package) ;;
  release|push)
    if [[ -z $target_folder || ( $target_runtime != win-x64 && $target_runtime != linux-x64 ) ]]; then
      usage >&2
      exit 2
    fi
    if [[ -n $target_host && ( ! $target_host =~ ^[a-zA-Z0-9_][a-zA-Z0-9_.@-]*$ || ! $target_folder =~ ^[a-zA-Z0-9_./:\ -]+$ ) ]]; then
      echo "Invalid remote host or path" >&2
      exit 2
    fi ;;
  *) usage >&2; exit 2 ;;
esac

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
stage="$work/stage"
mkdir -p "$stage" artifacts/release

echo "build: $name.dll"
dotnet build "$name.csproj" -c Release -o "$work/build" -v quiet -nologo
cp -r mods "$stage/mods"
cp "$work/build/$name.dll" "$stage/mods/$mod_name/$name.dll"
for version in "$stage/mods/$mod_name"-*/; do
  version=$(basename -- "$version")
  if [[ $target_runtime == win-x64 ]]; then
    printf '@call "%%~dp0play.bat" %%* --mod %s\r\n' "$version" > "$stage/play-$version.bat"
  else
    printf '#!/usr/bin/env bash\nexec "$(dirname -- "${BASH_SOURCE[0]}")/play.sh" "$@" --mod %s\n' "$version" > "$stage/play-$version.sh"
    chmod +x "$stage/play-$version.sh"
  fi
done
digest=$(sha256sum "$stage/mods/$mod_name/$name.dll" | cut -c1-64)
(cd "$stage" && find . -type f -printf '%P\n' | LC_ALL=C sort | xargs -d '\n' sha256sum) > "$work/current"
tar -cf "$work/$name.tar" -C "$stage" -T <(cut -c67- "$work/current")

if [[ $action == package ]]; then
  mv "$work/$name.tar" "artifacts/release/$name.tar"
  printf 'package: %s\nDLL SHA-256: %s\n' "$project_dir/artifacts/release/$name.tar" "$digest"
  exit 0
fi

key=$(printf '%s|%s|%s' "${target_host:-local}" "$target_folder" "$target_runtime" | sha256sum | cut -c1-16)
manifest="artifacts/release/$key.txt"
touch "$manifest"
old_digest=$(sed -n "s|^\([0-9a-f]\{64\}\)  mods/$mod_name/$name\.dll\$|\1|p" "$manifest")

powershell_remote() {
  local encoded
  encoded=$(printf '$ErrorActionPreference = "Stop"\n$ProgressPreference = "SilentlyContinue"\nSet-Location -LiteralPath "%s"\n%s' "$target_folder" "$1" | iconv -t UTF-16LE | base64 -w0)
  ssh -o BatchMode=yes "$target_host" "powershell -NoProfile -NonInteractive -OutputFormat Text -EncodedCommand $encoded" | tr -d '\r'
}

list_files() {
  cd -- "$1"
  if [[ ! -f Game.exe && ! -f Game && ! -f Game.dll ]]; then
    echo "no game in $1" >&2
    return 1
  fi
  local file
  for file in play-*; do
    [[ -f $file ]] && sha256sum -- "$file"
  done
  if [[ -d mods ]]; then
    find mods -type f -exec sha256sum {} +
  fi
}

install_files() {
  cd -- "$1"
  local package=$2 hash=$3 old=$4
  tar -xf "$package"
  touch trusted-mods.txt
  { grep -v -i -x -e "$hash[[:space:]]*" ${old:+-e "$old[[:space:]]*"} trusted-mods.txt || true; printf '%s\n' "$hash"; } > trusted-mods.new
  mv trusted-mods.new trusted-mods.txt
}

if [[ -z $target_host ]]; then
  (list_files "$target_folder") > "$work/found"
elif [[ $target_runtime == win-x64 ]]; then
  powershell_remote 'if (!(Test-Path Game.exe)) { throw "no game in this folder" }
$files = @(Get-ChildItem -File -Filter "play-*")
if (Test-Path mods) { $files += @(Get-ChildItem -File -Recurse mods) }
$root = (Get-Location).ProviderPath.TrimEnd("\") + "\"
foreach ($file in $files) { (Get-FileHash -LiteralPath $file.FullName).Hash.ToLower() + "  " + $file.FullName.Substring($root.Length).Replace("\", "/") }' > "$work/found"
else
  { declare -f list_files; printf "list_files '%s'\n" "$target_folder"; } | ssh -o BatchMode=yes "$target_host" 'bash -es' > "$work/found"
fi

awk 'function path() { return substr($0, 67) }
  FILENAME == ARGV[1] { released[path()] = $1; next }
  FILENAME == ARGV[2] { wanted[path()] = $1; next }
  (path() in wanted) && $1 != wanted[path()] && $1 != released[path()] { print path() }' "$manifest" "$work/current" "$work/found" > "$work/edited"
if [[ -s $work/edited && $force -eq 0 ]]; then
  echo "These files in the game folder were changed since the last release:" >&2
  sed 's/^/  /' "$work/edited" >&2
  echo "Copy the changes into this project first, or replace them with --force." >&2
  exit 1
fi

echo "copy: $(wc -l < "$work/current") files ($(du -h "$work/$name.tar" | cut -f1)) to ${target_host:-local}:$target_folder"
if [[ -z $target_host ]]; then
  (install_files "$target_folder" "$work/$name.tar" "$digest" "$old_digest")
else
  upload="$name-update.tar"
  scp -q -o BatchMode=yes "$work/$name.tar" "$target_host:$target_folder/$upload"
  if [[ $target_runtime == win-x64 ]]; then
    powershell_remote "tar -xf $upload
if (\$LASTEXITCODE -ne 0) { throw 'the mod did not unpack' }
Remove-Item -LiteralPath $upload
if ((Get-FileHash -LiteralPath 'mods/$mod_name/$name.dll').Hash -ne '$digest') { throw 'DLL mismatch' }
\$lines = @()
if (Test-Path trusted-mods.txt) { \$lines = @(Get-Content trusted-mods.txt | Where-Object { \$_.Trim() -and \$_.Trim() -notin '$digest', '$old_digest' }) }
Set-Content -Path trusted-mods.txt -Value (\$lines + '$digest') -Encoding Ascii"
  else
    { declare -f install_files; printf "install_files '%s' '%s' '%s' '%s'\nrm -- '%s'\n" "$target_folder" "$upload" "$digest" "$old_digest" "$upload"; } | ssh -o BatchMode=yes "$target_host" 'bash -es'
  fi
fi
mv "$work/current" "$manifest"
echo "released $mod_name to ${target_host:-local}:$target_folder. Restart the game to use it."
