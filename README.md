# MouseBridge

**项目介绍 / Project website:** [简体中文](https://suboy1219.github.io/suboy/tools/mouse-bridge/) · [English](https://suboy1219.github.io/suboy/en/tools/mouse-bridge/)

**MouseBridge is a software KVM preview for sharing a keyboard and mouse over a local network, with screen-edge switching and text/file clipboard sharing from a Windows host to Windows or macOS clients.**

跨 Windows / macOS 的软件 KVM 原型：一套键鼠，通过局域网控制另一台电脑，鼠标移到屏幕边缘即可切换。

当前是 **v0.4.0 文本剪贴板与设备选择预览版**，不是可发售版本。Windows 主机 → Windows/macOS 客户端的主链路已经可以运行；macOS 作为主机仍未实现。

仓库：https://github.com/suboy1219/MouseBridge
下载：https://github.com/suboy1219/MouseBridge/releases/latest

[**中文**](README.md) | [English](README.en.md)

<p align="center">
  <img src="docs/assets/hero.png" alt="MouseBridge 概念图：一套键鼠连接 Windows 与 macOS" width="100%">
</p>

<p align="center"><sub>概念界面示意，不含真实桌面、账号、IP 地址或文件数据。</sub></p>

> **预览版提示：** v0.4.0 仍不是可发售版本。Windows 可以作主机，Windows 和 macOS 可以作客户端；macOS 作主机、正式安装包、设备撤销 UI 和许可证尚未提供。请只在可信局域网使用。

## 项目速览

- **一套键鼠控制两台电脑**：鼠标碰到相邻屏幕边缘即可切出，键盘自动跟随；滑回边缘即返回。
- **文件剪贴板**：在一台电脑复制文件或文件夹，到另一台直接粘贴；内容通过现有 TLS 连接分块传输。
- **文本剪贴板**：在一台电脑复制纯文本，到另一台直接粘贴，支持中文、emoji 和跨平台换行。
- **局域网安全配对**：首次用一次性配对码连接，之后通过 TLS 双向证书和证书固定验证设备。
- **Windows 主机托盘**：状态、切出方向、开机启动、帮助 / 检测更新和退出。
- **Windows 图形化设备选择**：双击 `MouseBridge.exe` 弹出已保存的 Mac 列表；选中即连，首次连接可勾选配对，免记命令行参数。
- **尚不包含**：macOS 主机、安装器、自动更新、多客户端调度、设备撤销 UI、剪贴板图片 / 富文本同步。

目录：[演示视频](#演示视频) · [安全模型](#安全模型) · [构建](#构建) · [首次配对](#首次配对) · [已知限制](#已知限制与风险)

## 当前状态

| 角色 | Windows | macOS |
|---|---|---|
| 主机（捕获键鼠） | 已实现，含托盘 UI | 未实现 |
| 客户端（注入键鼠） | 已实现 | 已实现 |
| 文件剪贴板（复制/粘贴） | 已实现，待真机验证 | 已实现，待真机验证 |
| 文本剪贴板（纯文本） | 已实现，待真机验证 | 已实现，待真机验证 |
| 设备选择窗口 | 双击启动，保存常用 Mac | — |
| 切出方向 | 左/右/上/下，托盘可改并保存 | — |
| 触边唤醒（显示器休眠） | — | 已实现，待真机验证 |
| 帮助 / GitHub 入口 | 托盘菜单 | 菜单栏「帮助」 |
| 检测更新 | 托盘菜单 + `check-update` | 菜单栏「帮助」+ `check-update` |
| 开机启动 | 托盘开关（当前用户登录项） | 菜单栏开关（LaunchAgent 登录项） |

已实测：

- Windows 构建通过，0 警告 0 错误。
- `selftest` 覆盖协议往返、坐标映射、macOS 键位表、Win32 结构体布局、身份证书持久化、Peer 存储、配对证明、TLS 双向认证、首次配对和二次免配对重连。
- Windows 主机 ↔ Windows 客户端本机回环已验证：首次 TLS 配对成功，重启后凭证书固定直接连接。
- `selftest` 已覆盖双向文件剪贴板传输：目录递归、空目录、中文文件名、6 MB 分块/接收窗口、重名处理和两端落盘。真实 Windows/macOS 系统剪贴板仍需真机回归。
- `selftest` 已覆盖双向文本剪贴板：中文、emoji、多行、大文本、换行归一化和回环抑制；真实 Windows/macOS 系统剪贴板仍需真机回归。
- v0.3.1 修正 macOS 的 Caps Lock 注入（补上 `AlphaShift`）以及 Tab 键的 `\t` 字符信息；Shift 修饰键状态也纳入自测。
- v0.3.2 新增 macOS 触边唤醒：客户端常驻时保持系统唤醒但允许显示器休眠，鼠标从 Windows 相邻边界进入远控时自动点亮 Mac 显示器。该行为依赖 `caffeinate`，需要在真实 Mac 上验证。
- v0.3.3 把切出方向扩展到左、右、上、下四侧，并加入 Windows 托盘设置与 `settings.json` 持久化；新增四向坐标映射和返回边缘自测。
- v0.3.4 新增 Windows 托盘与 macOS 菜单栏的「帮助 / GitHub 项目主页 / 使用说明 / 检测更新 / 关于」，并加入 `check-update` 命令。更新检测使用 GitHub Releases API，10 秒超时，区分有新版本、已最新、暂无正式版和网络/限流错误。
- v0.3.4 的 `check-update` 已实测 GitHub 403 限流错误分支。v0.4.0 发布后实测：v0.4.0 显示“当前已是最新版本”，v0.3.5 显示“发现新版本 v0.4.0”。
- v0.3.5 新增 Windows 托盘和 macOS 菜单栏的“开机启动”开关；Windows 使用当前用户 `Run` 启动项，macOS 写入 `~/Library/LaunchAgents/com.mousebridge.menubar.login.plist`，默认关闭。
- v0.3.5 的开机启动命令构造已纳入自测；实际的 Windows 登录启动和 macOS 登录项注册仍需在真实登录会话中验证。
- v0.4.0 新增 Windows ↔ macOS 纯文本剪贴板双向同步：复用现有 TLS 连接，自动抑制回环，接收端按平台归一化换行；单条文本上限 2 MiB，超限内容跳过并记录警告。
- v0.4.0 将协议升级到 **v6**；v0.3.3–v0.3.5 的 v5 客户端不能与本次构建互连，需要两端同时升级。
- v0.4.0 新增 Windows 双击启动的设备选择窗口：列出 `devices.json` 中保存的 Mac，可输入地址、勾选首次配对、删除记录；连接成功后自动记录设备名和最后使用时间。窗口布局与交互仍需在真实桌面会话中人工确认。
- 修复 macOS 远控双击：鼠标按下/抬起事件现在携带连击计数（默认 500 ms、4 pt 范围），第二次点击会写入 `kCGMouseEventClickState=2`，不再被系统当作两次独立单击。
- 修复 macOS 客户端接收文件后写入系统剪贴板时的 `SIGSEGV`：`NSURL fileURLWithPath:` 现在接收 `NSString`，不再把 UTF-8 C 字符串当作 Objective-C 对象；菜单栏 App 不会因此反复重启客户端。
- 已在 Intel Mac（macOS 15.7.9）上完成 Windows → macOS 单文件传输真机回归，客户端写入文件剪贴板后保持运行。
- `selftest` 新增项目地址校验、版本数值比较，以及更新检测的暂无正式版、发现新版、已最新、403、网络失败、超时和无效 JSON 场景（使用注入 HTTP 响应）。
- 托盘图标在 Windows 10 消息循环中创建成功；菜单交互需要在真实桌面会话中人工点击确认。
- macOS `.app` 已包含菜单栏宿主和 `.icns` 图标；仍需在真实 Mac 上验证菜单栏显示与点击交互。
- macOS 运行时注入尚未在真实 Mac 上验证；代码可编译，但需要真机回归。

## 演示视频

<a href="video/zh/mousebridge-zh-1080x1920.mp4">
  <img src="video/zh/mousebridge-zh-cover-3x4.png" alt="MouseBridge 中文演示视频封面" width="320">
</a>

[观看中文演示视频](video/zh/mousebridge-zh-1080x1920.mp4) · [English version](video/en/mousebridge-en-1080x1920.mp4)

视频为 1080 × 1920 竖屏，中文版约 48.6 秒，英文版约 40.6 秒。画面使用概念界面，旁白为 AI 合成语音，不包含真实账号、设备名、IP 地址或文件内容。逐平台文案见 [`video/zh/mousebridge-zh.md`](video/zh/mousebridge-zh.md) 和 [`video/en/mousebridge-en.md`](video/en/mousebridge-en.md)。

## 安全模型

![MouseBridge 安全配对概念图](docs/assets/secure-pairing.png)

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

![MouseBridge 四向边缘切换概念图](docs/assets/edge-routing.png)

- 鼠标移动、左/右/中键、X1/X2、垂直/水平滚轮。
- 键盘跟随鼠标所在电脑：鼠标在 Windows 时键盘控制 Windows；鼠标进入 Mac 后键盘自动转到 Mac，返回时再切回 Windows。切换瞬间会释放另一侧按住的按键，避免修饰键卡住。
- 键盘按键与常见修饰键；默认把 Windows `Ctrl` 映射为 macOS `Command`，`Win` 映射为 `Control`。
- 四侧边缘切换：主机从指定边缘切出；客户端在相邻边界边缘向外滑时自动返回。可在 Windows 托盘菜单中随时修改切出方向，选择会保存。`Ctrl + Alt + Space` 仍可强制返回。
- 拖拽、多显示器虚拟桌面、高 DPI 感知、断线重连。
- 剪贴板文件同步：Windows 上 `Ctrl+C` 文件/文件夹，Mac 上 `Cmd+V` 粘贴；反向同理。文件通过现有 TLS 连接分块传输，复用接收窗口限速，支持进度日志、超时、取消、重名处理和自定义落盘目录。
- 纯文本剪贴板同步：Windows 上 `Ctrl+C` 文本，Mac 上 `Cmd+V` 粘贴；反向同理。支持中文、emoji 和多行文本，接收端按系统习惯转换换行。
- TLS 双向证书 + 一次性配对码 + 证书固定。
- Windows 主机托盘：状态、切出方向、返回本机、退出；连接/断开气泡提示。
- 开机启动：Windows 托盘和 macOS 菜单栏均可开关；Windows 登录后自动启动主机，Mac 通过系统登录项启动菜单栏 App。
- Windows 托盘和 macOS 菜单栏都提供 GitHub 项目主页、使用说明、检测更新和关于入口。
- macOS 注入需要“辅助功能”权限。
- macOS 触边唤醒：黑屏时从 Windows 相邻边界进入，自动点亮 Mac 显示器，并在远控期间保持亮屏。
- 客户端 `--dry-run` 只记录事件不注入，便于单机调试。

暂不包含：macOS 主机、剪贴板图片/富文本同步、自动发现、安装器、自动更新、多客户端调度、设备撤销 UI。

## 文件剪贴板同步

![MouseBridge 文件剪贴板概念图](docs/assets/file-clipboard.png)

这是“复制/粘贴文件”，不是把窗口直接拖过屏幕边缘。触发方式：

1. 在源电脑的资源管理器/Finder 中复制文件或文件夹。
2. MouseBridge 检测到文件剪贴板后，自动把内容传到对端。
3. 在目标电脑的目标文件夹中按 `Cmd+V`（macOS）或 `Ctrl+V`（Windows）。
4. 文件会先完整落到接收目录，再写入目标电脑的系统文件剪贴板；传输完成前不会覆盖本机剪贴板。

剪贴板监听与鼠标位置无关，但复制快捷键仍受键盘路由影响：键盘跟随鼠标所在电脑。如果鼠标正在控制 Mac，此时在 Windows 键盘上按 `Ctrl+C` 会把按键转发给 Mac；要复制 Windows 本机文件，先滑回 Windows。

默认接收目录：

- Windows：`%USERPROFILE%\Downloads\MouseBridge`
- macOS：`~/Downloads/MouseBridge`

可用 `--file-dir <目录>` 修改，或用 `--no-file-sync` 完全关闭剪贴板同步（文件与文字）。每次接收都会创建独立的时间戳目录，避免覆盖同名文件；源端重名条目会生成 `name (2).ext` 之类的名称。

进度会按百分比、已传字节和速度写入日志。以下情况会取消进行中的传输并清理未完成的临时目录：

- 再次复制新的内容（文件或文本都会被视为“剪贴板已更换”）
- 对端断开或程序退出
- 接收端磁盘空间不足、写入失败或超过 120 秒没有进展

限制与取舍：

- 单次最多 50,000 个条目；只传输普通文件和目录，符号链接/联接点会跳过。
- 为兼容 Windows，文件名中的 `<>:"/\|?*`、控制字符、Windows 保留名和结尾空格/点会被替换；文件名大小写不同的冲突按重名处理。
- 保留文件内容和修改时间；不保留 Unix 权限位、ACL、扩展属性、硬链接或资源分支。
- 传输的是复制瞬间的文件长度快照；传输过程中源文件继续变化时，不保证得到一致快照。
- 接收目录中的历史批次不会自动删除，避免破坏仍在使用的系统剪贴板；可定期手动清理旧目录。
- 异常退出可能留下 `.incoming-*` 临时目录；下次启动会清理超过 7 天的残留。
- 文件内容经过现有 TLS 连接，但目标端落盘目录没有加密。只建议在可信局域网使用。

## 文本剪贴板同步

在源电脑复制纯文本后，MouseBridge 会自动把文本发送到已配对对端并写入系统剪贴板，随后可直接按 `Cmd+V` / `Ctrl+V` 粘贴。

行为与限制：

- 只同步纯文本，不同步图片、富文本格式、表格样式或复制的文件对象；复制文件仍走文件剪贴板通道。
- 单条文本按 UTF-8 计算上限为 2 MiB，超限内容会跳过并写入警告日志。
- 接收端会把换行归一化为当前系统习惯：Windows 使用 CRLF，macOS 使用 LF。
- 文本选区中的中文、emoji 和其他 Unicode 字符按 UTF-8 传输。
- 两端都会监听系统剪贴板；由本程序写入的文本会被标记并忽略，避免两端来回循环发送。
- 复制新内容会取消仍在进行的文件传输。轮询间隔约 400 毫秒，极短的连续复制以最后一次为准。
- 剪贴板文本可能包含密码、验证码等敏感信息；只在已配对的可信设备间使用。`--no-file-sync` 会同时关闭文件和文本剪贴板同步。

## 架构

```text
主机 A（Windows）
  Raw Input ── 鼠标相对位移
  低级钩子 ── 边缘检测 / 键盘跟随转发 / 抑制本机输入
  剪贴板轮询 ── 文本 / 文件清单 / 分块发送 / 接收窗口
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
  caffeinate ── 系统休眠抑制 / 显示器唤醒
  系统剪贴板 ── 文本写入 / 文件落盘 / 写回文件 URL
```

协议仍是 4 字节小端长度 + 1 字节类型 + 字段，现在整个连接先经过 TLS，并在应用层完成证书固定/配对。v0.4.0 使用协议 **v6**；v0.3.3–v0.3.5 使用 v5，v0.3.1、v0.3.2 使用 v4，均不能与本次构建互连，两端需要同时升级。

升级时只替换程序即可，保留 `identity.pfx` 和 `peers.json`；证书固定记录仍有效，通常不需要重新配对。

## 构建

需要 .NET 10 SDK。macOS 打包还需要 Xcode Command Line Tools，用于编译菜单栏宿主：

```bash
xcode-select --install
```

Windows：

```powershell
cd <仓库目录>
.\scripts\build-windows.ps1
```

如果提示执行策略限制：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build-windows.ps1
```

输出：`dist\win-x64\MouseBridge.exe`。

发布前先退出正在运行的 MouseBridge；Windows 会锁定已运行的 `.exe`，导致无法覆盖。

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
- `Contents/MacOS/MouseBridgeMenu`：菜单栏宿主，负责显示状态栏图标、启停客户端、帮助/更新和开机启动。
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

安装版也可以直接双击 `/Applications/MouseBridge.app`。它是菜单栏 App：双击后菜单栏出现鼠标图标并自动启动客户端；点图标可以停止/启动客户端、打开日志、打开数据目录、设置开机启动、使用帮助/检测更新或退出。退出 App 会同时停止客户端。客户端意外退出时，菜单栏 App 会按 1/2/4/8/16/30 秒退避自动重启；单次握手超时只丢弃当前连接，不会停止监听。

`MouseBridge.app` 安装到 `/Applications`，因此启动台会索引它；启动后代码会切换为菜单栏模式，不常驻 Dock。`~/Applications/MouseBridge/MouseBridge.app` 是指向它的兼容链接，旧脚本和旧快捷方式仍可使用。安装到 `/Applications` 需要管理员写权限；如果启动台没有立即显示，执行 `killall Dock` 刷新。

如果重装后仍看不到图标：

1. 确认双击的是 `.app`，不是 `Contents/MacOS/MouseBridge` 命令行程序。
2. 检查 `Contents/Resources/MouseBridge.icns` 是否存在；旧包的 `Info.plist` 没有 `CFBundleIconFile`，需要重新打包或重新安装。
3. 刷新 Finder 图标缓存：`touch /Applications/MouseBridge.app && killall Dock`。
4. 菜单栏图标被刘海或其他菜单栏项挤出时，先退出几个菜单栏 App 再查看。
5. 菜单栏宿主改名后，macOS 可能要求重新授予辅助功能权限；到“系统设置 → 隐私与安全性 → 辅助功能”重新勾选 `MouseBridge.app`。

Windows 主机也可以直接双击 `MouseBridge.exe`。程序会弹出选择窗口，列出已保存的 Mac；选中一台后点 **连接** 即可。列表为空时，在下方输入 Mac 的 IP 或主机名；第一次连接勾选 **首次配对**，再输入 Mac 显示的 8 位配对码。用过的 Mac 会自动保存到 `%LOCALAPPDATA%\MouseBridge\devices.json`，下次双击直接从列表选择，不需要记命令行参数。下面的命令行方式仍然适用于脚本、快捷方式和开机启动。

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

如果 Mac 在 Windows 上方：

```powershell
.\dist\win-x64\MouseBridge.exe host --peer 192.168.1.20:24800 --edge top
```

把鼠标移到 Windows 的**上边缘**，光标会切到 Mac 的**下边缘**；先向上移动进入 Mac。返回时在 Mac 的**下边缘向下滑**。

如果 Mac 在 Windows 下方：

```powershell
.\dist\win-x64\MouseBridge.exe host --peer 192.168.1.20:24800 --edge bottom
```

把鼠标移到 Windows 的**下边缘**，光标会切到 Mac 的**上边缘**；先向下移动进入 Mac。返回时在 Mac 的**上边缘向上滑**。

四个方向都可以用托盘菜单 **切出方向** 随时修改，选择会写入 `%LOCALAPPDATA%\MouseBridge\settings.json`，下次启动继续生效。命令行显式传入 `--edge` 时，本次启动以命令行为准，会覆盖已保存的设置。

注意：边缘切换使用的是接在 Windows 上、由 MouseBridge 转发的那只鼠标。Mac 自带触控板或另一只鼠标不会触发切换。

键盘路由与鼠标同步：进入 Mac 后，物理键盘的按键会转发给 Mac；从 Mac 边缘返回后，键盘立即回到 Windows。切换时主机和客户端都会释放仍然按住的按键，避免出现 Ctrl/Shift 卡住。

托盘菜单：

- 状态：查看连接、指纹、已配对设备数量和配置目录。
- 切出方向：选择左、右、上、下边缘并保存；远程控制中修改时，下次进入生效。
- 开机启动：开启后登录 Windows 时自动启动主机；再次点击关闭。
- 返回本机：远程控制中时释放按键并回到 Windows。
- 帮助：GitHub 项目主页、使用说明、检测更新、关于 MouseBridge。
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
MouseBridge host   --peer <ip:port> [--edge left|right|top|bottom] [--pair] [--file-dir <目录>] [--no-file-sync] [--no-tray]
MouseBridge client [--bind <ip:port>] [--pair] [--file-dir <目录>] [--no-file-sync] [--allow-system-sleep] [--dry-run]
MouseBridge doctor
MouseBridge selftest
MouseBridge check-update [--json]
```

通用选项：

- `--edge left|right|top|bottom`：主机从哪一侧边缘切出，默认 `right`；也可写 `up`/`down`。不传时优先使用托盘中保存的设置。
- `--physical-modifiers`：Ctrl 保持 Ctrl，不映射为 macOS Command。
- `--file-dir <目录>`：接收文件的落盘目录，默认 `~/Downloads/MouseBridge`；支持 `~`。
- `--no-file-sync`：只共享键鼠，不读取、不发送也不写入剪贴板（文件和文本都关闭）；参数名为兼容旧版本保留。
- `--allow-system-sleep`：macOS 客户端不阻止系统空闲休眠；默认会保持系统唤醒以便触边唤醒显示器。
- `--dry-run`：客户端只记录输入事件；同时禁用剪贴板同步，避免调试时改动本机文件或剪贴板。
- `--verbose`：输出调试日志，包括 TLS 协商结果和证书固定判断。
- `--no-hooks`：仅调试主机；不安装键鼠钩子，只测试连接与托盘。

## 帮助与检测更新

Windows 主机：托盘右键 → **帮助**，包含 **GitHub 项目主页**、**使用说明**、**检测更新...** 和 **关于 MouseBridge**。关于对话框也会提供打开 GitHub 的确认入口。

macOS 菜单栏：**帮助** 子菜单包含同样的入口；检测更新由 App 内置客户端执行，因此客户端停止时也可以检查。

更新检测规则：

- 当前版本从程序集版本读取（macOS 菜单的关于窗口读取 `Info.plist`），不在界面手写固定版本号。
- 更新源为 `https://api.github.com/repos/suboy1219/MouseBridge/releases/latest`，请求超时 10 秒。
- 版本按数值比较，例如 `1.10.0` 大于 `1.9.0`；只接受正式发布版，草稿、预发布和无效标签不会当作新版本。
- 检测期间菜单项显示“正在检测更新...”并禁用，避免重复请求；网络失败、限流、超时或异常不会误报“已是最新”。
- 发现新版本时只提供打开发布页的入口，不静默下载或覆盖文件。

命令行也可直接检测：

```powershell
MouseBridge.exe check-update
MouseBridge.exe check-update --json
```

`--json` 输出 `status`（`update` / `latest` / `none` / `error`）、`current`、`latest`、`release_url` 和 `message`，供 macOS 菜单栏解析。

## 开机启动

开机启动默认关闭，需要用户在托盘或菜单栏里主动开启。

Windows：

- 托盘右键 → **开机启动**。开启后写入当前用户启动项：
  `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`，值名 `MouseBridge`。
- 自动启动命令会保留当前的 `--peer`、自定义 `--file-dir` 和 `--no-file-sync`；不写死 `--edge`，而是使用托盘保存的切出方向。
- 这是当前用户的登录启动项，在用户登录后运行，不是登录前的系统服务；以普通权限启动，不能控制管理员窗口。管理员窗口限制见下文。
- 关闭：再次点击托盘中的 **开机启动**，或删除该注册表值。程序移动位置后，关闭再开启一次即可更新路径。

macOS：

- 菜单栏 → **开机启动**。开启后写入当前用户的 `~/Library/LaunchAgents/com.mousebridge.menubar.login.plist`，登录时通过 `open` 启动菜单栏 App，随后 App 自动启动客户端。
- 建议把 `MouseBridge.app` 安装到 `/Applications`。再次点击 **开机启动** 会移除 LaunchAgent 并关闭开机启动。
- 移动或重装 App 后，关闭再开启一次以更新启动路径；也可手动删除该 plist 后重新登录。

开机启动只影响当前用户的登录会话；多用户共享同一台电脑时，每个用户需要分别设置。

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

v0.4.0 的字符键位表按 US 布局设计；中文输入法由目标系统自己处理。部分 OEM 键、媒体键、小键盘键尚未映射。

macOS 端在进入远程控制时会从 Windows 同步 Caps Lock 状态；之后按 Caps Lock 会同时更新两端状态。Tab 键会携带标准 `\t` 字符信息，便于终端和 shell 补全识别。

如果 Tab 仍无反应，先确认当前输入法没有占用 Tab，并检查 Terminal 菜单中的“安全键盘输入”（Secure Keyboard Entry）是否开启。可加 `--verbose` 查看日志中是否出现 `Key VK=0x09` 以及对应的 `key=48`。

## Mac 黑屏唤醒

macOS 客户端默认在运行期间通过 `caffeinate -i` 阻止系统空闲休眠，但不阻止显示器休眠。因此 Mac 仍会按“显示器关闭”设置黑屏，MouseBridge 进程和 TCP 连接保持可用。

当鼠标碰到 Windows 与 Mac 相邻的边界（例如 Mac 在左侧时使用 `--edge left`，在上方时使用 `--edge top`；方向可在 Windows 托盘的 **切出方向** 中修改），主机会进入远程模式并发送 `EnterRemote`。Mac 客户端如果检测到主显示器处于休眠，会启动 `caffeinate -d -u`：

- `-u`：立即声明用户活动，点亮显示器。
- `-d`：在本次远程控制期间保持显示器不睡，直到滑回主机或会话断开。

日志会显示“Mac 显示器处于休眠，已请求系统唤醒”。菜单栏版 `MouseBridge.app` 启动的客户端自动使用这套行为。若不想改变 Mac 的休眠策略，可给客户端加 `--allow-system-sleep`；此时 Mac 进入系统睡眠后，触边唤醒会失效。

限制：

- 只覆盖“显示器休眠、系统仍运行”的黑屏。手动睡眠、合盖、低电量睡眠或系统已完全睡眠时，客户端无法接收 `EnterRemote`，当前也不支持 Wake-on-LAN。
- 唤醒后如果 macOS 要求输入密码，仍需要在锁屏界面解锁；MouseBridge 只负责点亮显示器，不绕过锁屏。
- 唤醒依赖 `/usr/bin/caffeinate` 和当前用户的电源断言权限；日志出现“显示器唤醒失败”时，先检查系统电源设置和该命令是否存在。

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
- macOS 主显示器尺寸和当前休眠状态。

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

- **v0.4.0 协议为 v6，与 v0.3.3–v0.3.5（v5）及更早版本不兼容。** Windows 主机和 macOS 客户端必须同时升级。
- **macOS 主机未实现。** 目前只能 Windows 作主机，Mac 作客户端。
- **文件同步是自动触发的。** 复制文件后会把内容发送给已配对对端；不希望传文件时使用 `--no-file-sync`（同时关闭文本同步），或先断开连接。
- **文本同步也是自动触发的。** 复制纯文本后会发送给已配对对端；可能包含密码或验证码，`--no-file-sync` 会同时关闭文件和文本同步。
- **没有独立取消按钮。** 复制新内容、断开连接或退出程序会取消当前传输；适合局域网大文件，但不如专用传输工具可控。
- **断线不续传。** 传输中断后需要重新复制；接收端会清理未完成的临时目录。
- **文件剪贴板仍需真机验证。** 自动测试覆盖了传输引擎；Windows `CF_HDROP` 和 macOS `NSPasteboard` 的真实 Finder/资源管理器粘贴行为需要在两台真机上回归。
- **文本剪贴板仍需真机验证。** 自动测试覆盖了协议、回环抑制和两端写入逻辑；Windows `CF_UNICODETEXT` 与 macOS `NSPasteboard` 的真实复制/粘贴行为需要在两台真机上回归。
- **不保留权限和 ACL。** 可执行位、ACL、扩展属性等元数据会丢失。
- **没有设备撤销 UI。** 删除 `peers.json` 才能解除信任；删除后需要重新配对。
- **配对码不是 PAKE。** 详见“安全模型”；高威胁环境应等待 PAKE/系统密钥库版本。
- **私钥未接入系统密钥库。** 依赖用户账户隔离和文件权限。
- **Windows 管理员窗口。** 普通权限进程无法向管理员窗口注入（UIPI）；需要控制这类窗口时，以管理员身份运行客户端。UAC 安全桌面、锁屏、Ctrl+Alt+Del 不支持。
- **游戏/反作弊。** 合成输入通常会被忽略或拦截；不要承诺游戏场景。
- **杀软/EDR 误报。** 全局键鼠钩子 + 输入注入是典型敏感行为；正式分发需要代码签名和白名单沟通。
- **macOS 权限。** 未授予辅助功能权限时，`CGEventPost` 会静默失败。
- **Mac 触边唤醒只覆盖显示器休眠。** 手动睡眠、合盖、低电量睡眠或系统已完全睡眠时，客户端进程收不到消息，触边无法唤醒；当前不支持 Wake-on-LAN。
- **Mac 唤醒后可能停在锁屏。** MouseBridge 只点亮显示器，不会绕过密码或“睡眠后要求密码”的设置。
- **macOS 客户端默认阻止系统空闲休眠。** 这样显示器黑屏时连接仍可用，但会增加笔记本电池消耗；不需要时可加 `--allow-system-sleep`。
- **上下边缘可能被系统栏占用。** Windows 任务栏、macOS 菜单栏/Dock 或热角会抢占边缘输入；如果上/下方向不灵敏，换一个没有被占用的方向，或调整系统栏位置。
- **开机启动是当前用户的登录启动项。** Windows 不会在登录前运行，普通权限启动也无法控制系统管理员窗口；macOS 通过 LaunchAgent 启动，App 移动或重装后需要重新开关一次。
- **更新检测依赖 GitHub API。** 未认证请求可能被限流（403/429）；检测失败只提示错误，不影响 KVM 连接。
- **更新检测只认正式 Release。** v0.4.0 的“已最新”和 v0.3.5 的“发现新版”路径已实测；草稿和预发布不会当作新版本。
- **图形化设备选择需要交互式桌面。** 服务/无桌面会话或无参数启动被重定向时，会退回命令行菜单；脚本和开机启动仍应显式传 `host --peer ...`。
- **绝对坐标设备。** 远程桌面、部分触摸屏/手写板使用绝对坐标鼠标，当前版本会忽略其移动。
- **客户端边缘返回依赖转发鼠标。** Mac 自带触控板或独立鼠标不会触发边缘返回；这种情况请用 `Ctrl+Alt+Space` 或停止客户端。
- **键盘跟随的是 MouseBridge 转发的主鼠标。** 在 Mac 本机用触控板移动光标不会改变主机的键盘路由。
- **强制退出可能留下隐藏光标。** 正常从托盘退出或 `Ctrl+C` 会恢复；异常终止后重新运行主机并按一次返回热键，或重新登录 Windows 会话。
- **macOS 多显示器暂只使用主显示器。** Windows 端支持虚拟桌面坐标。
- **滚轮方向**受 macOS“自然滚动”设置影响，可能需要后续加反转开关。
- **托盘菜单需要交互式桌面。** 在服务/无桌面会话中请使用 `--no-tray`。

## 下一阶段

1. macOS 主机捕获：`CGEventTap` + 权限引导。
2. 自动发现与配对撤销 UI；完善已保存设备的命名和管理。
3. Windows DPAPI / macOS Keychain 保存身份私钥。
4. 剪贴板图片同步；文本剪贴板增加独立开关和分块传输；文件传输增加显式取消、带宽限制和断点续传。
5. 安装包、代码签名、公证、自动更新。
6. macOS 系统睡眠场景的 Wake-on-LAN 或电源管理 helper。

## 开发

```powershell
dotnet build
dotnet run -- selftest
dotnet run -- doctor
```

目录：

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
docs/assets/                  README 概念效果图
video/zh/                     中文竖屏视频、封面与发布文案
video/en/                     英文竖屏视频、封面与发布文案
```

项目暂未选择开源许可证；如果要复用或分发，先明确许可证。
