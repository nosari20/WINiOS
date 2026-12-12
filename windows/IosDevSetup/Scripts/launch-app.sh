#!/bin/bash
# Opens or closes an installed app on the device. Embedded in iOSDevSetup.exe, run as root.
#   launch-app.sh launch <bundle ID from xtool.yml> [--env KEY=value]... [arguments...]   open the app
#   launch-app.sh stop   <bundle ID from xtool.yml>   close it and its extensions, before reinstalling
#   launch-app.sh console <bundle ID> [--env KEY=value]... [arguments...]
#        open it the same way and print its stdout and stderr (print()): "@@pid N name" first, "@@exited N" when it ends
#
# Since iOS 17, starting an app from a computer needs a developer disk image that Apple signs for
# the device (mounted once per device restart) and a tunnel to the device's developer services.
# pymobiledevice3 does both, through the usbmux bridge: its userspace tunnel needs no root or TUN.
#
# Why "stop": iOS doesn't replace an app that was opened through the developer services, or whose
# broadcast extension is running; the install waits forever ("Installing 86%" / "0%"). Xcode
# closes the app before installing too.
set -o pipefail
export USBMUXD_SOCKET_ADDRESS=/var/run/usbmuxd   # the bridge; in WSL it would try Windows' port
export NO_COLOR=1 TERM=dumb COLUMNS=200
P=/opt/pymobiledevice3/bin/pymobiledevice3
err=$(mktemp)   # this run's own file: two runs at once (Run and the device panel) must not share one
trap 'rm -f "$err"' EXIT

# pymobiledevice3 log lines: drop the timestamp, host and logger name. Always succeeds, so a
# pipeline's status is the command's (grep -v fails when it prints nothing).
tidy() { sed -E 's/^[0-9-]+ [0-9:,]+ [^ ]+ [^ ]+\[[0-9]+\] (INFO|WARNING|ERROR) //' | grep -vE '^\s*$|Trying again over'; true; }

mounted() { timeout 30 "$P" mounter list 2>/dev/null | grep -q '"PersonalizedImageType": "DeveloperDiskImage"'; }

mount_image() {
  mounted && return 0
  echo "Mounting the developer disk image (once per device restart)..."
  timeout 300 "$P" mounter auto-mount --userspace 2>&1 | tidy
  return "${PIPESTATUS[0]}"
}

mode="$1"
want="$2"
case "$mode" in launch|stop|console) ;; *) echo "usage: $0 launch|stop|console <bundle ID>" >&2; exit 2 ;; esac
[ -n "$want" ] || { echo "usage: $0 launch|stop <bundle ID>" >&2; exit 2; }
[ -x "$P" ] || { echo "pymobiledevice3 isn't installed: update the build tools in Setup."; exit 3; }

# xtool signs with a free Apple ID as "XTL-<id>.<bundle ID>": match the exact ID or that suffix.
apps=$(timeout 60 "$P" apps list 2>"$err") || { tidy <"$err" | tail -3; exit 1; }
found=$(printf '%s' "$apps" | python3 -c '
import json, sys
want = sys.argv[1]
apps = json.load(sys.stdin)
ids = [k for k in apps if k == want or k.endswith("." + want)]
if ids: print(ids[0]); print(apps[ids[0]].get("Path", ""))' "$want")
{ read -r bundle; read -r app_path; } <<<"$found"

if [ "$mode" = stop ]; then
  [ -n "$bundle" ] && [ -n "$app_path" ] || exit 0   # not installed yet: nothing to close
  mount_image || exit 1
  # The app and its extensions: every process whose executable is inside the .app folder.
  # (Extensions have no bundle ID in the process list, so matching by bundle ID misses them.)
  procs=$(timeout 60 "$P" developer dvt proclist --userspace 2>"$err") || { tidy <"$err" | tail -3; exit 1; }
  pids=$(printf '%s' "$procs" | python3 -c '
import json, sys
strip = lambda p: p[len("/private"):] if p.startswith("/private/") else p
app = strip(sys.argv[1]).rstrip("/") + "/"
for p in json.load(sys.stdin):
    if strip(p.get("realAppName") or "").startswith(app):
        print(p["pid"], p.get("name", ""))' "$app_path")
  [ -n "$pids" ] || exit 0
  status=0
  while read -r pid name; do
    echo "Closing $name ($pid)"
    timeout 60 "$P" developer dvt kill --userspace "$pid" 2>&1 | tidy || status=1
  done <<<"$pids"
  exit $status
fi

[ -n "$bundle" ] || { echo "$want isn't installed on the device."; exit 1; }
mount_image || exit 1

# Environment variables (--env KEY=value) and launch arguments after the bundle ID.
shift 2
envs=()
while [ "$1" = --env ] && [ -n "$2" ]; do envs+=(--env "$2"); shift 2; done
# dvt launch takes "bundle arg..." as one string and splits it with Python's shlex.split: quote for that
# (bash's printf %q writes a line break or a tab as $'\n', which shlex doesn't read).
launch=$(python3 -c 'import shlex, sys; print(" ".join(shlex.quote(a) for a in sys.argv[1:]))' "$bundle" "$@")

if [ "$mode" = console ]; then
  exe=$(basename "$app_path" .app)
  export PYTHONUNBUFFERED=1   # "Process launched with pid N" must come out at once
  # The stream prints "Process launched with pid N", then one log line per output line of the app.
  # exec: STREAM_PID is then pymobiledevice3 itself, so killing it ends the stream (and this loop).
  # NSUnbufferedIO: the app's stdout is a pipe here, so print() would come out only every 4 KB.
  coproc STREAM { exec "$P" developer dvt launch --userspace --kill-existing --stream --env NSUnbufferedIO=YES "${envs[@]}" "$launch" 2>&1; }
  stream_pid=$STREAM_PID
  watcher=""
  trap 'kill $stream_pid $watcher 2>/dev/null; rm -f "$err"' EXIT
  pid=""
  watch_exit() {
    # No exit event comes from the stream: look for the process every 3 s (lockdown, no tunnel needed).
    while sleep 3; do
      alive=$(timeout 20 "$P" processes ps 2>/dev/null | python3 -c 'import json,sys
try: print("yes" if sys.argv[1] in json.load(sys.stdin) else "no")
except Exception: print("?")' "$pid")
      # Gone: give the stream 2 s to print what the app wrote last (one that dies in init is gone before
      # its output arrives), so @@exited comes after the app's lines; then end the stream.
      [ "$alive" = no ] && { sleep 2; echo "@@exited $pid"; kill "$stream_pid" 2>/dev/null; return; }
    done
  }
  # Log lines: "2026-12-10 09:38:14,123 host PID:123[456] INFO message": keep the message.
  re_log='^[0-9-]+ [0-9:,]+ [^ ]+ [^ ]+\[[0-9]+\] (INFO|WARNING|ERROR) (.*)$'
  re_pid='Process launched with pid ([0-9]+)'
  while IFS= read -r line <&"${STREAM[0]}"; do
    if [[ -z "$pid" && "$line" =~ $re_pid ]]; then
      pid="${BASH_REMATCH[1]}"
      echo "@@pid $pid $exe"
      watch_exit &
      watcher=$!
      continue
    fi
    [[ "$line" =~ $re_log ]] && line="${BASH_REMATCH[2]}"
    [[ "$line" == *"Trying again over"* ]] && continue
    printf '%s\n' "$line"
  done
  [ -n "$pid" ] || exit 1
  exit 0
fi

timeout 60 "$P" developer dvt launch --userspace --kill-existing "${envs[@]}" "$launch" 2>&1 | tidy
exit "${PIPESTATUS[0]}"
