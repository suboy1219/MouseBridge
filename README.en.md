# MouseBridge

**Project website:** [English](https://suboy1219.github.io/suboy/en/tools/mouse-bridge/) · [简体中文](https://suboy1219.github.io/suboy/tools/mouse-bridge/)

[中文](README.md) | **English**

A software KVM prototype for Windows and macOS: use one keyboard and mouse across two computers on a local network. Move the pointer to a screen edge to switch control.

The current build is the **v0.4.0 text-clipboard and device-picker preview**, not a production release. The Windows host → Windows/macOS client path is usable today; macOS hosting is not implemented.

Repository: https://github.com/suboy1219/MouseBridge
Download: https://github.com/suboy1219/MouseBridge/releases/latest

<p align="center">
  <img src="docs/assets/hero.png" alt="MouseBridge concept image: one keyboard connected to Windows and macOS" width="100%">
</p>

<p align="center"><sub>Concept UI only. No real desktop, account, IP address, or file data.</sub></p>

> **Preview notice:** Windows can be the host; Windows and macOS can be clients. macOS hosting, a signed installer, device-revocation UI, and a project license are not available. Use MouseBridge only on a trusted local network.

## At a glance

- **One keyboard and mouse for two computers.** Cross a screen edge to switch; slide back to return.
- **File clipboard.** Copy files or folders on one computer, then paste them on the other. Transfers use the existing TLS connection with chunked progress.
- **Text clipboard.** Copy plain text on one computer and paste it on the other, including Chinese, emoji, and platform-specific line endings.
- **Local-network pairing.** Pair once with a one-time code; later connections verify mutual TLS certificates and pinned fingerprints.
- **Windows system-tray host UI.** Status, exit edge, launch at login, help/update checks, and quit.
- **Windows device picker.** Double-click `MouseBridge.exe` to choose a saved Mac, enter a new address, or start first-time pairing without typing CLI arguments.
- **Not included yet:** macOS host, installer, auto-update, multi-client scheduling, device-revocation UI, or image/rich-text clipboard sync.

Contents: [Demo video](#demo-video) · [Security model](#security-model) · [Build](#build) · [First pairing](#first-pairing) · [Known limits](#known-limitations-and-risks)

## Status

| Role | Windows | macOS |
|---|---|---|
| Host (captures input) | Implemented, with tray UI | Not implemented |
| Client (injects input) | Implemented | Implemented |
| File clipboard (copy/paste) | Implemented; device validation pending | Implemented; device validation pending |
| Text clipboard (plain text) | Implemented; device validation pending | Implemented; device validation pending |
| Device picker | Double-click launch; saved Macs | — |
| Exit edge | Left/right/top/bottom; saved from the tray | — |
| Edge wake (display asleep) | — | Implemented; device validation pending |
| Help / GitHub | Tray menu | Menu-bar “Help” |
| Update check | Tray menu + `check-update` | Menu-bar “Help” + `check-update` |
| Launch at login | Tray toggle (current-user Run key) | Menu-bar toggle (LaunchAgent) |

What has been exercised:

- Windows builds and `selftest` pass on the development machine.
- `selftest` covers protocol round trips, coordinate mapping, the macOS key map, Win32 structure layout, persistent identity certificates, peer storage, pairing proofs, mutual TLS, first pairing, and pinned reconnects.
- Windows host ↔ Windows client loopback has been exercised: first TLS pairing succeeds, and a restart reconnects using the pinned certificate.
- `selftest` covers bidirectional file-clipboard transfer: recursive directories, empty directories, Chinese filenames, 6 MB chunks, receive-window flow control, duplicate-name handling, and writes on both ends. Native Windows/macOS clipboard behavior still needs real-device regression testing.
- `selftest` covers bidirectional text-clipboard sync: Chinese, emoji, multiple lines, large text, line-ending normalization, and loop suppression. Native Windows/macOS clipboard behavior still needs real-device regression testing.
- v0.3.1 fixed macOS Caps Lock injection (`AlphaShift`) and the `\t` character for Tab; Shift modifier state is also covered.
- v0.3.2 added macOS display wake on edge entry. The client keeps the system awake but lets the display sleep, then uses `caffeinate` when the pointer enters. This needs a real Mac to verify.
- v0.3.3 added four-way edge selection, tray settings, and `settings.json` persistence.
- v0.3.4 added Help/GitHub/usage/update/about menus and `check-update`. Update checks use the GitHub Releases API with a 10-second timeout.
- v0.3.4 observed a GitHub 403 rate-limit response. After the v0.4.0 release, v0.4.0 reports “up to date” and v0.3.5 reports “update available” for v0.4.0.
- v0.3.5 added launch-at-login switches in the Windows tray and macOS menu bar. Windows uses the current-user `Run` key; macOS writes a LaunchAgent. Startup is off by default. Actual login-time startup still needs testing in real sessions.
- v0.4.0 added bidirectional Windows ↔ macOS plain-text clipboard sync over the existing TLS connection, with echo suppression and platform-specific line-ending normalization. Text is capped at 2 MiB per clipboard change; larger content is skipped and logged.
- v0.4.0 bumps the protocol to **v6**; v0.3.3–v0.3.5 use v5 and cannot interoperate with this build, so upgrade both ends together.
- v0.4.0 added a Windows device picker on double-click: it lists Macs saved in `devices.json`, accepts a typed address, starts first-time pairing, and removes stale shortcuts. Successful connections update the device name and last-used time. Window layout and interaction still need manual confirmation on an interactive desktop.
- Fixed macOS remote double-click injection: mouse down/up events now carry a click count (500 ms and 4 pt window by default), and the second click sets `kCGMouseEventClickState=2` instead of appearing as two independent single clicks.
- Fixed a macOS client `SIGSEGV` when writing received files to the system clipboard: `NSURL fileURLWithPath:` now receives an `NSString` instead of a UTF-8 C string, so the menu app no longer restarts the client after every transfer.
- Verified Windows → macOS single-file transfer on an Intel Mac running macOS 15.7.9; the client stays alive after writing the file clipboard.
- The tray icon is created successfully in the Windows 10 message loop; menu interactions need manual testing on an interactive desktop.
- The macOS `.app` contains a menu-bar host and `.icns` icon; display and click behavior still need a real Mac.
- macOS runtime input injection has not been validated on real hardware. The code builds, but real-device regression testing is required.

## Demo video

<a href="video/en/mousebridge-en-1080x1920.mp4">
  <img src="video/en/mousebridge-en-cover-3x4.png" alt="MouseBridge English demo video cover" width="320">
</a>

[Watch the English demo](video/en/mousebridge-en-1080x1920.mp4) · [中文版](video/zh/mousebridge-zh-1080x1920.mp4)

Both videos are 1080 × 1920 vertical renders. The English version runs about 40.6 seconds; the Chinese version about 48.6 seconds. The visuals are concept UI, the narration is AI-generated, and no real accounts, device names, IP addresses, or files appear. Platform copy is in [`video/en/mousebridge-en.md`](video/en/mousebridge-en.md) and [`video/zh/mousebridge-zh.md`](video/zh/mousebridge-zh.md).

## Security model

![MouseBridge secure pairing concept](docs/assets/secure-pairing.png)

Each device creates a long-lived identity on first launch:

- An ECDSA P-256 self-signed certificate valid for 10 years.
- Windows stores it under `%LOCALAPPDATA%\MouseBridge\`; macOS under `~/Library/Application Support/MouseBridge/`.
- Paired devices are recorded in `peers.json` as the peer’s SHA-256 certificate fingerprint.

First pairing:

1. Start the client with `--pair`. It shows a one-time 8-character code (Crockford Base32, valid for 10 minutes).
2. Start the host with `--pair` and enter that code. Host pairing mode also expires after 10 minutes.
3. Both sides establish a TLS 1.2/1.3 connection with mutual certificates, then prove the code with HMAC.
4. The proof covers both certificate fingerprints, both nonces, and both device names. On success, each side pins the other’s certificate.

Later connections:

- TLS accepts only certificate fingerprints pinned in `peers.json`; a mismatch is rejected.
- Pairing codes are single-use. After either side completes pairing, the client code and host pairing mode stop being valid.

Security boundaries and trade-offs:

- This is not PAKE. The pairing code resists passive observers and ordinary MITM attempts, but an active MITM can still attempt the 8-character code offline. Forty bits of entropy plus PBKDF2-HMAC-SHA256 with 210,000 iterations is expensive to brute-force, but it is not a PAKE security proof.
- Private keys are not protected by Windows DPAPI or the macOS Keychain. They rely on the permissions of the user data directory (`0600` on Unix). A production build should use the OS keystore.
- There is no revocation or device-management UI. Delete `peers.json` to remove trust; delete `identity.pfx` to reset the local identity, then pair again.
- Do not forward port 24800 to the public internet. Use MouseBridge only on a trusted LAN.

## Features

![MouseBridge four-way edge routing concept](docs/assets/edge-routing.png)

- Mouse movement, left/right/middle buttons, X1/X2, and vertical/horizontal scrolling.
- Keyboard routing follows the mouse: when the pointer is on Windows, the keyboard controls Windows; when it enters the Mac, the keyboard follows. Held keys are released during a switch to avoid stuck modifiers.
- Common keys and modifiers. By default, Windows `Ctrl` maps to macOS `Command` and Windows `Win` maps to `Control`.
- Four-way edge switching. The host exits from the configured edge; the client returns by sliding outward from the adjacent edge. Change the edge from the Windows tray, and the choice persists. `Ctrl + Alt + Space` remains a forced return.
- Drag, multi-monitor virtual desktops, high-DPI awareness, and reconnect after disconnects.
- File clipboard sync: copy files/folders on Windows and paste on the Mac with `Cmd+V`, or the reverse. Files travel over the existing TLS connection with chunking, receive-window flow control, progress logs, timeouts, cancellation, duplicate-name handling, and a configurable receive directory.
- Plain-text clipboard sync: copy text on Windows and paste on the Mac with `Cmd+V`, or the reverse. Chinese, emoji, and multi-line text are supported, with line endings adapted to the destination OS.
- TLS with mutual certificates, a one-time pairing code, and certificate pinning.
- Windows tray UI: status, exit edge, return to local, startup, help/update, and quit; connection/disconnection balloons.
- Launch at login on both platforms, off by default.
- Help/GitHub/usage/update/about entries in both the Windows tray and macOS menu bar.
- macOS input injection requires Accessibility permission.
- macOS display wake when entering from the adjacent edge while the display is asleep; the display stays awake during the remote session.
- Client `--dry-run` logs input without injecting it, which is useful for single-machine debugging.

Not included: macOS host, image/rich-text clipboard sync, discovery, installer, auto-update, multi-client scheduling, or a device-revocation UI.

## File clipboard

![MouseBridge file clipboard concept](docs/assets/file-clipboard.png)

This copies files; it does not drag windows across the screen edge:

1. Copy a file or folder in Explorer/Finder on the source computer.
2. MouseBridge detects the file clipboard and transfers the contents to the peer.
3. In a destination folder on the other computer, press `Cmd+V` (macOS) or `Ctrl+V` (Windows).
4. Files are fully written into the receive directory before the system file clipboard is updated. The local clipboard is not replaced until the transfer completes.

Clipboard monitoring is independent of pointer position, but copy shortcuts still follow keyboard routing. If the pointer is controlling the Mac, a `Ctrl+C` on the Windows keyboard is forwarded to the Mac. Move the pointer back to Windows before copying a local Windows file.

Default receive directories:

- Windows: `%USERPROFILE%\Downloads\MouseBridge`
- macOS: `~/Downloads/MouseBridge`

Use `--file-dir <directory>` to change the location, or `--no-file-sync` to disable all clipboard sync (files and text). Every receive creates a timestamped batch directory so existing files are not overwritten. Duplicate source names are made unique (`name (2).ext`).

Logs report percentage, transferred bytes, and speed. An in-progress transfer is cancelled and its incomplete temporary directory is cleaned up when:

- new clipboard contents are copied (new files or text count as replacing the clipboard);
- the peer disconnects or the program exits;
- the receiver runs out of disk space, a write fails, or no progress is made for 120 seconds.

Limits and trade-offs:

- At most 50,000 entries per transfer; only regular files and directories. Symlinks and junctions are skipped.
- For Windows compatibility, `<>:"/\|?*`, control characters, reserved names, and trailing spaces/dots in filenames are replaced. Case-only collisions are treated as duplicates.
- File contents and modification times are preserved; Unix mode bits, ACLs, extended attributes, hard links, and resource forks are not.
- The transfer is a length snapshot taken at copy time. If source files change during transfer, there is no guarantee of a consistent snapshot.
- Historical receive batches are not deleted automatically, because the system clipboard may still refer to them. Clean old directories manually.
- An abnormal exit may leave `.incoming-*` directories; the next launch removes remnants older than 7 days.
- File contents are protected in transit by TLS, but the destination directory is not encrypted. Trusted LAN only.

## Text clipboard

Copying plain text on one computer sends it to the paired peer and writes it to the system clipboard, ready for `Cmd+V` or `Ctrl+V`.

Behavior and limits:

- Plain text only. Images, rich-text formatting, spreadsheet styling, and copied file objects are not included; files use the separate file-clipboard path.
- Each clipboard change is capped at 2 MiB of UTF-8 text. Larger content is skipped and logged.
- Line endings are normalized for the destination: CRLF on Windows and LF on macOS.
- Chinese, emoji, and other Unicode characters are transferred as UTF-8.
- Both ends monitor the clipboard. Text written by MouseBridge is marked and ignored, preventing an echo loop.
- Copying new content cancels an in-progress file transfer. Polling runs about every 400 ms, so the last of several rapid copies wins.
- Clipboard text may contain passwords or verification codes. Use this only between paired, trusted devices. `--no-file-sync` disables both file and text clipboard sync.

## Architecture

```text
Host A (Windows)
  Raw Input ── relative mouse movement
  Low-level hooks ── edge detection / keyboard follow / local input suppression
  Clipboard polling ── text / file manifest / chunked sends / receive window
        │
        ▼
  TLS 1.2/1.3 (mutual certificates + pairing proof)
        │
        ▼
  Wire protocol (length prefix + messages)
        │  LAN TCP / 24800
        ▼
Client B (Windows or macOS)
  SendInput / CGEventPost
  caffeinate ── sleep assertion / display wake
  System clipboard ── text writes / file writes / file URL write-back
```

The protocol is still a 4-byte little-endian length, 1-byte type, and fields, now carried over TLS with application-level pairing and certificate pinning. v0.4.0 uses protocol **v6**; v0.3.3–v0.3.5 use v5, and v0.3.1/v0.3.2 use v4. None of those older builds can interoperate, so upgrade both ends together.

When upgrading, replace the program and keep `identity.pfx` and `peers.json`; existing pinned trust normally remains valid, so re-pairing is not required.

## Build

Requirements: .NET 10 SDK. macOS packaging also requires Xcode Command Line Tools to build the menu-bar host:

```bash
xcode-select --install
```

Windows:

```powershell
cd <path-to-MouseBridge>
.\scripts\build-windows.ps1
```

If execution policy blocks the script:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build-windows.ps1
```

Output: `dist\win-x64\MouseBridge.exe`.

Quit a running MouseBridge before building; Windows locks the running `.exe` and prevents replacement.

macOS (run on a Mac):

```bash
cd /path/to/MouseBridge
chmod +x scripts/build-macos.sh
./scripts/build-macos.sh
```

Outputs:

- `dist/MouseBridge-osx-arm64.app` (Apple Silicon)
- `dist/MouseBridge-osx-x64.app` (Intel)

Each `.app` contains:

- `Contents/MacOS/MouseBridge`: command-line client.
- `Contents/MacOS/MouseBridgeMenu`: menu-bar host for status, client start/stop, help/update, and launch at login.
- `Contents/Resources/MouseBridge.icns`: Finder/Launchpad/Dock icon.
- `Contents/Resources/MenuBarIcon.png`: template menu-bar icon.

The unsigned `.app` will be blocked by Gatekeeper. Developer ID signing and notarization are required before distribution; for internal testing, allow it manually under System Settings → Privacy & Security.

Development builds use ad-hoc signing with a stable designated requirement, `identifier "com.mousebridge.menubar"`. Repackaging therefore does not invalidate the macOS Accessibility grant merely because the cdhash changes; the first install still needs manual approval. Production distribution must use Developer ID instead.

## First pairing

Assumptions:

- Windows has the keyboard and mouse, IP `192.168.1.10`.
- The macOS computer is `192.168.1.20`.
- Both are on the same LAN.

### 1. Put the macOS client in pairing mode

Grant Accessibility permission to the terminal or the packaged MouseBridge.app:

```bash
./dist/MouseBridge-osx-arm64.app/Contents/MacOS/MouseBridge doctor
```

If it reports Accessibility permission missing:

1. Open System Settings → Privacy & Security → Accessibility.
2. Enable Terminal/iTerm or `MouseBridge.app`.
3. Fully quit and relaunch.

Start pairing:

```bash
./dist/MouseBridge-osx-arm64.app/Contents/MacOS/MouseBridge client --bind 0.0.0.0:24800 --pair
```

Note the 8-character code, for example `ABCD-EFGH`.

### 2. Enter the code on the Windows host

```powershell
.\dist\win-x64\MouseBridge.exe host --peer 192.168.1.20:24800 --pair
```

Enter the code shown on the Mac. When pairing succeeds:

- The client reports that pairing is complete and the code is invalidated.
- A MouseBridge icon appears in the Windows notification area.
- Both `peers.json` files contain the other certificate fingerprint.

### 3. Daily use

Mac:

```bash
./dist/MouseBridge-osx-arm64.app/Contents/MacOS/MouseBridge client --bind 0.0.0.0:24800
```

The packaged app can also be opened directly. It is a menu-bar app: on launch it starts the client, and the menu can stop/start the client, open logs/data, toggle launch at login, check for updates, show help/about, or quit. Quitting the app stops the client. If the client exits unexpectedly, the menu-bar app restarts it with 1/2/4/8/16/30-second backoff; a single handshake timeout only drops that connection and keeps the listener running.

Install `MouseBridge.app` in `/Applications` so Launchpad indexes it. The app switches to menu-bar mode and does not stay in the Dock. `~/Applications/MouseBridge/MouseBridge.app` is a compatibility link for older scripts and shortcuts. Writing to `/Applications` needs administrator permission. If Launchpad does not refresh, run `killall Dock`.

If the menu-bar icon is missing after reinstalling:

1. Confirm you opened the `.app`, not `Contents/MacOS/MouseBridge`.
2. Check that `Contents/Resources/MouseBridge.icns` exists; old packages without `CFBundleIconFile` need rebuilding/reinstalling.
3. Refresh Finder’s icon cache: `touch /Applications/MouseBridge.app && killall Dock`.
4. If the notch or other menu-bar apps hide the icon, quit a few menu-bar apps and check again.
5. After renaming the menu-bar host, macOS may require granting Accessibility again.

On the Windows host, you can also double-click `MouseBridge.exe`. A picker window lists saved Macs; select one and click **Connect**. If the list is empty, enter the Mac’s IP/hostname below. For the first connection, tick **First-time pairing** and enter the 8-digit code shown on the Mac. Used Macs are saved to `%LOCALAPPDATA%\MouseBridge\devices.json`, so later launches only need a selection. The command-line form below remains available for scripts, shortcuts, and launch at login.

Windows (Mac on the left):

```powershell
.\dist\win-x64\MouseBridge.exe host --peer 192.168.1.20:24800 --edge left
```

Move the pointer to the **left edge** of Windows; it appears at the **right edge** of the Mac. Move left to enter the Mac. To return, slide right to the Mac’s right edge. `Ctrl + Alt + Space` is still the forced return.

If the Mac is on the right:

```powershell
.\dist\win-x64\MouseBridge.exe host --peer 192.168.1.20:24800
```

Enter from the Windows right edge; the Mac pointer appears at its left edge. Slide right to enter, then left to return.

If the Mac is above:

```powershell
.\dist\win-x64\MouseBridge.exe host --peer 192.168.1.20:24800 --edge top
```

If the Mac is below:

```powershell
.\dist\win-x64\MouseBridge.exe host --peer 192.168.1.20:24800 --edge bottom
```

All four edges can be changed from the tray’s **Exit edge** menu. The choice is written to `%LOCALAPPDATA%\MouseBridge\settings.json` and restored on the next launch. An explicit `--edge` on the command line overrides the saved setting for that run.

Edge switching uses the physical mouse connected to Windows and forwarded by MouseBridge. The Mac’s trackpad or a second mouse does not trigger it. Keyboard routing follows the same mouse; pressing `Ctrl+Alt+Space` or returning to Windows releases held keys.

Tray menu:

- Status: connection, fingerprint, paired-device count, and data directory.
- Exit edge: left/right/top/bottom with persistence. Changes during a remote session take effect on the next entry.
- Launch at login: starts the host when the current user signs in; toggle it off here.
- Return to local: releases keys and returns to Windows.
- Help: GitHub, usage, update check, about.
- Quit: uninstall hooks and the tray icon, then disconnect.

Use `--no-tray` to hide the tray UI.

## Two Windows machines

On the client machine (acting as the Mac side):

```powershell
MouseBridge.exe client --bind 0.0.0.0:24800 --pair
```

On the host:

```powershell
MouseBridge.exe host --peer <client-ip>:24800 --pair
```

After pairing, remove `--pair` on both sides for subsequent launches.

## Command line

```text
MouseBridge host   --peer <ip:port> [--edge left|right|top|bottom] [--pair] [--file-dir <dir>] [--no-file-sync] [--no-tray]
MouseBridge client [--bind <ip:port>] [--pair] [--file-dir <dir>] [--no-file-sync] [--allow-system-sleep] [--dry-run]
MouseBridge doctor
MouseBridge selftest
MouseBridge check-update [--json]
```

Common options:

- `--edge left|right|top|bottom`: edge from which the host exits; default `right`; `up`/`down` are accepted. Without it, the tray-saved setting is used.
- `--physical-modifiers`: keep Ctrl as Ctrl instead of mapping it to macOS Command.
- `--file-dir <dir>`: receive directory; defaults to `~/Downloads/MouseBridge`; supports `~`.
- `--no-file-sync`: share only keyboard/mouse; do not read, send, or write the clipboard (both files and text). The option name is kept for compatibility.
- `--allow-system-sleep`: do not stop idle system sleep on macOS. By default the client keeps the system awake so display wake can work.
- `--dry-run`: client logs events without injecting them and disables clipboard sync.
- `--verbose`: debug logs, including TLS negotiation and pinning decisions.
- `--no-hooks`: debug the host connection/tray without installing input hooks.

## Help and update checks

Windows: right-click the tray icon → **Help**, with **GitHub**, **Usage**, **Check for updates...**, and **About MouseBridge**. The About dialog also offers a confirmed way to open GitHub.

macOS: the **Help** submenu has the same entries. Update checks run through the bundled client, so they work even when the client is stopped.

Update rules:

- The version comes from the assembly version (or `Info.plist` in the macOS About window), not a hard-coded UI label.
- The source is `https://api.github.com/repos/suboy1219/MouseBridge/releases/latest`, with a 10-second timeout.
- Versions are compared numerically, e.g. `1.10.0` > `1.9.0`. Drafts, prereleases, and invalid tags are not considered updates.
- The menu item shows “Checking...” and is disabled while a check runs. Network errors, rate limits, timeouts, and invalid responses are not reported as “up to date”.
- Finding an update only opens a release page; nothing is downloaded or overwritten silently.

From the command line:

```powershell
MouseBridge.exe check-update
MouseBridge.exe check-update --json
```

`--json` returns `status` (`update` / `latest` / `none` / `error`), `current`, `latest`, `release_url`, and `message`.

## Launch at login

Launch at login is off by default and must be enabled by the user.

Windows:

- Tray → **Launch at login**. Writes the current-user `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` value named `MouseBridge`.
- The startup command preserves `--peer`, a custom `--file-dir`, and `--no-file-sync`; it does not hard-code `--edge`, so the tray setting remains authoritative.
- This is a current-user login item, not a pre-login service. It runs with normal privileges and cannot control elevated windows.
- Disable by toggling it off or deleting the Run value. If the program moves, toggle it off and on to refresh the path.

macOS:

- Menu bar → **Launch at login**. Writes `~/Library/LaunchAgents/com.mousebridge.menubar.login.plist`, which opens the menu-bar app at login; the app then starts the client.
- Install `MouseBridge.app` in `/Applications`. Toggle it off to remove the LaunchAgent and disable startup.
- If the app moves or is reinstalled, toggle it off and on to update the path.

Startup applies only to the current user session. Each user on a shared computer must configure it separately.

## Keyboard mapping

Default (PC keyboard controlling a Mac):

| Windows | macOS |
|---|---|
| Ctrl | Command |
| Win | Control |
| Alt | Option |
| Shift | Shift |

Add `--physical-modifiers` on the client for a one-to-one physical layout:

| Windows | macOS |
|---|---|
| Ctrl | Control |
| Win | Command |

v0.4.0 character keys assume a US layout. The target OS handles Chinese input methods. Some OEM keys, media keys, and numpad keys are not mapped yet.

On entering a remote session, macOS synchronizes Caps Lock state from Windows; later Caps Lock presses update both sides. Tab carries the standard `\t` character so terminals and shell completion recognize it.

If Tab still does nothing, check whether the input method is consuming it and whether Terminal has Secure Keyboard Entry enabled. Use `--verbose` and look for `Key VK=0x09` with `key=48`.

## Mac display wake

By default the macOS client uses `caffeinate -i` to prevent idle system sleep while allowing the display to sleep. The Mac can go dark while the process and TCP connection remain available.

When the pointer reaches the Windows edge adjacent to the Mac (for example, `--edge left` when the Mac is on the left), the host enters remote mode and sends `EnterRemote`. If the Mac’s main display is asleep, the client starts `caffeinate -d -u`:

- `-u` declares user activity and wakes the display.
- `-d` keeps the display awake during the remote session until returning to the host or disconnecting.

Logs show “Mac display is asleep; requested system wake” (localized in Chinese). The menu-bar app uses this behavior automatically. Add `--allow-system-sleep` to the client if you do not want MouseBridge to alter sleep policy; edge wake will stop working once the Mac sleeps.

Limits:

- Covers display sleep only. Manual sleep, lid close, low-battery sleep, or full system sleep prevent the client from receiving `EnterRemote`; Wake-on-LAN is not implemented.
- The Mac may be locked after waking. MouseBridge wakes the display only; it does not bypass the password or lock screen.
- Requires `/usr/bin/caffeinate` and permission to create power assertions. If wake fails, check the power settings and log.

## Diagnostics

```powershell
MouseBridge.exe doctor
MouseBridge.exe selftest
```

```bash
./MouseBridge doctor
./MouseBridge selftest
```

`doctor` reports:

- data directory;
- local certificate fingerprint;
- paired devices and peer fingerprints;
- platform permissions and virtual-desktop dimensions;
- macOS main-display size and sleep state.

If two computers are on the same LAN but cannot connect:

1. Make sure TCP `24800` is not blocked by the firewall.
2. Use the client’s actual LAN IP, not `127.0.0.1`.
3. Both sides need `--pair` for the first connection; one-sided pairing is rejected by TLS.
4. If `identity.pfx` or `peers.json` changed, pair again.
5. Add `--verbose` to inspect TLS, pairing, and connection logs.

For single-machine debugging, use isolated data directories:

```powershell
$env:MOUSEBRIDGE_DATA_DIR = "$env:TEMP\MouseBridge-test-client"
MouseBridge.exe client --bind 127.0.0.1:25002 --pair --dry-run --verbose
```

In another terminal:

```powershell
$env:MOUSEBRIDGE_DATA_DIR = "$env:TEMP\MouseBridge-test-host"
MouseBridge.exe host --peer 127.0.0.1:25002 --pair --no-hooks --verbose
```

## Known limitations and risks

- **Protocol v6** is used by v0.4.0 and is incompatible with v0.3.3–v0.3.5 (v5) and older v4 builds. Upgrade both ends together.
- **macOS hosting is not implemented.** Windows must be the host today.
- **File sync is automatic.** Copying a file sends it to the paired peer. Use `--no-file-sync` (which also disables text sync) or disconnect if that is not desired.
- **Text sync is automatic.** Copying plain text sends it to the paired peer and may expose passwords or verification codes. `--no-file-sync` disables both file and text sync.
- **No dedicated cancel button.** Copying new content, disconnecting, or quitting cancels the current transfer. This is convenient for LAN transfers but less controllable than a dedicated file-transfer app.
- **No resume.** An interrupted transfer must be started again by copying the file; the receiver cleans incomplete temporary directories.
- **Native file clipboard still needs real-device verification.** Automated tests cover the engine; Explorer `CF_HDROP` and Finder `NSPasteboard` paste behavior need two real machines.
- **Native text clipboard still needs real-device verification.** Automated tests cover the protocol, loop suppression, and receive path; Windows `CF_UNICODETEXT` and macOS `NSPasteboard` copy/paste behavior need two real machines.
- **Permissions and ACLs are not preserved.** Executable bits, ACLs, extended attributes, and similar metadata are lost.
- **No device-revocation UI.** Delete `peers.json` to remove trust, then pair again.
- **Pairing is not PAKE.** See the security section; high-threat environments should wait for a PAKE/OS-keystore version.
- **Private keys are not in the OS keystore.** They rely on user-account isolation and file permissions.
- **Windows elevated windows.** A normal-privilege process cannot inject into administrator windows (UIPI). Run the client elevated to control them. UAC secure desktop, lock screens, and Ctrl+Alt+Del are unsupported.
- **Games/anti-cheat.** Synthetic input is commonly ignored or blocked; do not promise game compatibility.
- **AV/EDR false positives.** Global input hooks plus injection are sensitive behaviors; distribution needs code signing and allow-list discussions.
- **macOS permissions.** Without Accessibility permission, `CGEventPost` fails silently.
- **Mac edge wake covers display sleep only.** Manual sleep, lid close, low battery, or full system sleep cannot be woken; Wake-on-LAN is not implemented.
- **Mac wake may stop at the lock screen.** MouseBridge does not bypass passwords or “require password after sleep.”
- **The macOS client prevents idle system sleep by default.** This keeps the connection available when the display sleeps but uses more laptop battery; use `--allow-system-sleep` if unnecessary.
- **Top/bottom edges can be occupied by system bars.** The Windows taskbar, macOS menu bar/Dock, or hot corners can intercept input. Choose another edge or move the bar.
- **Launch at login is a current-user login item.** Windows does not start it before login, and normal privileges cannot control administrator windows. macOS uses a LaunchAgent; moving/reinstalling the app requires toggling it again.
- **Update checks depend on the GitHub API.** Unauthenticated requests can be rate-limited (403/429); failures do not affect KVM connectivity.
- **Update checks only accept formal Releases.** The “up to date” path with v0.4.0 and the “update available” path with v0.3.5 have been exercised; drafts and prereleases are not treated as newer versions.
- **The device picker needs an interactive desktop.** Services, non-interactive sessions, or redirected no-argument launches fall back to the console menu; scripts and launch-at-login should still pass `host --peer ...` explicitly.
- **Absolute-coordinate devices.** Remote-desktop mice and some touchscreens/pen tablets use absolute coordinates; the current build ignores their movement.
- **Client edge return requires the forwarded mouse.** A Mac trackpad or separate mouse does not trigger edge return; use `Ctrl+Alt+Space` or stop the client.
- **Keyboard routing follows the forwarded main mouse.** Moving the Mac cursor with its trackpad does not change host keyboard routing.
- **Force-quitting may leave a hidden cursor.** Normal tray quit or Ctrl+C restores it; after an abnormal exit, rerun the host and press the return hotkey once, or sign out/in.
- **macOS multi-monitor support is main-display only.** Windows supports virtual-desktop coordinates.
- **Scroll direction** follows macOS “natural scrolling”; an inversion option may be needed.
- **Tray menus require an interactive desktop.** Use `--no-tray` in services/non-interactive sessions.

## Roadmap

1. macOS host capture: `CGEventTap` plus permission onboarding.
2. Discovery and pairing-revocation UI; richer naming and management for saved devices.
3. Windows DPAPI / macOS Keychain storage for identity private keys.
4. Image clipboard sync; an independent text-clipboard toggle and chunked text transfer; explicit cancel, bandwidth limits, and resumable transfers.
5. Installer, code signing, notarization, and auto-update.
6. Wake-on-LAN or a power-management helper for full macOS sleep.

## Development

```powershell
dotnet build
dotnet run -- selftest
dotnet run -- doctor
```

Directory layout:

```text
MouseBridge.csproj
Program.cs / App.cs / CliOptions / InteractiveStartup.cs
ProjectInfo.cs / UpdateChecker.cs / StartupCommand.cs
Protocol.cs / ScreenMath.cs
Security/AppPaths.cs / LocalIdentity.cs / PeerStore.cs
Security/Pairing.cs / PairingOffer.cs / TlsSession.cs / SecureHandshake.cs
Platform/PlatformHost.cs / PlatformClient.cs / PlatformDoctor.cs
Platform/Windows/Win32.cs / WindowsHost.cs / WindowsClient.cs / TrayIcon.cs / HostSettings.cs / StartupRegistration.cs / DeviceStore.cs / DevicePickerWindow.cs
Platform/Mac/MacNative.cs / MacKeyMap.cs / MacPower.cs / MacClient.cs
Clipboard/IFileClipboard.cs / WindowsFileClipboard.cs / MacFileClipboard.cs
Transfer/FileTransferPlan.cs / FileTransferSync.cs / PortableNames.cs
packaging/Info.plist / MouseBridgeMenu.swift / MouseBridge.icns / MenuBarIcon*.png
scripts/build-windows.ps1 / scripts/build-macos.sh
docs/assets/  concept graphics used in the READMEs
video/zh/     Chinese vertical demo, covers, platform copy
video/en/     English vertical demo, covers, platform copy
```

## License

The project has not declared a license. The source is publicly visible, but no permission is granted for reuse or redistribution until a license is added. If you want to reuse or distribute it, clarify licensing first.
