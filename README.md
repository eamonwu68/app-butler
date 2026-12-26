# 应用管家 AppButler

> 发现更新，把选择权留给你。  
> Windows 本地桌面应用更新管理器 · **v1.0.0（build 1）**

[![下载安装包](https://img.shields.io/badge/下载-AppButler--Setup--1.0.0.exe-17B978?style=for-the-badge)](release/AppButler-Setup-1.0.0.exe)
[![Windows](https://img.shields.io/badge/Windows-10%201809%2B%20x64-14231E?style=for-the-badge)](#直接使用)

应用管家会自动发现电脑上已安装的 Win32 桌面应用，访问官网更新源核对版本，把可用更新列出来；你只需要勾选想升级的应用，下载、SHA-256 校验、静默安装和更新记录全部自动完成。

![应用管家概览](docs/screenshots/01-dashboard.png)

> 截图来自隔离的 UI 验收环境（`UI_FIXTURE`，模拟数据），不代表对真实软件的安装。真实扫描与官网/Winget 检查结果见[验收记录](#验收记录)。

## 直接使用

| 项目 | 内容 |
|---|---|
| 安装包（推荐分享给朋友） | [release/AppButler-Setup-1.0.0.exe](release/AppButler-Setup-1.0.0.exe) · 58.9 MB |
| 安装包 SHA-256 | `26b01de3e7e40e0d12199998cd1523473669e0e082097934176459f98c6cb382` |
| 免安装便携版 | [release/AppButler-1.0.0-portable.exe](release/AppButler-1.0.0-portable.exe) · 63.6 MB |
| 便携版 SHA-256 | `104c1fb803c5b1f74ba869183e9fc5e8e2618fd853c249c31937686163917af4` |
| 系统要求 | Windows 10 1809 及以上、x64；自包含单文件，无需安装 .NET |
| 发布清单 | [release/latest.json](release/latest.json)、[release/release-history.json](release/release-history.json) |

**给朋友的话**

1. 把 [AppButler-Setup-1.0.0.exe](release/AppButler-Setup-1.0.0.exe) 和上面的 SHA-256 一起发过去。对方可以这样核对：
   ```powershell
   Get-FileHash .\AppButler-Setup-1.0.0.exe -Algorithm SHA256
   ```
2. 双击安装包，按中文向导完成安装；默认安装到 Program Files，也可以选择仅当前用户安装。
3. 安装包和程序**没有商业代码签名**。首次运行时 Windows 可能显示 SmartScreen 的“Windows 已保护你的电脑”，核对哈希后选择“更多信息 → 仍要运行”。
4. 正式版启动时会请求一次 UAC 管理员授权，用于之后静默安装更新；不安装后台服务。只有开启“开机自动启动”时，才会注册一个登录计划任务，以便登录后免确认地在托盘运行。
5. 更短的中文操作说明见 [docs/使用说明.txt](docs/使用说明.txt)；该文件也会随安装包一起安装。

## 功能一览

- **自动发现本机应用**：读取 Windows“应用和功能”使用的注册表卸载项（HKLM/HKCU、64/32 位），过滤补丁、系统组件与更新条目，自动提取并缓存应用图标。
- **多源版本核对**：4 个内置官网直连源 + Winget 官方清单；官网源和 Winget 互相独立，一个源失败不会遮蔽另一个源的结果。
- **由你决定的更新**：默认不勾选任何应用；可选择单个、多个或全选。只升级你确认的应用，其余保持原样。
- **自动下载与静默安装**：直连方案自行下载安装包、强制校验 SHA-256、再按清单参数静默安装；不支持的安装器类型自动回退到 `winget upgrade`。
- **真实进度与结果**：逐项展示准备、下载、安装、完成/失败/取消状态；更新进行中不能误退出。
- **更新记录**：成功、失败、取消都会写入本地历史，记录版本变化、更新源、耗时、退出码、错误、SHA-256 与日志；支持筛选、详情、复制日志和导出 CSV。
- **桌面体验**：概览、我的应用、可更新、更新记录、设置五个页面；支持托盘、后台定时检查、原窗口工作区最大化、应用详情抽屉和单独检查。
- **版本管理与发布**：单一版本源、更新日志、自动化测试与发布、中文安装包、校验值与发布清单。

### 界面预览

| 我的应用 | 可更新 |
|---|---|
| ![我的应用](docs/screenshots/02-apps.png) | ![可更新](docs/screenshots/04-updates-selected.png) |

| 更新进度 | 更新记录 |
|---|---|
| ![更新进度](docs/screenshots/05-updates-progress.png) | ![更新记录](docs/screenshots/07-history.png) |

更多截图：[应用详情](docs/screenshots/03-app-detail.png) · [批量结果](docs/screenshots/06-updates-result.png) · [失败记录详情](docs/screenshots/08-history-failure-detail.png) · [设置](docs/screenshots/09-settings.png) · [更新后的概览](docs/screenshots/10-dashboard-after.png)

## 更新机制

### 1. 发现应用

`RegistryAppScanner` 读取以下位置的卸载项：

`HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall`、`HKLM\SOFTWARE\WOW6432Node\...\Uninstall`、`HKCU\SOFTWARE\...\Uninstall` 以及对应的 WOW6432Node 项。跳过 `SystemComponent=1`、`ReleaseType` 为更新/补丁、带 `ParentKeyName`、没有卸载命令或名称是系统更新的条目；对同名同版本条目去重。  
每个应用获得一个基于注册表路径的稳定 ID，并通过 Win32 图标 API 提取 64px PNG 缓存到数据目录。

### 2. 更新源

| 类型 | 覆盖 | 版本信息来源 | 安装包获取 |
|---|---|---|---|
| 官网直连 · VS Code | Microsoft Visual Studio Code（非 Insiders、非 x86） | [VS Code 官方更新接口](https://update.code.visualstudio.com/api/update/win32-x64-user/stable/latest) | 官方接口返回的安装包地址 + SHA-256 |
| 官网直连 · Git for Windows | Git / Git for Windows | [git-for-windows/git latest release](https://github.com/git-for-windows/git/releases/latest) | 官方 GitHub Release 的 x64 安装包 + 资产摘要 |
| 官网直连 · 7-Zip | 7-Zip | [ip7z/7zip latest release](https://github.com/ip7z/7zip/releases/latest) | 官方 GitHub Release 的 x64 安装包 + 资产摘要 |
| 官网直连 · Notepad++ | Notepad++ | [notepad-plus-plus latest release](https://github.com/notepad-plus-plus/notepad-plus-plus/releases/latest) | 官方 GitHub Release 的 x64 安装包 + 资产摘要 |
| Winget 官方清单 | Winget 清单能匹配到的应用 | `winget list --source winget`；应用名、包名、发布者和版本共同参与匹配 | 优先读取 [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs) 对应版本安装器清单，直接从厂商地址下载；无法直连时回退 `winget upgrade` |

**关于“自动去官网探查”的边界**：应用管家不会用通用爬虫猜测任意官网上的下载按钮，而是使用可机器读取的官方接口、官方 GitHub Release 和 Winget 官方清单。这样能给出可靠、可复现的版本和下载地址；代价是**没有出现在这些来源里的应用会显示“暂无更新源”**，而不会胡乱下载。详见[已知边界](#已知边界)。

### 3. 从勾选到完成

1. **解析方案**：官网直连方案已带安装包 URL、SHA-256 与静默参数；Winget 匹配项读取该版本安装器清单，按架构（x64/x86/neutral）和安装范围（用户/机器）选出合适的安装器，生成静默参数；不支持的安装器类型回退 Winget。
2. **下载**：`DownloadService` 通过 HTTP 流式下载到 `%LOCALAPPDATA%\AppButler\downloads`，按 100ms 节流汇报进度；校验一致的已下载文件可直接复用。
3. **强制校验**：直连安装包必须带 SHA-256 摘要，并在安装前比对；缺失或不一致会中止安装并记入历史。校验失败的 `.part` 会被清理。
4. **静默安装**：EXE 直接以清单静默参数运行；MSI/WiX 使用 `msiexec /i <file> /qn /norestart`；每个安装程序超时 20 分钟。退出码 `0` 成功，`3010`/`1641` 成功但标记需要重启，不强制重启电脑。
5. **记录**：每一步写入 `history.json` 和逐条完整日志（`logs/updates/*.log`）；数据在重启后保留。

> 应用以管理员身份运行，因此子安装程序继承管理员令牌，不会对每个应用反复弹 UAC。安装结果以安装程序退出码为准；应用不会声称替代安装程序自身的产品验证。

### 4. 权限与安全

- 发布版清单为 `requireAdministrator`，启动时请求一次 UAC；UAC 是 Windows 安全边界，无法由应用绕过。
- 只访问：官方更新接口、GitHub API/Release/raw 清单、厂商安装包下载地址和本机 `winget`。没有账号、遥测或上传行为。
- 不保存任何 API 密钥或账号；所有配置、记录、日志都在本机。
- 安装器无商业代码签名，SmartScreen 可能提示，请分发时附带 SHA-256。

## 版本管理

- 当前版本：**1.0.0（build 1）**，发布日期 2026-12-26。
- 单一版本源：[version.txt](version.txt)。`Directory.Build.props` 读取它并写入程序集/文件/产品版本。
- 人工版本历史：[CHANGELOG.md](CHANGELOG.md)，使用 Keep a Changelog 风格与语义化版本。
- 发布脚本：[scripts/release.ps1](scripts/release.ps1)。它会运行测试和实时冒烟检查、发布自包含单文件 EXE、编译 Inno Setup 中文安装包，并刷新 `release/`：
  - `AppButler-Setup-<version>.exe` + `.sha256`
  - `RELEASE_NOTES.md`
  - `latest.json`（`build` 递增，当前 build 1；`downloadUrl` 为 `null`，`selfUpdateConfigured` 为 `false`）
  - `release-history.json`
  - `SHA256SUMS.txt`
- 下发新版本：
  ```powershell
  # 1) 在 CHANGELOG.md 新增 "## [1.0.1] - YYYY-MM-DD" 章节
  powershell -ExecutionPolicy Bypass -File .\scripts\release.ps1 -Version 1.0.1
  git add .; git commit -m "release: v1.0.1"; git tag -a v1.0.1 -m "AppButler v1.0.1"
  ```
  版本号必须严格高于 [version.txt](version.txt)，且更新日志必须有对应章节，否则脚本会拒绝发布。
- 应用内自更新尚未配置（没有公网托管地址）；新版本目前通过新安装包覆盖安装，用户数据与历史记录保留。
- 安装包升级使用同一 AppId 与版本元数据；若以后修改注册表内的安装位置，应同步更新本 README 与 Inno 脚本。

## 构建与测试

### 环境

- Windows 10/11 x64，PowerShell 5.1+。
- 本地工具位于 `.tools/`（已加入 `.gitignore`）：
  - `.tools/dotnet/dotnet.exe`：.NET 8 SDK（本项目用 8.0.428 构建）。
  - `.tools/InnoSetup6/ISCC.exe`：Inno Setup 6.7.4 编译器。
- 一键准备（联网，只写入项目的 `.tools/`，不装到系统）：
  ```powershell
  powershell -ExecutionPolicy Bypass -File .\scripts\bootstrap-tools.ps1
  ```

### 常用命令

```powershell
# 核心单元/集成测试（21 项，离线可跑；FakeInstaller 会自包含发布为单文件）
powershell -ExecutionPolicy Bypass -File .\scripts\test.ps1

# 加实时来源冒烟（扫描本机 + 调 winget 与官网源，只检查、不安装任何应用）
powershell -ExecutionPolicy Bypass -File .\scripts\test.ps1 -Live

# 完整发布（测试 + 实时检查 + 发布 + 中文安装包 + 清单）
powershell -ExecutionPolicy Bypass -File .\scripts\release.ps1

# 仅构建隔离的 UI 验收夹具（不会进入发布物；-ResetData 重置夹具数据）
powershell -ExecutionPolicy Bypass -File .\scripts\build-ui-fixture.ps1 -ResetData
```

发布版可手动重建：

```powershell
.\.tools\dotnet\dotnet.exe publish .\src\AppButler\AppButler.csproj -c Release -r win-x64 `
  --self-contained true -p:RequireElevation=true -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
  -p:DebugType=None -p:DebugSymbols=false `
  -o .\dist\AppButler-1.0.0\win-x64
$env:APPBUTLER_VERSION = '1.0.0'
.\.tools\InnoSetup6\ISCC.exe .\installer\AppButler.iss
```

### 源码结构

```text
app-butler/
├─ src/
│  ├─ AppButler.Core/          # 与界面无关的核心：模型、扫描、来源、下载、安装、历史、计划任务
│  └─ AppButler/               # WPF 应用：App.xaml、MainWindow、Views、ViewModels、Theme
├─ tests/
│  ├─ AppButler.Tests/         # 自建测试运行器与本地 HTTP 测试服务器（21 个用例 + --live）
│  └─ Fixtures/FakeInstaller/  # 自包含单文件模拟安装器；只在测试中使用
├─ installer/                  # Inno Setup 脚本、品牌位图、简体中文语言文件
├─ scripts/                    # 工具准备、测试、UI 夹具、发布脚本、素材生成
├─ docs/                       # 使用说明、截图、测试证据、第三方声明
├─ release/                    # 安装包、校验值、最新发布清单、发布历史
├─ dist/                       # 发布版单文件 EXE 输出（被 .gitignore 忽略）
├─ version.txt                 # 单一版本号源
├─ CHANGELOG.md
└─ README.md
```

### UI 验收夹具说明

普通构建不包含任何夹具代码。`build-ui-fixture.ps1` 用 `UI_FIXTURE` 编译一个**仅用于界面验收**的变体，输出到 `artifacts/ui-fixture/app/`；它使用独立数据目录 `%TEMP%\AppButlerUiFixture`，模拟更新进度与历史记录，不访问网络、不安装或修改真实软件。本 README 的界面截图和 UI 操作验证来自该夹具。发布脚本和自包含发布版不定义 `UI_FIXTURE`，因此不包含夹具服务。

## 验收记录

完整测试矩阵与安装验收步骤见 [docs/TESTING.md](docs/TESTING.md)。本次（2026-12-26）关键结果：

| 验证项 | 结果 |
|---|---|
| 自动化测试套件 | **21 / 21 通过**；包含真实 HTTP 下载 → SHA-256 → 单文件安装器静默执行 → 历史持久化全流程；见 [docs/evidence/test-results.json](docs/evidence/test-results.json) |
| 实时更新源冒烟 | 扫描 **226** 个本机 Win32 应用；**62** 个可更新、**34** 个已是最新、**130** 个暂无更新源；约 **2.7 秒**；官网直连命中 Git（2.40.1 → 2.56.1.2）与 VS Code（1.150.0 → 1.151.1）；见 [docs/evidence/live-check-detail.json](docs/evidence/live-check-detail.json) |
| UI 验收（夹具模拟） | 10 个应用、7 个更新；勾选 2 项后逐项展示下载/安装进度；结果为 1 成功、1 失败（失败保留在可更新列表并记入历史）；历史 6 条、筛选、详情、日志/抽屉、手动检查、最大化/还原全部实测；见[截图](docs/screenshots/) |
| 安装包静默验收 | 最终安装包 `/CURRENTUSER` 安装 exit 0；安装文件 SHA-256 与发布版一致；开始菜单/桌面快捷方式与卸载项正确；重复安装 exit 0；静默卸载 exit 0 并清除安装目录、快捷方式、卸载项；用户数据目录 158 个文件及 `state.json`/`history.json` 哈希保持不变；见 [docs/evidence/installer-acceptance.json](docs/evidence/installer-acceptance.json) |
| 发布版元数据 | 自包含单文件 `AppButler.exe` 的 `FileVersion=1.0.0.0`、`ProductVersion=1.0.0`；嵌入清单为 `requireAdministrator`；安装包与便携版 SHA-256 已记录在 `latest.json`、`SHA256SUMS.txt` |
| 发布运行未改动用户应用 | 全程没有对真实已安装软件执行升级；真实下载/安装/历史链路在隔离测试夹具中验证，UI 中的更新过程来自模拟夹具 |

> UI 验收变体以普通权限运行，因此设置页截图顶部显示的是“当前以普通权限运行”的警示；正式发布版清单为 `requireAdministrator`，会在启动时由 UAC 授权，届时该处显示绿色已授权状态。发布脚本编译的安装包未做数字签名。

## 已知边界

- **不是通用网站爬虫**：只对内置的 4 个官网直连源和 Winget 官方清单覆盖的应用给出检查结果；未覆盖应用显示“暂无更新源”，不会猜测下载地址。
- **Win32 范围**：不列出 Microsoft Store/MSIX 应用、驱动和未注册的便携软件；部分已停止维护或版本号不规范的 Win32 条目会因清单不匹配而暂无来源。
- **Winget 依赖**：Winget 不可用时仍能检查 4 个官网直连源，但其余应用暂无更新源。Winget 清单中只有 `inno`、`nullsoft`、`burn`、`wix`/`msi` 和带明确静默参数的 `exe` 会走直连下载；其他类型回退 `winget upgrade`，其下载/校验由 winget 自身完成。
- **范围/架构匹配**：Winget 清单的安装器范围与当前应用安装范围不一致时不会强行直连，而是回退 Winget。部分多包名应用（清单路径不匹配）也会回退 Winget。
- **退出码为准**：更新成功按安装程序返回 0/3010/1641 记录；应用不会额外强制验证所有产品自己的版本落盘，也不会自动重启电脑。
- **不支持中途取消安装**：下载/安装过程没有取消按钮；关闭窗口或托盘退出在更新进行中会被阻止。异常和超时会记入失败历史。
- **UAC 与签名**：正式版和安装包均无商业签名。启动时的 UAC 无法绕过；安装程序默认需要管理员权限（可用安装向导选择仅当前用户）。发布版的提权启动本次没有在非交互环境下自动点击 UAC；已验证嵌入清单和发布产物哈希，UI 自动化在等价的普通权限开发构建和隔离夹具上完成。
- **开机启动**：仅在设置中开启后注册当前用户登录计划任务（最高权限）；运行时需管理员权限创建/查询该项。未在提升权限会话下做端到端“注销再登录”的实测。
- **自更新**：未配置公网更新清单地址，`latest.json` 的 `downloadUrl` 为 `null`；应用内不自动更新自身，新版本通过新的安装包覆盖升级。

## 数据目录

默认位于 `%LOCALAPPDATA%\AppButler`：

```text
settings.json        # 自动检查、间隔、托盘、开机启动
state.json           # 最近一次扫描的应用与检查结果缓存
history.json         # 更新历史（最多保留 1000 条）
icons/               # 应用图标缓存
downloads/           # 直连下载的安装包（成功后清理；失败/中止时可能留作排查）
logs/                # 应用日志与 logs/updates/*.log 完整更新日志
```

卸载应用管家不会删除该目录，重新安装后仍可查看更新历史；如需彻底清理，请在确认不需要历史后手动删除。UI 验收夹具使用 `%TEMP%\AppButlerUiFixture`，与正式数据完全隔离。

## 许可与第三方

- 本项目代码与原创图标素材：[MIT License](LICENSE)。
- 第三方组件与商标说明：[docs/THIRD-PARTY-NOTICES.md](docs/THIRD-PARTY-NOTICES.md)。
- Inno Setup 安装包使用官方简体中文语言文件，来源与该文件许可见 [installer/languages/README.md](installer/languages/README.md)。
