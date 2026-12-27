#!/bin/sh
# Builds Shellhouse's screen helper for a Mac. Run it on a Mac:
#
#   sh build/macos-desktop-host.sh <out-dir>
#
# With MACOS_SIGN_IDENTITY set it is signed with that certificate, and what the user allows it stays allowed
# from one build to the next. Without it the signature is ad-hoc, and macOS asks again after every change.
set -eu

OUT=$1
ROOT=$(cd "$(dirname "$0")/.." && pwd)
APP="$OUT/Shellhouse Desktop Host.app"

rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"

# Shellhouse's own icon, so that the helper is known for what it is in System Settings. No larger than is shown there.
ICONSET=$(mktemp -d)/Shellhouse.iconset
mkdir "$ICONSET"
for size in 16 32 128 256; do
    double=$((size * 2))
    sips -z $size $size "$ROOT/build/icon-512.png" --out "$ICONSET/icon_${size}x${size}.png" > /dev/null
    sips -z $double $double "$ROOT/build/icon-512.png" --out "$ICONSET/icon_${size}x${size}@2x.png" > /dev/null
done
iconutil -c icns "$ICONSET" -o "$APP/Contents/Resources/Shellhouse.icns"
rm -rf "$(dirname "$ICONSET")"
# One program for both kinds of Mac: the helper is sent to whichever the server turns out to be.
SLICES=$(mktemp -d)
for arch in arm64 x86_64; do
    swiftc -O -swift-version 5 -target "$arch-apple-macos13.0" "$ROOT/src/Elio.MacHost/main.swift" -o "$SLICES/$arch"
done
lipo -create "$SLICES/arm64" "$SLICES/x86_64" -output "$APP/Contents/MacOS/shellhouse-desktop-host"
rm -rf "$SLICES"

cat > "$APP/Contents/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key>
  <string>Shellhouse Desktop Host</string>
  <key>CFBundleDisplayName</key>
  <string>Shellhouse Desktop Host</string>
  <key>CFBundleIdentifier</key>
  <string>io.github.leanfoundry.shellhouse.desktop-host</string>
  <key>CFBundleExecutable</key>
  <string>shellhouse-desktop-host</string>
  <key>CFBundleIconFile</key>
  <string>Shellhouse</string>
  <key>CFBundlePackageType</key>
  <string>APPL</string>
  <key>CFBundleShortVersionString</key>
  <string>0.1</string>
  <key>LSMinimumSystemVersion</key>
  <string>13.0</string>
  <key>LSUIElement</key>
  <true/>
</dict>
</plist>
EOF

codesign --force --sign "${MACOS_SIGN_IDENTITY:--}" "$APP"

# The form Shellhouse carries it in: put it in build/mac-host/ before building Shellhouse for Windows or Android.
ditto -c -k --keepParent "$APP" "$OUT/shellhouse-desktop-host.zip"
echo "$APP"
echo "$OUT/shellhouse-desktop-host.zip"
