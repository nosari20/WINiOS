#!/bin/bash
# Prints key=value lines describing the WSL side of the iOS toolchain.
# Embedded in iOSDevSetup.exe; safe to run by hand.

[ -f "$HOME/.local/share/swiftly/env.sh" ] && . "$HOME/.local/share/swiftly/env.sh"

echo "user=$(id -un)"
echo "swift=$(swift --version 2>/dev/null | grep -o 'Swift version [0-9.]*' | head -1)"

if command -v xtool >/dev/null 2>&1; then
  echo "xtool=$(xtool --version 2>/dev/null | head -1)"
  echo "sdk=$(timeout 20 xtool sdk status 2>&1 | head -1)"
  a=$(timeout 20 xtool auth status 2>&1)
  echo "auth=$(printf '%s\n' "$a" | head -1)"
  echo "auth_detail=$(printf '%s\n' "$a" | sed -n 's/^- //p' | paste -sd ';' -)"
else
  echo "xtool="
fi

if command -v ideviceinfo >/dev/null 2>&1; then echo "idevice_tools=yes"; else echo "idevice_tools=no"; fi
if command -v python3 >/dev/null 2>&1; then echo "python3=yes"; else echo "python3=no"; fi
if [ -x /opt/pymobiledevice3/bin/pymobiledevice3 ]; then echo "launcher=yes"; else echo "launcher=no"; fi

# The device is reached through /var/run/usbmuxd, served by the app's bridge to
# Apple Mobile Device Service on Windows (or by a local usbmuxd on the old usbipd route).
if [ -S /var/run/usbmuxd ]; then
  echo "mux=yes"
  udid=$(timeout 15 idevice_id -l 2>/dev/null | head -1)
  echo "dev_udid=$udid"
  if [ -n "$udid" ]; then
    if info=$(timeout 20 ideviceinfo -u "$udid" 2>&1); then
      echo "dev_name=$(printf '%s\n' "$info" | sed -n 's/^DeviceName: //p' | head -1)"
      echo "dev_model=$(printf '%s\n' "$info" | sed -n 's/^ProductType: //p' | head -1)"
      echo "dev_os=$(printf '%s\n' "$info" | sed -n 's/^ProductVersion: //p' | head -1)"
      echo "dev_devmode=$(timeout 20 ideviceinfo -u "$udid" -q com.apple.security.mac.amfi -k DeveloperModeStatus 2>/dev/null)"
    else
      echo "dev_error=$(printf '%s\n' "$info" | grep -v '^WARNING' | head -1)"
    fi
  fi
else
  echo "mux=no"
fi
