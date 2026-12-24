#!/bin/zsh
# Builds the dynamic library and the C consumer, then runs it with a server of its own on 127.0.0.1.
# usage: run-consumer.sh <wired3> <build folder> [debug|release]
set -eu
server=$1; build=$2; configuration=${3:-debug}
root=${0:A:h:h}
library=${WIRED_SWIFT_PATH:-$build/checkouts/WiredSwift}
specification=$library/Sources/WiredSwift/Resources/wired.xml
swift build --package-path "$root/Bridge" --scratch-path "$build" -c "$configuration" -j 4 --product WiredBridge >&2
products=$(swift build --package-path "$root/Bridge" --scratch-path "$build" -c "$configuration" --show-bin-path)

work=$(mktemp -d "${TMPDIR:-/tmp}/wired-consumer.XXXXXX")
clang -std=c11 -Wall -Wextra -Werror -pedantic -I "$root/Bridge/Sources/CWiredBridge/include" \
  "$root/Bridge/Consumer/consumer.c" -L "$products" -lWiredBridge -Wl,-rpath,"$products" -o "$work/consumer"
port=$(python3 -c 'import socket; s = socket.socket(); s.bind(("127.0.0.1", 0)); print(s.getsockname()[1])')
mkdir -p "$work/server/etc" "$work/server/files"
print -r -- "[server]
files = $work/server/files
name = Consumer Trial
description =
port = $port
listen_address = 127.0.0.1
[settings]
register_with_trackers = no
trackers = []
reindex_interval = 0
[advanced]
compression = ALL
cipher = SECURE_ONLY
checksum = SECURE_ONLY
[security]
strict_identity = yes" > "$work/server/etc/config.ini"
"$server" --working-directory "$work/server" --spec "$specification" > "$work/server.log" 2>&1 &
pid=$!
trap 'kill $pid 2>/dev/null; wait $pid 2>/dev/null; [[ -n $work && -d $work/server ]] && rm -rf -- "$work"' EXIT
for i in {1..100}; do nc -z 127.0.0.1 "$port" 2>/dev/null && break; sleep 0.1; done
"$work/consumer" "$work/data" "$specification" 127.0.0.1 "$port"
