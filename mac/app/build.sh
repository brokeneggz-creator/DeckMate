#!/bin/bash
# Builds "DeckMate Mini.app" (Apple silicon + Intel) into mac/app/build/.
# Needs a Mac with Xcode or the Command Line Tools (xcode-select --install).
set -euo pipefail
cd "$(dirname "$0")"

APP="build/DeckMate Mini.app"
rm -rf build
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"

for arch in arm64 x86_64; do
  xcrun swiftc -O -target "$arch-apple-macos13.0" -o "build/DeckMateMini-$arch" main.swift
done
lipo -create -output "$APP/Contents/MacOS/DeckMateMini" build/DeckMateMini-arm64 build/DeckMateMini-x86_64
rm build/DeckMateMini-arm64 build/DeckMateMini-x86_64

cp Info.plist "$APP/Contents/Info.plist"
cp ../DeckMate-Mini.html "$APP/Contents/Resources/"

# Ad-hoc signature (no Apple Developer account needed; required to run on Apple silicon).
codesign --force --sign - "$APP"

(cd build && ditto -c -k --keepParent "DeckMate Mini.app" "DeckMate-Mini.zip")
echo "Built $(pwd)/$APP"
