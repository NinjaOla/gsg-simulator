capture() {
    local expected=${1:-} deadline=$((SECONDS + 120))
    rm -f ui-tree.json shot.png
    for ((i=0; SECONDS<deadline; i++)); do
        if ! kill -0 "$pid" 2>/dev/null; then
            cat game.log >&2
            exit 1
        fi
        if [[ -s ui-tree.json ]]; then
            if [[ -n $expected ]]; then
                if jq -e --arg pattern "$expected" 'any(.. | objects; (.text // "") | test($pattern; "m"))' ui-tree.json >/dev/null; then
                    # F12 runs during Update. Wait for another frame before capturing the rendered scene.
                    expected=
                elif jq -er '.. | objects | .text? // empty | select(test("Could not open session|Session ended:"))' ui-tree.json >&2; then
                    exit 1
                fi
                rm -f ui-tree.json
                continue
            fi
            import -window "$WIN" shot.png
            identify -format '%wx%h\n' shot.png | grep -Fx "$(jq -r '"\(.width)x\(.height)"' ui-tree.json)"
            return
        fi
        if ((i % 4 == 0)) && WIN=$(xdotool search --onlyvisible --pid "$pid" | head -1); then
            xdotool windowmove "$WIN" 20 40 windowfocus "$WIN" key --delay 150 F12
        fi
        sleep 0.25
    done
    echo "Timed out waiting for ${expected:-ui-tree.json}; see artifacts/stride/game.log" >&2
    exit 1
}

click() {
    local name=$1 x y
    read -r x y < <(jq -er --arg name "$name" '
        first(.. | objects | select(.name == $name and .effectivelyVisible and .enabled and .pixels))
        | "\(.pixels.centerX) \(.pixels.centerY)"' ui-tree.json) || {
        echo "No visible, enabled element named '$name' in ui-tree.json" >&2
        exit 1
    }
    xdotool mousemove --window "$WIN" "$x" "$y" sleep 0.2 mousedown 1 sleep 0.2 mouseup 1 sleep 0.3
}
