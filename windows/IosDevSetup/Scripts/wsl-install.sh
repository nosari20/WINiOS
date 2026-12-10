#!/bin/bash
# Installs the WSL side of the iOS toolchain. Embedded in iOSDevSetup.exe.
#   wsl-install.sh root  -> system packages, xtool and pymobiledevice3 (run as root)
#   wsl-install.sh user  -> Swift via swiftly (run as the default user)
# Safe to run again: finished steps are skipped or refreshed.
#
# The versions are the ones this app was tested with: sign-in, Run, the device panel and crash reports
# read these tools' output, so a new release could break them. Update in the app installs this set;
# a new version of the app moves it on. Downloads are checked against their SHA-256.
set -e
export DEBIAN_FRONTEND=noninteractive

XTOOL_VERSION=1.24.0
PYMOBILEDEVICE3_VERSION=11.74.0
SWIFTLY_VERSION=1.2.0
SWIFT_VERSION=6.4.3

sha256_of() {
  case "$1" in
    xtool-x86_64) echo dbfd9d7216f077c84c171b688c4173c37c23ca76bf7fd185d1a9ae8a53dab59f;;
    xtool-aarch64) echo 4bc0515fed71efb86e82564f358efa0c4c6d76bf1bcfd4c5f256727b53ec59c8;;
    swiftly-x86_64) echo 0b26b568811404374c7d7f07276b6aad4145db5d1893a45f307de6a94ca8d9c3;;
    swiftly-aarch64) echo 590d855e03807791f1b84aab77471bf7e31f9e3b22151972526077da296ecf96;;
  esac
}

# download <url> <file> <expected sha256>: the file is kept only if it matches.
download() {
  if [ -z "$3" ]; then
    rm -f "$2"
    echo "This app has no tested download for this PC's processor ($(uname -m)): nothing was installed."
    exit 1
  fi
  if ! curl -fL --progress-bar "$1" -o "$2"; then
    rm -f "$2"
    echo "Couldn't download $1: nothing was installed. Check the connection and try again."
    exit 1
  fi
  if ! echo "$3  $2" | sha256sum -c --quiet - >/dev/null 2>&1; then
    rm -f "$2"
    echo "The download from $1 doesn't match the file this app was tested with (SHA-256): nothing was installed."
    exit 1
  fi
}

case "$1" in
  root)
    echo "== System packages (libimobiledevice, python3, Swift dependencies)"
    apt-get update
    apt-get install -y \
      libimobiledevice-utils python3 python3-venv curl ca-certificates gnupg2 libfuse2t64 binutils git unzip \
      libcurl4-openssl-dev libxml2-dev libncurses-dev libz3-dev pkg-config
    echo "== xtool $XTOOL_VERSION"
    if [ "$(xtool --version 2>/dev/null)" != "xtool $XTOOL_VERSION" ]; then
      appimage=$(mktemp)
      download "https://github.com/xtool-org/xtool/releases/download/$XTOOL_VERSION/xtool-$(uname -m).AppImage" \
        "$appimage" "$(sha256_of "xtool-$(uname -m)")"
      install -m 755 "$appimage" /usr/local/bin/xtool
      rm -f "$appimage"
    fi
    xtool --version
    echo "== pymobiledevice3 $PYMOBILEDEVICE3_VERSION (opens apps on the device after install)"
    [ -x /opt/pymobiledevice3/bin/python ] || python3 -m venv /opt/pymobiledevice3
    /opt/pymobiledevice3/bin/pip install --quiet --upgrade pip "pymobiledevice3==$PYMOBILEDEVICE3_VERSION"
    echo "pymobiledevice3 $(/opt/pymobiledevice3/bin/pip show pymobiledevice3 | sed -n 's/^Version: //p')"
    ;;
  user)
    echo "== Swift $SWIFT_VERSION (swiftly)"
    if [ -f "$HOME/.local/share/swiftly/env.sh" ]; then . "$HOME/.local/share/swiftly/env.sh"; fi
    if ! command -v swiftly >/dev/null 2>&1; then
      work=$(mktemp -d)
      cd "$work"
      download "https://download.swift.org/swiftly/linux/swiftly-$SWIFTLY_VERSION-$(uname -m).tar.gz" \
        swiftly.tar.gz "$(sha256_of "swiftly-$(uname -m)")"
      tar zxf swiftly.tar.gz
      ./swiftly init --quiet-shell-followup --assume-yes --skip-install
      . "$HOME/.local/share/swiftly/env.sh"
      cd /
      rm -rf "$work"
    fi
    # swiftly checks the toolchain's signature itself.
    if ! swift --version 2>/dev/null | grep -q "Swift version $SWIFT_VERSION "; then
      swiftly install "$SWIFT_VERSION" --use --assume-yes
    fi
    swift --version | head -1
    ;;
  *)
    echo "usage: $0 root|user" >&2
    exit 2
    ;;
esac
echo "== Done"
