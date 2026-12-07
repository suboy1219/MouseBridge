# MouseBridge

跨 Windows / macOS 的软件 KVM 原型：一套键鼠，通过局域网控制另一台电脑，鼠标移到屏幕边缘即可切换。

当前是 **v0.2.1 安全配对预览版**，不是可发售版本。Windows 主机 → Windows/macOS 客户端的主链路已经可以运行；macOS 作为主机仍未实现。

## 当前状态

| 角色 | Windows | macOS |
|---|---|---|
| 主机（捕获键鼠） | 已实现，含托盘 UI | 未实现 |
| 客户端（注入键鼠） | 已实现 | 已实现 |

已实测：

- Windows 构建通过，0 警告 0 错误。
- `selftest` 覆盖协议往返、坐标映射、macOS 键位表、Win32 结构体布局、身份证书持久化、Peer 存储、配对证明、TLS 双向认证、首次配对和二次免配对重连。
- Windows 主机 ↔ Windows 客户端本机回环已验证：首次 TLS 配对成功，重启后凭证书固定直接连接。
- 托盘图标在 Windows 10 消息循环中创建成功；菜单交互需要在真实桌面会话中人工点击确认。
- macOS `.app` 已包含菜单栏宿主和 `.icns` 图标；仍需在真实 Mac 上验证菜单栏显示与点击交互。
- macOS 运行时注入尚未在真实 Mac 上验证；代码可编译，但需要真机回归。

## v0.2.1 安全模型

每台设备第一次运行时生成一份长期身份：

- ECDSA P-256 自签名证书，有效期 10 年。
- Windows 保存在 `%LOCALAPPDATA%\MouseBridge\`；macOS 保存在 `~/Library/Application Support/MouseBridge/`。
- 已配对设备记录在 `peers.json`，内容是对方的 SHA-256 证书指纹。

首次配对：

1. 客户端加 `--pair`，显示一次性 8 位配对码（Crockford Base32，10 分钟有效）。
2. 主机加 `--pair`，启动时输入该配对码（输入隐藏）；主机配对模式同样 10 分钟后失效。
3. 双方先建立 TLS 1.2/1.3 双向证书连接，再用配对码做 HMAC 证明。
4. 证明覆盖双方证书指纹、双方随机数和设备名；成功后各自固定对方证书。

之后连接：

- TLS 只接受 `peers.json` 中已固定的证书指纹，不匹配直接拒绝。
- 配对码一次性使用；任一端配对成功后，客户端的配对码和主机的配对模式都会立即失效。

安全边界与取舍：

- 这不是 PAKE。配对码认证可以抵抗被动监听和普通中间人，但主动中间人理论上仍可离线尝试 8 位配对码；40 位熵 + PBKDF2-HMAC-SHA256（210,000 次）让暴力破解代价较高，但不等同于 PAKE 的安全证明。
- 私钥文件没有用 Windows DPAPI 或 macOS Keychain 加密，依赖用户配置目录权限（Unix 上为 `0600`）。正式版应接入系统密钥库。
- 目前没有撤销/设备管理 UI。解除信任：删除 `peers.json`；重置本机身份：删除 `identity.pfx` 后重新配对。
- 不要把 24800 端口映射到公网。只建议在可信任局域网使用。

## 功能范围

- 鼠标移动、左/右/中键、X1/X2、垂直/水平滚轮。
- 键盘跟随鼠标所在电脑：鼠标在 Windows 时键盘控制 Windows；鼠标进入 Mac 后键盘自动转到 Mac，返回时再切回 Windows。切换瞬间会释放另一侧按住的按键，避免修饰键卡住。
- 键盘按键与常见修饰键；默认把 Windows `Ctrl` 映射为 macOS `Command`，`Win` 映射为 `Control`。
- 双侧边缘切换：主机从指定边缘切出；客户端在相邻边界边缘向外滑时自动返回。`Ctrl + Alt + Space` 仍可强制返回。
- 拖拽、多显示器虚拟桌面、高 DPI 感知、断线重连。
- TLS 双向证书 + 一次性配对码 + 证书固定。
- Windows 主机托盘：状态、返回本机、退出；连接/断开气泡提示。
- macOS 注入需要“辅助功能”权限。
- 客户端 `--dry-run` 只记录事件不注入，便于单机调试。

暂不包含：macOS 主机、剪贴板/文件传输、自动发现、开机自启、安装器、自动更新、多客户端调度、设备撤销 UI。

## 架构

```text
主机 A（Windows）
  Raw Input ── 鼠标相对位移
  低级钩子 ── 边缘检测 / 键盘跟随转发 / 抑制本机输入
        │
        ▼
  TLS 1.2/1.3（双向证书 + 配对码证明）
        │
        ▼
  Wire 协议（长度前缀 + 消息）
        │  局域网 TCP / 24800
        ▼
客户端 B（Windows 或 macOS）
  SendInput / CGEventPost
```

协议仍是 4 字节小端长度 + 1 字节类型 + 字段，但现在整个连接先经过 TLS，并在应用层完成证书固定/配对。

## 构建

需要 .NET 10 SDK。macOS 打包还需要 Xcode Command Line Tools，用于编译菜单栏宿主：

```bash
xcode-select --install
```

Windows：

```powershell
cd D:\github\MouseBridge
.\scripts\build-windows.ps1
```

如果提示执行策略限制：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build-windows.ps1
```

输出：`dist\win-x64\MouseBridge.exe`。

macOS（在 Mac 上执行）：

```bash
cd /path/to/MouseBridge
chmod +x scripts/build-macos.sh
./scripts/build-macos.sh
```

输出：

- `dist/MouseBridge-osx-arm64.app`（Apple Silicon）
- `dist/MouseBridge-osx-x64.app`（Intel）

每个 `.app` 都包含：

- `Contents/MacOS/MouseBridge`：命令行客户端。
- `Contents/MacOS/MouseBridgeMenu`：菜单栏宿主，负责显示状态栏图标、启停客户端。
- `Contents/Resources/MouseBridge.icns`：Finder、启动台和 Dock 使用的 App 图标。
- `Contents/Resources/MenuBarIcon.png`：菜单栏模板图标。

未签名 `.app` 会被 Gatekeeper 拦截。对外分发前需要 Developer ID 签名并公证；内测可以在“系统设置 → 隐私与安全性”里手动允许。

本机开发版使用 ad-hoc 签名，并显式指定稳定的 designated requirement
`identifier "com.mousebridge.menubar"`。这样重新打包不会因为 cdhash 变化而
让 macOS 辅助功能授权失效；首次安装仍需要手动授权一次。正式分发不应依赖这个
开发签名，应改用 Developer ID。

## 首次配对

假设：

- Windows 电脑接着鼠标键盘，IP 为 `192.168.1.10`。
- macOS 电脑 IP 为 `192.168.1.20`。
- 两台电脑在同一局域网。

### 1. macOS 客户端进入配对模式

先给终端（或打包后的 MouseBridge.app）辅助功能权限：

```bash
./dist/MouseBridge-osx-arm64.app/Contents/MacOS/MouseBridge doctor
```

如果显示“辅助功能权限: 未授予”：

1. 打开“系统设置 → 隐私与安全性 → 辅助功能”。
2. 勾选运行命令的终端（例如 Terminal / iTerm），或 `MouseBridge.app`。
3. 完全退出并重新运行。

启动配对：

```bash
./dist/MouseBridge-osx-arm64.app/Contents/MacOS/MouseBridge client --bind 0.0.0.0:24800 --pair
```

记下终端显示的 8 位配对码，例如 `ABCD-EFGH`。

### 2. Windows 主机输入配对码

```powershell
.\dist\win-x64\MouseBridge.exe host --peer 192.168.1.20:24800 --pair
```

看到提示后输入 Mac 上显示的配对码（输入会显示为 `*`）。连接成功后：

- 客户端显示“配对完成，配对码已失效”。
- Windows 通知区出现 MouseBridge 图标。
- 主机和 Mac 的 `peers.json` 都记录了对方证书指纹。

### 3. 日常使用

Mac：

```bash
./dist/MouseBridge-osx-arm64.app/Contents/MacOS/MouseBridge client --bind 0.0.0.0:24800
```

安装版也可以直接双击 `/Applications/MouseBridge.app`。它是菜单栏 App：双击后菜单栏出现鼠标图标并自动启动客户端；点图标可以停止/启动客户端、打开日志、打开数据目录或退出。退出 App 会同时停止客户端。

`MouseBridge.app` 安装到 `/Applications`，因此启动台会索引它；启动后代码会切换为菜单栏模式，不常驻 Dock。`~/Applications/MouseBridge/MouseBridge.app` 是指向它的兼容链接，旧脚本和旧快捷方式仍可使用。安装到 `/Applications` 需要管理员写权限；如果启动台没有立即显示，执行 `killall Dock` 刷新。

如果重装后仍看不到图标：

1. 确认双击的是 `.app`，不是 `Contents/MacOS/MouseBridge` 命令行程序。
2. 检查 `Contents/Resources/MouseBridge.icns` 是否存在；旧包的 `Info.plist` 没有 `CFBundleIconFile`，需要重新打包或重新安装。
3. 刷新 Finder 图标缓存：`touch /Applications/MouseBridge.app && killall Dock`。
4. 菜单栏图标被刘海或其他菜单栏项挤出时，先退出几个菜单栏 App 再查看。
5. 菜单栏宿主改名后，macOS 可能要求重新授予辅助功能权限；到“系统设置 → 隐私与安全性 → 辅助功能”重新勾选 `MouseBridge.app`。

Windows（假设 Mac 在 Windows 左侧）：

```powershell
.\dist\win-x64\MouseBridge.exe host --peer 192.168.1.20:24800 --edge left
```

把鼠标移到 Windows 的**左边缘**，光标会切到 Mac 的**右边缘**；先向左移动进入 Mac。要回 Windows，就把同一只鼠标向右滑回 Mac 的**右边缘**。`Ctrl + Alt + Space` 仍可作为兜底返回方式。

如果 Mac 在 Windows 右侧：

```powershell
.\dist\win-x64\MouseBridge.exe host --peer 192.168.1.20:24800
```

从 Windows 右边缘进入时，Mac 光标出现在左边缘；先向右移动进入 Mac，再向左滑回左边缘返回。

注意：边缘切换使用的是接在 Windows 上、由 MouseBridge 转发的那只鼠标。Mac 自带触控板或另一只鼠标不会触发切换。

键盘路由与鼠标同步：进入 Mac 后，物理键盘的按键会转发给 Mac；从 Mac 边缘返回后，键盘立即回到 Windows。切换时主机和客户端都会释放仍然按住的按键，避免出现 Ctrl/Shift 卡住。

托盘菜单：

- 状态：查看连接、指纹、已配对设备数量和配置目录。
- 返回本机：远程控制中时释放按键并回到 Windows。
- 退出：正常卸载钩子、托盘图标并断开连接。

不想显示托盘时加 `--no-tray`。

## 两台 Windows 测试

客户端机器（模拟 Mac）：

```powershell
MouseBridge.exe client --bind 0.0.0.0:24800 --pair
```

主机机器：

```powershell
MouseBridge.exe host --peer <客户端IP>:24800 --pair
```

配对成功后再次启动时都去掉 `--pair`。

## 命令行

```text
MouseBridge host   --peer <ip:port> [--edge right|left] [--pair] [--no-tray]
MouseBridge client [--bind <ip:port>] [--pair] [--dry-run]
MouseBridge doctor
MouseBridge selftest
```

通用选项：

- `--physical-modifiers`：Ctrl 保持 Ctrl，不映射为 macOS Command。
- `--verbose`：输出调试日志，包括 TLS 协商结果和证书固定判断。
- `--no-hooks`：仅调试主机；不安装键鼠钩子，只测试连接与托盘。

## 键盘映射

默认（PC 键盘控制 Mac 更顺手）：

| Windows | macOS |
|---|---|
| Ctrl | Command |
| Win | Control |
| Alt | Option |
| Shift | Shift |

需要物理键位一一对应时，在客户端加 `--physical-modifiers`：

| Windows | macOS |
|---|---|
| Ctrl | Control |
| Win | Command |

v0.2.1 的字符键位表按 US 布局设计；中文输入法由目标系统自己处理。部分 OEM 键、媒体键、小键盘键尚未映射。

## 诊断

```powershell
MouseBridge.exe doctor
MouseBridge.exe selftest
```

```bash
./MouseBridge doctor
./MouseBridge selftest
```

`doctor` 会显示：

- 数据目录。
- 本机证书指纹。
- 已配对设备和对方指纹。
- 平台权限与虚拟桌面尺寸。

如果两台电脑在同一局域网但仍连不上：

1. 确认客户端监听的 `24800` 端口没有被防火墙拦截。
2. 主机使用客户端实际局域网 IP，不是 `127.0.0.1`。
3. 第一次连接必须双方都加 `--pair`；只加一边会被 TLS 拒绝。
4. 如果换过 `identity.pfx` 或 `peers.json`，需要重新配对。
5. 加 `--verbose` 查看 TLS、配对和连接日志。

单机调试可用隔离的数据目录，避免污染真实配对记录：

```powershell
$env:MOUSEBRIDGE_DATA_DIR = "$env:TEMP\MouseBridge-test-client"
MouseBridge.exe client --bind 127.0.0.1:25002 --pair --dry-run --verbose
```

另一个终端：

```powershell
$env:MOUSEBRIDGE_DATA_DIR = "$env:TEMP\MouseBridge-test-host"
MouseBridge.exe host --peer 127.0.0.1:25002 --pair --no-hooks --verbose
```

## 已知限制与风险

- **macOS 主机未实现。** 目前只能 Windows 作主机，Mac 作客户端。
- **没有设备撤销 UI。** 删除 `peers.json` 才能解除信任；删除后需要重新配对。
- **配对码不是 PAKE。** 详见“安全模型”；高威胁环境应等待 PAKE/系统密钥库版本。
- **私钥未接入系统密钥库。** 依赖用户账户隔离和文件权限。
- **Windows 管理员窗口。** 普通权限进程无法向管理员窗口注入（UIPI）；需要控制这类窗口时，以管理员身份运行客户端。UAC 安全桌面、锁屏、Ctrl+Alt+Del 不支持。
- **游戏/反作弊。** 合成输入通常会被忽略或拦截；不要承诺游戏场景。
- **杀软/EDR 误报。** 全局键鼠钩子 + 输入注入是典型敏感行为；正式分发需要代码签名和白名单沟通。
- **macOS 权限。** 未授予辅助功能权限时，`CGEventPost` 会静默失败。
- **绝对坐标设备。** 远程桌面、部分触摸屏/手写板使用绝对坐标鼠标，v0.2.1 会忽略其移动。
- **客户端边缘返回依赖转发鼠标。** Mac 自带触控板或独立鼠标不会触发边缘返回；这种情况请用 `Ctrl+Alt+Space` 或停止客户端。
- **键盘跟随的是 MouseBridge 转发的主鼠标。** 在 Mac 本机用触控板移动光标不会改变主机的键盘路由。
- **强制退出可能留下隐藏光标。** 正常从托盘退出或 `Ctrl+C` 会恢复；异常终止后重新运行主机并按一次返回热键，或重新登录 Windows 会话。
- **macOS 多显示器暂只使用主显示器。** Windows 端支持虚拟桌面坐标。
- **滚轮方向**受 macOS“自然滚动”设置影响，可能需要后续加反转开关。
- **托盘菜单需要交互式桌面。** 在服务/无桌面会话中请使用 `--no-tray`。

## 下一阶段

1. macOS 主机捕获：`CGEventTap` + 权限引导。
2. 自动发现、设备列表和配对撤销 UI。
3. Windows DPAPI / macOS Keychain 保存身份私钥。
4. 剪贴板文本同步，再考虑图片/文件。
5. 安装包、代码签名、公证、自动更新。

## 开发

```powershell
dotnet build
dotnet run -- selftest
dotnet run -- doctor
```

目录：

```text
MouseBridge.csproj
Program.cs / App.cs / CliOptions
Protocol.cs / ScreenMath.cs
Security/AppPaths.cs / LocalIdentity.cs / PeerStore.cs
Security/Pairing.cs / PairingOffer.cs / TlsSession.cs / SecureHandshake.cs
Platform/PlatformHost.cs / PlatformClient.cs / PlatformDoctor.cs
Platform/Windows/Win32.cs / WindowsHost.cs / WindowsClient.cs / TrayIcon.cs
Platform/Mac/MacNative.cs / MacKeyMap.cs / MacClient.cs
packaging/Info.plist / MouseBridgeMenu.swift / MouseBridge.icns / MenuBarIcon*.png
scripts/build-windows.ps1 / scripts/build-macos.sh
```

项目暂未选择开源许可证；如果要复用或分发，先明确许可证。
