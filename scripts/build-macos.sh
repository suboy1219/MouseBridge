#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"

if ! command -v dotnet >/dev/null 2>&1; then
    echo "缺少 dotnet。请先安装 .NET 10 SDK。" >&2
    exit 1
fi

if ! command -v swiftc >/dev/null 2>&1; then
    echo "缺少 swiftc。请先安装 Xcode Command Line Tools：" >&2
    echo "  xcode-select --install" >&2
    exit 1
fi

SDK="$(xcrun --sdk macosx --show-sdk-path)"
LSREGISTER="/System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister"

for rid in osx-arm64 osx-x64; do
    out="dist/$rid"
    app="dist/MouseBridge-$rid.app"
    if [ "$rid" = "osx-arm64" ]; then
        target="arm64-apple-macos13.0"
    else
        target="x86_64-apple-macos13.0"
    fi

    dotnet publish MouseBridge.csproj \
        -c Release \
        -r "$rid" \
        --self-contained true \
        -p:PublishSingleFile=true \
        -p:DebugType=None \
        -p:DebugSymbols=false \
        -o "$out"

    mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
    cp "$out/MouseBridge" "$app/Contents/MacOS/MouseBridge"
    swiftc -O \
        -sdk "$SDK" \
        -target "$target" \
        packaging/MouseBridgeMenu.swift \
        -o "$app/Contents/MacOS/MouseBridgeMenu" \
        -framework Cocoa
    cp packaging/Info.plist "$app/Contents/Info.plist"
    cp packaging/MouseBridge.icns "$app/Contents/Resources/MouseBridge.icns"
    cp packaging/MenuBarIcon.png "$app/Contents/Resources/MenuBarIcon.png"
    cp packaging/MenuBarIcon@2x.png "$app/Contents/Resources/MenuBarIcon@2x.png"
    chmod +x "$app/Contents/MacOS/MouseBridge" "$app/Contents/MacOS/MouseBridgeMenu"

    if command -v codesign >/dev/null 2>&1; then
        codesign --force --deep --sign - \
            --identifier com.mousebridge.menubar \
            --requirements '=designated => identifier "com.mousebridge.menubar"' \
            "$app" >/dev/null 2>&1 || \
            echo "警告: ad-hoc 签名失败，App 仍可本机运行，但首次启动可能被 Gatekeeper 拦截。" >&2
    fi

    if [ -x "$LSREGISTER" ]; then
        "$LSREGISTER" -f "$app" >/dev/null 2>&1 || true
    fi
    touch "$app"

    echo "Built $app"
done

echo ""
echo "未签名版本只能在本机测试；对外分发前需要 Developer ID 签名和公证。"
