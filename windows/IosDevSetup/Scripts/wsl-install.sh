#!/bin/bash
# Installs the WSL side of the iOS toolchain. Embedded in iOSDevSetup.exe.
#   wsl-install.sh root  -> system packages and xtool (run as root)
#   wsl-install.sh user  -> Swift 6.4 via swiftly (run as the default user)
# Safe to run again: finished steps are skipped or refreshed.
set -e
export DEBIAN_FRONTEND=noninteractive

case "$1" in
  root)
    echo "== System packages (libimobiledevice, python3, Swift dependencies)"
    apt-get update
    apt-get install -y \
      libimobiledevice-utils python3 python3-venv curl ca-certificates gnupg2 libfuse2t64 binutils git unzip \
      libcurl4-openssl-dev libxml2-dev libncurses-dev libz3-dev pkg-config
    echo "== xtool (latest release)"
    appimage=$(mktemp)
    curl -fL --progress-bar "https://github.com/xtool-org/xtool/releases/latest/download/xtool-$(uname -m).AppImage" -o "$appimage"
    install -m 755 "$appimage" /usr/local/bin/xtool
    rm -f "$appimage"
    xtool --version
    echo "== pymobiledevice3 (opens apps on the device after install)"
    [ -x /opt/pymobiledevice3/bin/python ] || python3 -m venv /opt/pymobiledevice3
    /opt/pymobiledevice3/bin/pip install --quiet --upgrade pip pymobiledevice3
    echo "pymobiledevice3 $(/opt/pymobiledevice3/bin/pip show pymobiledevice3 | sed -n 's/^Version: //p')"
    ;;
  user)
    echo "== Swift 6.4 (swiftly)"
    if [ -f "$HOME/.local/share/swiftly/env.sh" ]; then . "$HOME/.local/share/swiftly/env.sh"; fi
    if ! command -v swiftly >/dev/null 2>&1; then
      cd /tmp
      curl -fsSLO "https://download.swift.org/swiftly/linux/swiftly-$(uname -m).tar.gz"
      tar zxf "swiftly-$(uname -m).tar.gz"
      ./swiftly init --quiet-shell-followup --assume-yes --skip-install
      . "$HOME/.local/share/swiftly/env.sh"
    fi
    if ! swift --version 2>/dev/null | grep -q 'Swift version 6\.4'; then
      swiftly install 6.4 --use --assume-yes
    fi
    swift --version | head -1
    ;;
  *)
    echo "usage: $0 root|user" >&2
    exit 2
    ;;
esac
echo "== Done"
