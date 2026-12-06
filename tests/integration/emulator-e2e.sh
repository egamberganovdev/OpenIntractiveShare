#!/usr/bin/env bash
# Emulator end-to-end driver for the Android monitor APK on a local AVD.
#
# It starts the EmulatorProbe (PC side over real TLS), approves the pairing on
# the monitor through ADB, then injects real touch gestures and reports whether
# the session survived them. This is the closest automated substitute for a
# physical interactive monitor + Windows PC pair; it still does not exercise
# Windows GDI capture or SendInput.
#
# Usage:
#   tests/integration/emulator-e2e.sh [--fail-input] [--seconds N] [--keep-app]
#
#   --fail-input   inject a mouse sink failure (simulates Windows denying
#                  SendInput) to prove sensor actions cannot end a session
#   --seconds N    probe observation window (default 25)
#   --fps N        video frames per second pushed by the probe (default 10)
#   --jpeg PATH    video fixture pushed by the probe
#   --keep-app     do not restart the monitor app before the run
#
# Requirements: adb + a running emulator with the monitor APK installed, .NET SDK.

set -uo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
export PATH="$HOME/.dotnet:$PATH"

PKG=uz.openinteractive.share
MAIN=$PKG/.MainActivity
SECONDS_TO_RUN=25
FAIL_INPUT=0
KEEP_APP=0
FPS=10
JPEG=""
LOG_DIR="${TMPDIR:-/tmp}/ois-e2e"
mkdir -p "$LOG_DIR"
PROBE_LOG="$LOG_DIR/probe-$(date +%H%M%S).log"

while [ $# -gt 0 ]; do
  case "$1" in
    --fail-input) FAIL_INPUT=1 ;;
    --keep-app) KEEP_APP=1 ;;
    --seconds) SECONDS_TO_RUN="$2"; shift ;;
    --fps) FPS="$2"; shift ;;
    --jpeg) JPEG="$2"; shift ;;
    *) echo "unknown argument: $1" >&2; exit 64 ;;
  esac
  shift
done

fail() { echo "E2E: FAIL — $*" >&2; exit 1; }

dump_ui() {
  # The dump file is removed first so a failed dump can never be mistaken for
  # a successful one (uiautomator gives up while the video is redrawing).
  adb shell rm -f /sdcard/ois-ui.xml >/dev/null 2>&1
  adb shell uiautomator dump /sdcard/ois-ui.xml >/dev/null 2>&1 || return 1
  adb shell cat /sdcard/ois-ui.xml > "$LOG_DIR/ui.xml" 2>/dev/null || return 1
  [ -s "$LOG_DIR/ui.xml" ]
}

# Prints "x y" for the centre of the node with the given resource-id or text.
ui_center() {
  local kind="$1" value="$2"
  python3 - "$LOG_DIR/ui.xml" "$kind" "$value" <<'PY'
import re, sys
xml, kind, value = sys.argv[1], sys.argv[2], sys.argv[3]
data = open(xml, encoding="utf-8", errors="replace").read()
attr = "resource-id" if kind == "id" else "text"
pattern = re.compile(r'<node[^>]*>')
for node in pattern.findall(data):
    m = re.search(r'%s="([^"]*)"' % attr, node)
    if not m or m.group(1) != value:
        continue
    b = re.search(r'bounds="\[(\d+),(\d+)\]\[(\d+),(\d+)\]"', node)
    if not b:
        continue
    x1, y1, x2, y2 = (int(v) for v in b.groups())
    print((x1 + x2) // 2, (y1 + y2) // 2)
    sys.exit(0)
sys.exit(1)
PY
}

wait_for_text() {
  local text="$1" timeout="${2:-60}" waited=0
  while [ "$waited" -lt "$timeout" ]; do
    if dump_ui && grep -q "$text" "$LOG_DIR/ui.xml"; then
      return 0
    fi
    sleep 1
    waited=$((waited + 1))
  done
  return 1
}

echo "E2E: checking emulator"
adb get-state >/dev/null 2>&1 || fail "no emulator/device attached"
adb shell pm list packages | grep -q "$PKG" || fail "$PKG is not installed"

echo "E2E: port forward 47821"
adb forward tcp:47821 tcp:47821 >/dev/null || fail "adb forward failed"

if [ "$KEEP_APP" -eq 0 ]; then
  echo "E2E: restarting monitor app"
  adb shell am force-stop "$PKG" >/dev/null 2>&1
  adb logcat -c >/dev/null 2>&1
  adb shell am start -n "$MAIN" >/dev/null 2>&1 || fail "could not start $MAIN"
  sleep 3
fi

dump_ui || fail "uiautomator dump failed"
CODE="$(python3 - "$LOG_DIR/ui.xml" <<'PY'
import re, sys
data = open(sys.argv[1], encoding="utf-8", errors="replace").read()
m = re.search(r'text="(\d{6})" resource-id="[^"]*pairingCode"', data)
print(m.group(1) if m else "")
PY
)"
[ -n "$CODE" ] || fail "pairing code not found on the monitor screen"
echo "E2E: pairing code $CODE"

PROBE_ARGS=(--code "$CODE" --seconds "$SECONDS_TO_RUN" --fps "$FPS")
if [ -n "$JPEG" ]; then
  PROBE_ARGS+=(--jpeg "$JPEG")
fi
if [ "$FAIL_INPUT" -eq 1 ]; then
  PROBE_ARGS+=(--fail-input)
  echo "E2E: input fault injection enabled"
fi

echo "E2E: starting probe (log: $PROBE_LOG)"
(cd "$ROOT" && dotnet run --project tests/integration/OpenInteractiveShare.EmulatorProbe/OpenInteractiveShare.EmulatorProbe.csproj \
  -c Release --no-build -- "${PROBE_ARGS[@]}" > "$PROBE_LOG" 2>&1) &
PROBE_PID=$!

if ! wait_for_text "Qabul qilish" 40; then
  kill "$PROBE_PID" 2>/dev/null
  tail -5 "$PROBE_LOG" >&2
  fail "approval prompt never appeared (is the code still valid?)"
fi

ACCEPT="$(ui_center text 'Qabul qilish')" || fail "accept button bounds not found"
read -r AX AY <<< "$ACCEPT"
echo "E2E: approving pairing at $AX,$AY"
adb shell input tap "$AX" "$AY" >/dev/null

if ! wait_for_text "Ekran uzatilmoqda" 20; then
  kill "$PROBE_PID" 2>/dev/null
  tail -5 "$PROBE_LOG" >&2
  fail "session did not start on the monitor"
fi
echo "E2E: session active on the monitor"
sleep 2

# The monitor switches to landscape while streaming, so the gesture coordinates
# are derived from the physical size plus the current rotation. A uiautomator
# dump is not used here: it regularly times out while the video surface is
# repainting at full rate.
# The logical size of the active display viewport already includes rotation
# (the monitor app forces landscape while streaming). `wm size` only reports the
# physical panel size, and DisplayDeviceInfo reports the panel rotation, so the
# DisplayViewport logical frame is the value that matches injected coordinates.
VIEWPORT="$(adb shell dumpsys display 2>/dev/null | tr -d '\r' \
  | grep -m1 -oE 'DisplayViewport\{[^}]*\}' | head -1)"
WIDTH="$(echo "$VIEWPORT" | sed -n 's/.*logicalFrame=Rect([0-9]*, [0-9]* - \([0-9]\+\), [0-9]\+).*/\1/p')"
HEIGHT="$(echo "$VIEWPORT" | sed -n 's/.*logicalFrame=Rect([0-9]*, [0-9]* - [0-9]\+, \([0-9]\+\)).*/\1/p')"
if [ -z "$WIDTH" ] || [ -z "$HEIGHT" ]; then
  SIZE_LINE="$(adb shell wm size | tr -d '\r')"
  WIDTH="$(echo "$SIZE_LINE" | sed -n 's/.*: \([0-9]\+\)x\([0-9]\+\).*/\1/p')"
  HEIGHT="$(echo "$SIZE_LINE" | sed -n 's/.*: \([0-9]\+\)x\([0-9]\+\).*/\2/p')"
fi
[ -n "$WIDTH" ] && [ -n "$HEIGHT" ] || fail "could not read the display size"
echo "E2E: display ${WIDTH}x${HEIGHT}"

CX=$((WIDTH / 2))
CY=$((HEIGHT / 2))
echo "E2E: injecting sensor actions (tap, drag, long press, tap)"
adb shell input tap "$CX" "$CY" >/dev/null
sleep 1
adb shell input swipe $((WIDTH / 4)) $((HEIGHT / 3)) $((WIDTH * 3 / 4)) $((HEIGHT * 2 / 3)) 400 >/dev/null
sleep 1
# Long press: a slow swipe that moves less than the touch slop, so the app stays
# in "pressed" state and its long-press timer fires. A swipe with identical start
# and end points is unreliable through `adb shell input` (it often injects
# nothing at all), and DOWN/UP across two separate `input` processes is rejected.
adb shell input swipe "$CX" "$CY" $((CX + 2)) "$CY" 900 >/dev/null
sleep 1
adb shell input tap $((WIDTH / 3)) $((HEIGHT / 3)) >/dev/null

# Read the monitor's own diagnostics while the session is still active: measured
# FPS, bitrate, frame age and drop counters as the device renders them. The app
# prints the same numbers once per second to logcat, which stays readable while
# the video surface is repainting (uiautomator dumps often time out there).
echo "E2E: monitor diagnostics during the session (logcat)"
adb logcat -d -s OIS-Stats:I 2>/dev/null | tail -8 | sed 's/^/   /'

wait "$PROBE_PID"
PROBE_EXIT=$?

echo "E2E: probe output"
grep -E 'PROBE|PAIR_RESULT|SESSION_STARTED|INPUT_APPLY_FAILED|INPUT_APPLY_REPORTED|GESTURES|SESSION_ENDED|PROBE_ERROR' "$PROBE_LOG" | tail -40

if adb logcat -d 2>/dev/null | grep -qE "FATAL EXCEPTION|ANR in $PKG"; then
  echo "E2E: monitor crash/ANR detected in logcat" >&2
  adb logcat -d 2>/dev/null | grep -A 15 -E "FATAL EXCEPTION|ANR in $PKG" | tail -30 >&2
  exit 3
fi

if [ "$PROBE_EXIT" -ne 0 ]; then
  echo "E2E: RESULT — probe exit $PROBE_EXIT" >&2
  exit "$PROBE_EXIT"
fi

if grep -qE 'SESSION_ENDED error=True' "$PROBE_LOG"; then
  echo "E2E: RESULT — session ended with an error during sensor actions"
  exit 2
fi

if ! grep -qE 'GESTURES .*click=True' "$PROBE_LOG"; then
  echo "E2E: RESULT — gestures were not delivered"
  exit 4
fi

echo "E2E: RESULT — sensor actions delivered and session stayed alive"
exit 0
