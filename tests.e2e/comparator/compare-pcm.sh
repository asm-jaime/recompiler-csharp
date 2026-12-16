#!/usr/bin/env bash
set -euo pipefail
if (( $# != 3 )); then
    echo "Usage: compare-pcm.sh reference generated frames" >&2
    exit 2
fi
here=$(dirname "$0")
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
mcs -sdk:4.7.2 -out:"$work/Report.exe" "$here/PcmComparison.cs" "$here/PcmReport.cs"
mono "$work/Report.exe" "$@"
