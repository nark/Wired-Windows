#!/bin/sh
# Brings the copy of the catalogue of the actions (App/src/Wired.ViewModels/actions.json) up to date with that of WiredSwift,
# which is the one of every client. With --check, only says whether it differs.
#
#     Scripts/actions.sh [--check] [path of WiredSwift, ../WiredSwift by default]
set -eu
root=$(cd "$(dirname "$0")/.." && pwd)
check=no
if [ "${1:-}" = "--check" ]; then check=yes; shift; fi
swift=${1:-${WIRED_SWIFT:-$root/../WiredSwift}}
from="$swift/Tests/WiredSwiftTests/Fixtures/actions.json"
to="$root/App/src/Wired.ViewModels/actions.json"
if [ ! -f "$from" ]; then echo "actions.sh: $from is not here" >&2; exit 2; fi
if cmp -s "$from" "$to"; then echo "actions.json is that of WiredSwift"; exit 0; fi
if [ "$check" = yes ]; then echo "actions.json differs from that of WiredSwift: run Scripts/actions.sh" >&2; exit 1; fi
cp "$from" "$to"
echo "actions.json brought from $from"
