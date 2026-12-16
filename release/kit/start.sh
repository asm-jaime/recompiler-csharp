#!/usr/bin/env bash
set -euo pipefail
cd -- "$(dirname -- "${BASH_SOURCE[0]}")"

download() {
  if command -v curl >/dev/null; then
    curl -fsSL -o "$2" "$1"
  elif command -v wget >/dev/null; then
    wget -qO "$2" "$1"
  else
    echo "Need curl or wget to download $1" >&2
    exit 1
  fi
}

install_package() {
  local label=$1 apt=$2 dnf=$3 pacman=$4 zypper=$5
  echo "Installing $label. Your system may ask for your password."
  if command -v apt-get >/dev/null; then
    sudo apt-get update -qq && sudo apt-get install -y -qq "$apt"
  elif command -v dnf >/dev/null; then
    sudo dnf install -y -q "$dnf"
  elif command -v pacman >/dev/null; then
    sudo pacman -S --needed --noconfirm "$pacman"
  elif command -v zypper >/dev/null; then
    sudo zypper --non-interactive install "$zypper"
  else
    echo "Install $label with your package manager, then run ./start.sh again." >&2
    exit 1
  fi
}

has_python() {
  command -v python3 >/dev/null && python3 -c 'import sys; sys.exit(sys.version_info < (3, 9))'
}

has_sdl() {
  { ldconfig -p 2>/dev/null || /sbin/ldconfig -p 2>/dev/null || true; } | grep -q 'libSDL2-2\.0\.so\.0'
}

has_sdk() {
  command -v dotnet >/dev/null && dotnet --list-sdks 2>/dev/null | grep -q '^10\.'
}

if ! has_python; then
  install_package "Python 3" python3 python3 python python3
fi
if ! has_sdl; then
  install_package "SDL2 for the game window" libsdl2-2.0-0 SDL2 sdl2 libSDL2-2_0-0
fi
if ! has_sdk && [[ -x $HOME/.dotnet/dotnet ]]; then
  export DOTNET_ROOT=$HOME/.dotnet PATH=$HOME/.dotnet:$PATH
fi
if ! has_sdk; then
  echo "Installing the .NET 10 SDK into $HOME/.dotnet. This happens once."
  installer=$(mktemp)
  download https://dot.net/v1/dotnet-install.sh "$installer"
  bash "$installer" --channel 10.0 --install-dir "$HOME/.dotnet" >/dev/null
  rm -f "$installer"
  export DOTNET_ROOT=$HOME/.dotnet PATH=$HOME/.dotnet:$PATH
fi
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 NES_KIT_START=./start.sh
exec python3 tools/kit.py "$@"
