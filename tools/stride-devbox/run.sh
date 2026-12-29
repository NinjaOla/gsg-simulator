#!/usr/bin/env bash
set -euo pipefail
export LD_LIBRARY_PATH=/game/runtimes/linux-x64/native:/tmp
ln -s /usr/lib/x86_64-linux-gnu/libSDL2-2.0.so.0 /tmp/libSDL2.so
ln -s /usr/lib/x86_64-linux-gnu/libvulkan.so.1 /tmp/libvulkan.so
ln -s /usr/lib/x86_64-linux-gnu/libfreetype.so.6 /tmp/libfreetype.so
export STRIDE_UI_TREE=/output/ui-tree.json
map=--small
if [[ ${1:-} == --editor ]]; then
    map=--editor
    shift
fi
if [[ ${1:-} == --spectator || ${1:-} == --interactive ]]; then
    if (( $# != 1 )); then
        echo "Use $1 without menu actions" >&2
        exit 2
    fi
    if [[ $map != --editor ]]; then map=--full-world; fi
fi
openbox >openbox.log 2>&1 &
launch=("$map")
if [[ $map == --editor ]]; then launch+=(/output/isles.world.json); fi
(cd /tmp && exec dotnet /game/SimEngine.Game.Ui.Stride.dll "${launch[@]}") >game.log 2>&1 &
pid=$!
trap 'kill "$pid" 2>/dev/null || true' EXIT

source /devbox/ui.sh
capture
if [[ ${1:-} == --interactive ]]; then
    printf '%s\n' "$DISPLAY" "$XAUTHORITY" "$pid" "$WIN" > /tmp/game-session
    echo "Ready at the main menu or editor. Use bash tools/stride-devbox/control.sh in another terminal."
    wait "$pid"
    exit
fi

if [[ ${1:-} == --spectator ]]; then
    source /devbox/example.sh
else
    for name in "$@"; do
        click "$name"
        capture
    done
fi
