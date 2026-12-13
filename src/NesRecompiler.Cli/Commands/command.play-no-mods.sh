#!/usr/bin/env bash
exec "$(dirname -- "${BASH_SOURCE[0]}")/command.play.sh" "$@" --no-mods
