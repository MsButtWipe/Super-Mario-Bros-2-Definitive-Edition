#!/bin/bash
# sign_mac.sh APP : signs with Apple's tool, still without an Apple account.
# New versions of macOS refuse to start what Godot's own signer has signed.
set -e
cat > /tmp/game.entitlements <<'P'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>com.apple.security.cs.allow-jit</key><true/>
<key>com.apple.security.cs.allow-unsigned-executable-memory</key><true/>
<key>com.apple.security.cs.allow-dyld-environment-variables</key><true/>
<key>com.apple.security.cs.disable-library-validation</key><true/>
</dict></plist>
P
find "$1/Contents" -type f \( -name "*.dylib" -o -name createdump \) -print0 | xargs -0 codesign --force --sign - --timestamp=none 2> /dev/null
codesign --force --options runtime --entitlements /tmp/game.entitlements --sign - --timestamp=none "$1"
codesign --verify --deep --strict "$1"
