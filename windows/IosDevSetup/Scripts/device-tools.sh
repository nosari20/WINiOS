#!/bin/bash
# Device tools behind the Device page. Embedded in iOSDevSetup.exe, run as root.
#   device-tools.sh apps                      apps you installed: "bundle ID<TAB>name<TAB>version" lines
#   device-tools.sh uninstall <bundle ID>     remove an app and its data
#   device-tools.sh crashes <folder> [regex]  copy crash reports from the device into a folder
#   device-tools.sh screenshot <file.png>     take a screenshot (needs the developer disk image)
#   device-tools.sh profiles                  installed provisioning profiles: "app ID<TAB>expiry (UTC)" lines
#   device-tools.sh screen <port> <password> [udid]   serve the device screen on 127.0.0.1 (iOS 27+; needs the developer disk image)
#
# pymobiledevice3 reaches the device through the app's usbmux bridge, like launch-app.sh.
set -o pipefail
export USBMUXD_SOCKET_ADDRESS=/var/run/usbmuxd   # the bridge; in WSL it would try Windows' port
export NO_COLOR=1 TERM=dumb COLUMNS=200
P=/opt/pymobiledevice3/bin/pymobiledevice3
err=$(mktemp)
trap 'rm -f "$err"' EXIT

# pymobiledevice3 log lines: drop the timestamp, host and logger name. Always succeeds.
tidy() { sed -E 's/^[0-9-]+ [0-9:,]+ [^ ]+ [^ ]+\[[0-9]+\] (INFO|WARNING|ERROR) //' | grep -vE '^\s*$|Trying again over'; true; }
fail() { tidy <"$err" | tail -3; exit 1; }

mounted() { timeout 30 "$P" mounter list 2>/dev/null | grep -q '"PersonalizedImageType": "DeveloperDiskImage"'; }
mount_image() {
  mounted && return 0
  echo "Mounting the developer disk image (once per device restart)..."
  timeout 300 "$P" mounter auto-mount --userspace 2>&1 | tidy
  return "${PIPESTATUS[0]}"
}

usage() { echo "usage: $0 apps | profiles | uninstall <bundle ID> | crashes <folder> [regex] | screenshot <file.png> | screen <port> <password> [udid]" >&2; exit 2; }
[ -x "$P" ] || { echo "pymobiledevice3 isn't installed: update the build tools in Setup."; exit 3; }

case "$1" in
  apps)
    json=$(timeout 60 "$P" apps list --type User 2>"$err") || fail
    printf '%s' "$json" | python3 -c '
import json, sys
apps = json.load(sys.stdin)
def name(item):
    bid, a = item
    return a.get("CFBundleDisplayName") or a.get("CFBundleName") or bid
for bid, a in sorted(apps.items(), key=lambda kv: name(kv).lower()):
    fields = (bid, name((bid, a)), a.get("CFBundleShortVersionString") or "")
    print("\t".join(str(f).replace("\t", " ").replace("\n", " ") for f in fields))'
    ;;
  profiles)
    json=$(timeout 60 "$P" provision list 2>"$err") || fail
    printf '%s' "$json" | python3 -c '
import json, sys
for p in json.load(sys.stdin):
    app = (p.get("Entitlements") or {}).get("application-identifier", "")
    print(app, p.get("ExpirationDate", ""), p.get("TimeToLive", ""), sep="\t")'
    ;;
  uninstall)
    [ -n "$2" ] || usage
    echo "Uninstalling $2..."
    timeout 120 "$P" apps uninstall "$2" 2>&1 | tidy
    exit "${PIPESTATUS[0]}"
    ;;
  crashes)
    [ -n "$2" ] || usage
    mkdir -p "$2" || exit 1
    if [ -n "$3" ]; then
      timeout 300 "$P" crash pull --match "$3" "$2" 2>&1 | tidy
    else
      timeout 300 "$P" crash pull "$2" 2>&1 | tidy
    fi
    exit "${PIPESTATUS[0]}"
    ;;
  screenshot)
    [ -n "$2" ] || usage
    mount_image || exit 1
    timeout 60 "$P" developer dvt screenshot --userspace "$2" 2>&1 | tidy
    exit "${PIPESTATUS[0]}"
    ;;
  screen)
    [ -n "$2" ] && [ -n "$3" ] || usage
    mount_image || exit 1
    rm -f "$err"   # exec drops the EXIT trap
    exec "$P" developer core-device display serve-web --bind 127.0.0.1 --http-port "$2" --password "$3" --no-audio --userspace ${4:+--udid "$4"}
    ;;
  *) usage ;;
esac
