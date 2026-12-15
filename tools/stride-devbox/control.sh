#!/usr/bin/env bash
set -euo pipefail
container="gsg-stride-devbox-$(id -u)"
if [[ ${1:-} == stop ]]; then
    exec docker stop -t 5 "$container"
fi

exec docker exec -i "$container" bash -eu -o pipefail -c '
    if [[ ! -s /tmp/game-session ]]; then
        echo "Wait for --interactive to print Ready at the main menu." >&2
        exit 1
    fi
    mapfile -t session < /tmp/game-session
    export DISPLAY=${session[0]} XAUTHORITY=${session[1]}
    pid=${session[2]}
    WIN=${session[3]}
    source /devbox/ui.sh
    xdotool windowfocus "$WIN"
    case ${1:-} in
        capture) capture "${2:-}" ;;
        click) click "${2:?Missing control name}"; capture ;;
        xdotool) shift; xdotool "$@" ;;
        script) source /dev/stdin ;;
        *) echo "Usage: control.sh capture [pattern] | click NAME | xdotool ARGS... | script < FILE | stop" >&2; exit 2 ;;
    esac
' control "$@"
