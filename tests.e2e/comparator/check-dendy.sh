#!/usr/bin/env bash
set -euo pipefail
: "${BIZHAWK:?Set BIZHAWK to the extracted BizHawk 2.11 Linux directory}"
export MONO_PATH="$BIZHAWK/dll"
export LD_LIBRARY_PATH="$MONO_PATH${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
echo "0144e6e236be68ce126eb771dcb5a9ae7c153a083fa0333f345ac37b4a60acf7  $MONO_PATH/BizHawk.Emulation.Cores.dll" | sha256sum --check
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
mcs -sdk:4.7.2 -r:Facades/netstandard -main:DendyProbe -out:"$work/Probe.exe" -lib:"$MONO_PATH" -r:BizHawk.Common,BizHawk.Emulation.Common,BizHawk.Emulation.Cores "$(dirname "$0")/DendyProbe.cs" "$(dirname "$0")/CartridgeProbe.cs" "$(dirname "$0")/CartridgeProfile.cs"

mono "$work/Probe.exe" "$BIZHAWK/gamedb" "$work" "$(dirname "$0")/../../fixtures/dendy-nrom.txt" \
    "$(dirname "$0")/../../fixtures/dendy-sta-cld.txt" \
    "$(dirname "$0")/../../fixtures/dendy-ldx-lda.txt" \
    "$(dirname "$0")/../../fixtures/dendy-txs-bpl.txt" \
    "$(dirname "$0")/../../fixtures/dendy-jsr-rts.txt" \
    "$(dirname "$0")/../../fixtures/dendy-oam.txt" \
    "$(dirname "$0")/../../fixtures/dendy-dmc.txt"
