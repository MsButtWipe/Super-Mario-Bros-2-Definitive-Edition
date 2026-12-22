#!/bin/bash
# An app without a signature. The player's own Apple ID signs it when it is installed.
cd godot/build/ios; ls; P=$(ls -d ./*.xcodeproj); N=$(basename "$P" .xcodeproj)
xcodebuild -project "$P" -scheme "$N" -configuration Release -sdk iphoneos -destination generic/platform=iOS -derivedDataPath out CODE_SIGNING_ALLOWED=NO CODE_SIGNING_REQUIRED=NO CODE_SIGN_IDENTITY="" DEVELOPMENT_TEAM="" > ../../../results/xcode.log 2>&1; echo "xcodebuild exit $?"; grep -E "error:|BUILD" ../../../results/xcode.log | head
mkdir -p Payload; cp -R out/Build/Products/Release-iphoneos/*.app Payload/ && zip -qry ../../../results/SMB2-iOS.ipa Payload && ls -la ../../../results Payload/*.app
