# From the main menu: bash tools/stride-devbox/control.sh script < tools/stride-devbox/example.sh
# click looks up the button's window-relative centre in the latest F12 dump.
# For a raw click at (640, 274) instead:
# xdotool mousemove --window "$WIN" 640 274 sleep 0.2 mousedown 1 sleep 0.2 mouseup 1
click "Single player"
capture
click "Open lobby"
capture 'Playing as: Spectator.*S: start game'

# Hold S long enough for the game to see it even at a low frame rate.
xdotool key --delay 200 s
capture '^Spectator .*Tick .*Wheel: zoom'

# Uncomment to zoom in one wheel step and take another screenshot:
# xdotool mousemove --window "$WIN" 640 360 click 4
# capture
