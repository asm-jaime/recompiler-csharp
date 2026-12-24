#!/usr/bin/env bash
set -euo pipefail

target_host=""
target_folder=""
target_runtime="win-x64"

sdl_version="2.32.10"
sdl_zip_sha256="6cf9706eefd0a4a06dc764007934d428afaf029fabdd408a9e646048c91e18fb"
sdl_dll_sha256="b37740a72a7a9706216df9f0134894bb7a850b356fd149398c67d874cbcfacb4"
disc="game.chd"
bios=""
game_name="PlayStation game"
program_name="Game"

project_dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
settings="$project_dir/command.release.settings"
if [[ -f $settings ]]; then
  source "$settings"
fi

usage() {
  cat <<EOF
command.release.sh [COMMAND] [OPTIONS]

COMMANDS
  release            (default) publish $game_name with its disc and push changed files
  push               alias for release
  show               print the target

OPTIONS (defaults at the top of this script, then command.release.settings next to it)
  --host USER@HOST   ssh target; "" or local for a folder on this machine   (now: ${target_host:-local})
  --folder PATH      game folder on the target                              (now: ${target_folder:-none})
  --disc FILE        CHD, BIN, CUE or ISO image to ship                     (now: $disc)
  --runtime RID      win-x64 or linux-x64                                   (now: $target_runtime)
  --full             push every file, not only the changed ones
EOF
}

command_name="release"
if [[ $# -gt 0 && ${1:-} != --* ]]; then
  command_name=$1
  shift
fi

full_push=0
while [[ $# -gt 0 ]]; do
  case $1 in
    --host) target_host=$2; shift 2 ;;
    --disc) disc=$2; shift 2 ;;
    --folder) target_folder=$2; shift 2 ;;
    --runtime) target_runtime=$2; shift 2 ;;
    --full) full_push=1; shift ;;
    -h|--help) usage; exit 0 ;;
    *) usage; exit 2 ;;
  esac
done
if [[ $target_host == local ]]; then
  target_host=""
fi

windows_target() {
  [[ $target_runtime == win-* ]]
}

remote() {
  ssh -o BatchMode=yes "$target_host" "$1"
}

windows_path() {
  printf '%s' "${1//\//\\}"
}

sdl_for_windows() {
  local cache="$project_dir/artifacts/release/sdl2-$sdl_version"
  if [[ ! -f $cache/SDL2.dll ]]; then
    mkdir -p "$cache"
    curl -fsSL -o "$cache/sdl2.zip" "https://github.com/libsdl-org/SDL/releases/download/release-$sdl_version/SDL2-$sdl_version-win32-x64.zip"
    echo "$sdl_zip_sha256  $cache/sdl2.zip" | sha256sum -c --quiet || return 1
    unzip -q -o "$cache/sdl2.zip" -d "$cache"
  fi
  echo "$sdl_dll_sha256  $cache/SDL2.dll" | sha256sum -c --quiet || return 1
  printf '%s' "$cache"
}

release() {
  if [[ -z $target_folder ]]; then
    echo "no target folder: pass --folder or set target_folder in command.release.settings" >&2
    exit 2
  fi

  disc=$(cd "$project_dir" && realpath -m -- "$disc")
  if [[ ! -f $disc ]]; then
    echo "no disc image at $disc: pass --disc or set disc in command.release.settings" >&2
    exit 2
  fi
  local disc_name="game.${disc##*.}"
  disc_name=${disc_name,,}
  if [[ $target_runtime != win-x64 && $target_runtime != linux-x64 ]]; then
    echo "Expected win-x64 or linux-x64" >&2
    exit 2
  fi
  if [[ -n $target_host ]]; then
    if [[ ! $target_host =~ ^[a-zA-Z0-9_][a-zA-Z0-9_.@-]*$ || ! $target_folder =~ ^[a-zA-Z0-9_./:\ -]+$ ]]; then
      echo "Invalid remote host or path" >&2
      exit 2
    fi
  fi
  work=$(mktemp -d)
  trap 'rm -rf "$work"' EXIT
  local stage="$work/game"
  local manifests="$project_dir/artifacts/release/manifests"
  local key
  key=$(printf '%s|%s|%s' "${target_host:-local}" "$target_folder" "$target_runtime" | sha256sum | cut -c1-16)
  local manifest="$manifests/$key.txt"

  echo "build: dotnet publish $program_name ($target_runtime)"
  dotnet publish "$project_dir/$program_name.csproj" -c Release -r "$target_runtime" --self-contained -o "$stage" -v quiet -nologo
  if [[ $disc_name == game.cue ]]; then
    disc_name=$(basename -- "$disc")
    cp "$disc" "$stage/$disc_name"
    local track
    while IFS= read -r track; do
      cp "$(dirname -- "$disc")/$track" "$stage/$track"
    done < <(tr -d '\r' < "$disc" | sed -nE 's/^ *FILE +"([^"]+)".*/\1/p')
  else
    cp "$disc" "$stage/$disc_name"
  fi
  if [[ -f $project_dir/controls.json ]]; then
    cp "$project_dir/controls.json" "$stage/"
  fi
  if [[ -n $bios ]]; then
    mkdir -p "$stage/bios"
    cp "$bios" "$stage/bios/"
  fi
  local version name
  for version in "$stage"/mods/*-*/; do
    [[ -d $version ]] || continue
    name=$(basename -- "$version")
    if windows_target; then
      printf '@call "%%~dp0play.bat" %%* --mod %s\r\n' "$name" > "$stage/play-$name.bat"
    else
      printf '#!/usr/bin/env bash\nexec "$(dirname -- "${BASH_SOURCE[0]}")/play.sh" "$@" --mod %s\n' "$name" > "$stage/play-$name.sh"
      chmod +x "$stage/play-$name.sh"
    fi
  done
  if windows_target; then
    local sdl
    sdl=$(set -e; sdl_for_windows)
    cp "$sdl/SDL2.dll" "$sdl/README-SDL.txt" "$stage/"
    printf '@call "%%~dp0play.bat" %%* --no-mods\r\n' > "$stage/play-no-mods.bat"
    printf '@echo off\r\ncd /d "%%~dp0"\r\nGame.exe "%s" --play %%*\r\nif errorlevel 1 (\r\n  echo.\r\n  echo Game stopped with an error.\r\n  pause\r\n)\r\n' "$disc_name" > "$stage/play.bat"
  else
    printf '#!/usr/bin/env bash\ncd -- "$(dirname -- "${BASH_SOURCE[0]}")" && exec ./Game "%s" --play "$@"\n' "$disc_name" > "$stage/play.sh"
    printf '#!/usr/bin/env bash\nexec "$(dirname -- "${BASH_SOURCE[0]}")/play.sh" "$@" --no-mods\n' > "$stage/play-no-mods.sh"
    chmod +x "$stage/play.sh" "$stage/play-no-mods.sh" "$stage/Game"
  fi

  mkdir -p "$manifests"
  local current
  current="$work/current"
  (cd "$stage" && find . -type f ! -name '*.tar' -printf '%P\n' | LC_ALL=C sort | xargs -d '\n' sha256sum) > "$current"
  local changed
  changed="$work/changed"
  if [[ $full_push -eq 1 || ! -f $manifest ]]; then
    cut -c67- "$current" > "$changed"
  else
    LC_ALL=C comm -13 <(LC_ALL=C sort "$manifest") <(LC_ALL=C sort "$current") | cut -c67- > "$changed"
  fi

  local count
  count=$(wc -l < "$changed")
  if [[ $count -eq 0 ]]; then
    echo "up to date: ${target_host:-local}:$target_folder"
    rm -f "$current" "$changed"
    return
  fi

  local package="$work/update-$key.tar"
  tar -cf "$package" -C "$stage" -T "$changed"
  echo "push: $count changed files ($(du -h "$package" | cut -f1)) to ${target_host:-local}:$target_folder"
  if [[ -z $target_host ]]; then
    mkdir -p "$target_folder"
    tar -xf "$package" -C "$target_folder"
  elif windows_target; then
    local folder
    folder=$(windows_path "$target_folder")
    remote "if not exist \"$folder\" mkdir \"$folder\""
    scp -q "$package" "$target_host:$target_folder/game-update.tar"
    if ! remote "tar -xf \"$target_folder/game-update.tar\" -C \"$target_folder\" && del \"$folder\\game-update.tar\""; then
      echo "the update did not unpack: is the game still running on the target? Close it and run again." >&2
      exit 1
    fi
  else
    remote "mkdir -p '$target_folder'"
    scp -q "$package" "$target_host:$target_folder/game-update.tar"
    remote "tar -xf '$target_folder/game-update.tar' -C '$target_folder' && rm '$target_folder/game-update.tar'"
  fi
  rm -f "$package" "$changed"
  mv "$current" "$manifest"
  echo "released to ${target_host:-local}:$target_folder"
}

case $command_name in
  release|push) release ;;
  show)
    echo "host:    ${target_host:-local}"
    echo "folder:  ${target_folder:-none}"
    echo "runtime: $target_runtime"
    echo "disc:    $disc"
    ;;
  *) usage; exit 2 ;;
esac
