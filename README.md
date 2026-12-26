# 应用管家 AppButler

> 发现更新，把选择权留给你。  
> Windows 本地桌面应用更新管理器 · **v1.1.0（build 2）**

[![下载 v1.1.0 安装包](https://img.shields.io/badge/下载-AppButler--Setup--1.1.0.exe-17B978?style=for-the-badge)](release/AppButler-Setup-1.1.0.exe)
[![Windows](https://img.shields.io/badge/Windows-10%201809%2B%20x64-14231E?style=for-the-badge)](#直接使用)

应用管家会自动发现电脑上已安装的 Win32 桌面应用，通过官网直连源、Winget 官方清单和用户绑定的官网页面核对版本，把可用更新按**版本差距**列出来；你只需要勾选想升级的应用，下载、SHA-256 校验、静默安装和更新记录全部自动完成。它也可以一键静默卸载任意已安装应用。

![应用管家 v1.1.0 概览](docs/screenshots/01-dashboard.png)

> 界面截图来自隔离的 UI 验收夹具（`UI_FIXTURE`，模拟更新/卸载数据，不修改真实软件）。启动前权限引导页为普通权限构建的真实截图。真实扫描与官网/Winget 检查结果见[验收记录](#验收记录)。

## 直接使用

| 项目 | 内容 |
|---|---|
| 安装包（推荐分享给朋友） | [release/AppButler-Setup-1.1.0.exe](release/AppButler-Setup-1.1.0.exe) · 59.0 MB |
| 安装包 SHA-256 | `97b40936e4578f5edd6f19bc3d9345a72ecb5b63e053a08af9f8cbea5d403e2f` |
| 免安装便携版 | [release/AppButler-1.1.0-portable.exe](release/AppButler-1.1.0-portable.exe) · 63.6 MB |
| 便携版 SHA-256 | `9597168255c2943085fb493455204c5f1a51d35f174c0c8d6d8af0730299ba35` |
| 系统要求 | Windows 10 1809 及以上、x64；自包含单文件，无需安装 .NET |
| 发布清单 | [release/latest.json](release/latest.json)、[release/release-history.json](release/release-history.json) |
| 上一版本（保留） | [release/AppButler-Setup-1.0.0.exe](release/AppButler-Setup-1.0.0.exe)，历史记录见发布清单 |

**给朋友的话**

1. 把 [AppButler-Setup-1.1.0.exe](release/AppButler-Setup-1.1.0.exe) 和上面的 SHA-256 一起发过去。对方可以这样核对：
   ```powershell
   Get-FileHash .\AppButler-Setup-1.1.0.exe -Algorithm SHA256
   ```
2. 双击安装包，按中文向导安装；安装程序请求管理员权限，默认安装到 Program Files，也可以选择仅当前用户安装。安装包与程序**没有商业代码签名**，首次运行可能遇到 SmartScreen 的“Windows 已保护你的电脑”，核对哈希后选择“更多信息 → 仍要运行”。
3. **启动前权限引导**：程序先以普通权限打开一个说明页，列明为什么需要管理员权限；点击“以管理员身份启动”并在 Windows UAC 中选择“是”后，应用会以管理员身份重新打开并进入主界面。之后升级、卸载都不再重复弹 UAC；UAC 只在启动时请求一次。详细步骤见 [docs/使用说明.txt](docs/使用说明.txt)，该文件也随安装包安装。

## v1.1.0 新增

- **可更新列表按版本差距优先排序**：主版本差距 > 次版本差距 > 修订号差距 > 构建号差距，差距相同再按名称排序；每行显示“跨 N 个主版本 / 领先 N 个次版本 / 领先 N 个修订版本”等标签，概览中的待处理更新同步排序。
- **所有应用一键静默卸载**：每行右侧垃圾桶按钮与详情抽屉的“静默卸载”都会先弹出确认层；确认后优先 `winget uninstall --silent`，失败或没有 Winget 映射时回退到应用自带的静默卸载程序（QuietUninstallString、MSI `/X … /qn /norestart`、Inno `/VERYSILENT …`、NSIS `/S` 等），全程不显示卸载向导。卸载结果写入历史记录。
- **启动前权限说明与提权**：放弃 `requireAdministrator` 清单，改为普通入口 + 专属权限说明页 + 标准 UAC 提权重启，在进入任何主界面或执行扫描/检查前完成授权。
- **自定义官网源与网页嗅探**：详情抽屉新增“官网地址与网页嗅探”。粘贴官网页面后，应用管家用规则解析（版本、x64 EXE/MSI 链接、SHA-256）提取版本和下载地址；之后每次检查都重新读取该页面、更新版本并自动出现在可更新列表，安装仍走校验/静默安装流程。
- **DeepSeek 智能网页嗅探**：设置中填写自己的 API Key（DPAPI 本地加密），可选启用 AI 辅助。AI 从真实页面文本/链接中提取版本、下载地址、安装器类型与校验值；下载地址必须真实存在于当前页面，否则整条 AI 结果被拒绝。可用“保存并测试连接”验证。
- **Bing 找官网**：暂无来源的应用可点“用 Bing 搜索官网”打开浏览器搜索；找到官网后把地址粘回详情页并点“嗅探并保存”。
- **可恢复的更新排除**：可更新行内点“排除”，或在应用详情选择“排除更新”；被排除的应用不再出现在可更新列表、侧边栏计数与后台提示中。在“设置 → 已忽略的更新”、我的应用“已忽略”筛选或详情抽屉中点击“恢复”即可重新提醒。

完整条目见 [CHANGELOG.md](CHANGELOG.md)。

## 界面预览

| 可更新（按版本差距排序，可单独排除） | 自定义官网源 / Bing 找官网 / 网页嗅探 |
|---|---|
| ![可更新](docs/screenshots/04-updates-selected.png) | ![官网源](docs/screenshots/11-web-source.png) |

| 静默卸载确认 | 静默卸载进行中 |
|---|---|
| ![卸载确认](docs/screenshots/12-uninstall-confirm.png) | ![卸载进度](docs/screenshots/13-uninstall-progress.png) |

| 更新与卸载历史 | 启动前权限引导 |
|---|---|
| ![操作历史](docs/screenshots/07-history.png) | ![权限引导](docs/screenshots/00-permission-preflight.png) |

更多截图：[我的应用（每行卸载按钮）](docs/screenshots/02-apps.png) · [应用详情与官网源输入](docs/screenshots/03-app-detail.png) · [更新进度](docs/screenshots/05-updates-progress.png) · [批量结果](docs/screenshots/06-updates-result.png) · [失败记录详情](docs/screenshots/08-history-failure-detail.png) · [设置（DeepSeek 与已忽略更新）](docs/screenshots/09-settings.png) · [设置顶部](docs/screenshots/09a-settings-top.png) · [更新后概览](docs/screenshots/10-dashboard-after.png) · [卸载记录详情](docs/screenshots/15-history-uninstall-detail.png) · [排除后的更新列表](docs/screenshots/16-updates-excluded.png)

## 更新机制

### 1. 发现应用

`RegistryAppScanner` 读取 Windows“应用和功能”使用的注册表卸载项（HKLM/HKCU、64/32 位），跳过 `SystemComponent=1`、补丁/更新条目、带 `ParentKeyName` 的条目和无卸载命令的条目，对同名同版本条目去重。每个应用获得基于注册表路径的稳定 ID，并通过 Win32 图标 API 提取 64px PNG 缓存。

### 2. 更新源

| 类型 | 覆盖 | 版本信息来源 | 安装包获取 |
|---|---|---|---|
| 官网直连 · VS Code | Microsoft Visual Studio Code（非 Insiders、非 x86） | VS Code 官方更新接口 | 官方接口返回的安装包地址 + SHA-256 |
| 官网直连 · Git for Windows | Git / Git for Windows | git-for-windows/git 官方 latest release | 官方 GitHub Release 的 x64 安装包 + 资产摘要 |
| 官网直连 · 7-Zip | 7-Zip | ip7z/7zip 官方 latest release | 官方 GitHub Release 的 x64 安装包 + 资产摘要 |
| 官网直连 · Notepad++ | Notepad++ | notepad-plus-plus 官方 latest release | 官方 GitHub Release 的 x64 安装包 + 资产摘要 |
| Winget 官方清单 | Winget 清单能匹配到的应用 | `winget list --source winget`，由应用名、包名、发布者、版本共同匹配 | 优先读取 microsoft/winget-pkgs 对应版本安装器清单，从厂商地址直连下载；否则回退 `winget upgrade` |
| **自定义官网页面**（v1.1） | 用户在详情抽屉绑定官网地址的应用（尤其“暂无更新源”） | 每次检查重新读取该页面：规则解析 + 可选 DeepSeek 分析 | 页面提取的直接 x64 EXE/MSI 地址；校验规则见下 |

**关于“自动探查官网”的边界**：应用管家不使用通用爬虫乱猜下载按钮。它依赖可机器读取的官方接口、官方 GitHub Release、Winget 官方清单，以及用户明确绑定并确认的官网页面。没有出现在这些来源中的应用仍会显示“暂无更新源”，此时使用 Bing 搜索官网 + 网页嗅探来扩展，而不是伪造结果。

### 3. 网页嗅探与 DeepSeek 辅助分析

1. 在“我的应用”打开任意应用详情，找到“官网地址与网页嗅探”。点“用 Bing 搜索官网”会打开 `https://www.bing.com/search?q=<应用名> 官网 下载`；把找到的官网地址粘回输入框，点击“嗅探并保存”。
2. `WebPageSniffer` 以 `text/html` 获取页面（最多 2.5 MB），解析标题、正文与所有链接；**完全依赖 JavaScript 动态渲染、HTML 中没有版本号或安装包链接的页面可能识别失败**。
3. **规则解析**：过滤掉旧版本、便携版 ZIP、ARM64、卸载器与更新助手链接，优先 x64、下载/安装措辞与版本号匹配的 `.exe`/`.msi`；从页面标签、JSON-LD、链接文本/文件名提取版本；页面出现 64 位十六进制摘要时一并保存。
4. **DeepSeek 分析**（可选）：设置中填写自己的 API Key、Base URL（默认 `https://api.deepseek.com`，OpenAI 兼容 `/chat/completions`）和模型（默认 `deepseek-chat`）。仅当启用且 Key 非空时调用。AI 返回的 `downloadUrl` 必须真实出现在页面的链接或 HTML 中且指向 `.exe`/`.msi`，否则整条 AI 结果被作废并回退规则解析。AI 提供的 SHA-256 也必须真实出现在页面中才会保留。
5. 识别成功后，版本、下载地址、安装器类型、置信度与提取方式保存到 `custom-sources.json`，应用状态变成“可更新 / 网页嗅探 · <域名>”。下一次检查会自动重读该页面，不需要重复粘贴。
6. 网页源安装包：有 SHA-256 时强制校验；没有时**必须通过 Windows Authenticode（WinVerifyTrust）可信签名验证**，否则中止并记入历史。下载后通过文件内容识别 Inno Setup / Nullsoft NSIS / MSI / Burn；无法可靠识别静默安装方式的安装包不会被执行。

### 4. 从勾选到完成

1. **解析方案**：官网直连与自定义网页源自带 URL；Winget 匹配项读取对应版本安装器清单，按架构（x64/x86/neutral）和安装范围（用户/机器）选安装器，生成静默参数；不支持的安装器类型回退 Winget。
2. **下载**：`DownloadService` 以 HTTP 流式下载到 `%LOCALAPPDATA%\AppButler\downloads`，按 100ms 节流汇报进度；校验一致的缓存会被复用。
3. **校验**：直连安装包必须带 SHA-256 摘要或（仅网页源）通过可信数字签名验证；缺失/不一致/未签名会中止并记录。校验失败的 `.part` 会被清理。
4. **静默安装**：EXE 按清单静默参数运行；MSI/WiX 用 `msiexec /i <file> /qn /norestart`；每次安装超时 20 分钟。退出码 0 成功，3010/1641 成功但标记需重启，不强制重启。
5. **记录**：写入 `history.json` 与逐条完整日志；重启后保留。
6. **排除**：用户排除的应用仍在“我的应用”中显示为“已忽略”，但不会进入更新队列或计数；恢复后立即重新出现在可更新列表，无需重新扫描。

### 5. 静默卸载

- 确认后优先 `winget uninstall --id <包ID> --exact --silent --accept-source-agreements`；若 Winget 不可用、无映射或退出码非 0，则尝试应用自带的静默卸载命令。
- 卸载命令来自 `QuietUninstallString`（原样使用；若为 msiexec 自动补 `/qn /norestart`），或由 `UninstallString` 推导：MSI 的 `/I{GUID}` 转为 `/X{GUID}` 并加 `/qn /norestart`；`uninsNNN.exe` 追加 `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART`；其余 EXE 在尚未带静默开关时追加 `/S`。每次卸载超时 10 分钟。
- 成功、失败与取消都写入同一份历史（`Operation=Uninstall`），详情中显示“卸载前版本 / 操作结果 / 执行方式 / 操作日志”，CSV 导出含“操作类型”。
- 卸载结果以卸载程序退出码为准；应用不强制删除残留目录，也不代替用户确认（确认层会明确提示不可撤销）。

### 6. 权限与安全

- 发布版使用普通权限入口（`asInvoker`）；`PreflightWindow` 在进入主界面前说明权限用途，点击“以管理员身份启动”后以 `runas` 重新启动自身，由标准 UAC 授权。所有更新/卸载/开机启动操作都在提权后的进程内运行。
- 只有用户在设置中开启“开机自动启动”时，才注册一个当前用户登录计划任务（`/SC ONLOGON /RL HIGHEST`），避免登录时再次弹 UAC；不安装后台服务；管理员模式卸载时清理该任务。
- API Key 以 DPAPI 当前用户作用域加密后存入 `settings.json`，不写入日志、历史或 CSV；界面上用密码框输入。
- 只访问官方更新接口、GitHub API/Release/raw 清单、厂商下载地址、本机 `winget`、用户绑定的官网页面、用户配置的 DeepSeek API；Bing 搜索仅在用户点击按钮时通过默认浏览器打开。没有账号、遥测或上传行为。
- 所有安装包/程序均无商业代码签名，SmartScreen 可能提示，请随分发附带 SHA-256。

## 版本管理

- 当前版本：**1.1.0（build 2）**，发布日期 2026-12-26；上一版本 1.0.0（build 1）继续保留在 `release/`。
- 单一版本源：[version.txt](version.txt)。`Directory.Build.props` 读取它并写入程序集/文件/产品版本。
- 人工版本历史：[CHANGELOG.md](CHANGELOG.md)（Keep a Changelog 风格 + 语义化版本）。
- 发布脚本：[scripts/release.ps1](scripts/release.ps1)。它运行全部测试与实时冒烟检查、发布自包含单文件 EXE、编译 Inno Setup 中文安装包、把便携版复制进 `release/`，并刷新：
  - `AppButler-Setup-<version>.exe` + `.sha256`
  - `AppButler-<version>-portable.exe`
  - `RELEASE_NOTES.md`
  - `latest.json`（`build` 递增；当前 `version=1.1.0`、`build=2`；`downloadUrl=null`、`selfUpdateConfigured=false`）
  - `release-history.json`（保留每个版本）
  - `SHA256SUMS.txt`
- 历史发布：

  | 版本 | build | 安装包 SHA-256 | 说明 |
  |---|---:|---|---|
  | 1.0.0 | 1 | `26b01de3…c6cb382` | 首个可用版本（见 [1.0.0 安装包](release/AppButler-Setup-1.0.0.exe)） |
  | 1.1.0 | 2 | `97b40936…5d403e2f` | 版本差距排序、静默卸载、启动前权限引导、网页嗅探/DeepSeek、更新排除 |

- 下发新版本：
  ```powershell
  # 1) 在 CHANGELOG.md 新增 "## [1.1.1] - YYYY-MM-DD" 章节
  powershell -ExecutionPolicy Bypass -File .\scripts\release.ps1 -Version 1.1.1
  git add .; git commit -m "release: v1.1.1"; git tag -a v1.1.1 -m "AppButler v1.1.1"
  ```
  版本号必须严格高于 [version.txt](version.txt)，且更新日志必须有对应章节，否则脚本会拒绝发布。
- 应用内自更新尚未配置公网托管地址；新版本目前通过新安装包覆盖安装，用户数据与历史保留。Inno 使用同一 AppId，本次已实测 1.0.0 → 1.1.0 原地升级与数据保留。

## 构建与测试

### 环境

- Windows 10/11 x64，PowerShell 5.1+。
- 本地工具位于 `.tools/`（已加入 `.gitignore`）：
  - `.tools/dotnet/dotnet.exe`：.NET 8 SDK（本项目用 8.0.428 构建）。
  - `.tools/InnoSetup6/ISCC.exe`：Inno Setup 6.7.4。
- 一键准备（联网，只写入项目 `.tools/`，不装到系统）：
  ```powershell
  powershell -ExecutionPolicy Bypass -File .\scripts\bootstrap-tools.ps1
  ```

### 常用命令

```powershell
# 核心单元/集成测试（35 项，离线可跑；FakeInstaller 自动发布为单文件）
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
  --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false `
  -o .\dist\AppButler-1.1.0\win-x64
$env:APPBUTLER_VERSION = '1.1.0'
.\.tools\InnoSetup6\ISCC.exe .\installer\AppButler.iss
```

### 源码结构

```text
app-butler/
├─ src/
│  ├─ AppButler.Core/          # 模型、注册表扫描、更新源、网页嗅探、DeepSeek、下载、安装、卸载、历史、计划任务
│  └─ AppButler/               # WPF 应用：PreflightWindow、MainWindow、Views、ViewModels、Theme、UI 夹具
├─ tests/
│  ├─ AppButler.Tests/         # 自建测试运行器 + loopback HTTP 测试服务器（35 个用例 + --live）
│  └─ Fixtures/FakeInstaller/  # 自包含单文件模拟安装器/卸载器；只在测试中使用
├─ installer/                  # Inno Setup 脚本、品牌位图、简体中文语言文件
├─ scripts/                    # 工具准备、测试、UI 夹具、发布脚本、素材生成
├─ docs/                       # 使用说明、截图、证据、第三方声明
├─ release/                    # 各版本安装包/便携版、校验值、最新发布清单、发布历史
├─ dist/                       # 发布版单文件 EXE 输出（被 .gitignore 忽略）
├─ version.txt                 # 单一版本号源
├─ CHANGELOG.md
└─ README.md
```

### UI 验收夹具说明

普通构建不包含任何夹具代码。`build-ui-fixture.ps1` 用 `UI_FIXTURE` 编译一个仅用于界面验收的变体到 `artifacts/ui-fixture/app/`；使用独立数据目录 `%TEMP%\AppButlerUiFixture`，不进入发布版。它模拟更新/卸载执行过程与历史记录，不安装或修改真实软件。自 v1.1.0 起，夹具的“自定义官网源”通过**真实 WebPageSniffer + 本地 HTTP 测试页面**读取版本/下载链接，但后续下载安装仍为模拟。README 的界面截图（除权限引导页外）与该轮 UI 验收均来自该夹具。

## 验收记录（2026-12-26）

完整矩阵、步骤与证据见 [docs/TESTING.md](docs/TESTING.md)。

| 验证项 | 结果 |
|---|---|
| 自动化测试 | **35 / 35 通过**；覆盖版本差距排序、静默卸载命令推导与真实进程回退、DPAPI、自定义源注册表、DeepSeek 客户端、规则/接地校验网页嗅探、更新检查网页源、安装包类型识别、Authenticode 验证、无摘要未签名中止等；见 [docs/evidence/test-results.json](docs/evidence/test-results.json) |
| 实时更新源冒烟 | 扫描 **226** 个本机 Win32 应用；**62** 个可更新、**34** 个已是最新、**130** 个暂无来源；约 **3.1 秒**；官网直连命中 Git（2.40.1 → 2.56.1.2）与 VS Code（1.150.0 → 1.151.1）；见 [docs/evidence/live-check-detail.json](docs/evidence/live-check-detail.json) |
| UI 验收（夹具模拟） | 概览/应用/详情/可更新/历史/设置与权限引导页全部实测：版本差距排序（Git 主版本第一）、选择 2 项更新、实时进度、1 成功 1 失败、每行静默卸载确认→进行中→完成并消失、历史出现卸载条目、排除“微信”后徽标 7→6 并在设置里恢复为 7、Bing 按钮、通过真实 HTTP 本地页面完成“某公司内部工具 1.0.0→1.2.0 网页嗅探”、AI 输入区、重启/最大化/还原 |
| 启动前权限引导 | 以普通权限启动真实非夹具构建：先显示专属权限说明页（[截图](docs/screenshots/00-permission-preflight.png)），不进入主界面；退出按钮正常关闭。发布版嵌入清单已由 `mt.exe` 确认为 `asInvoker`，版本 1.1.0.0 |
| 安装包验收 | 1.1.0 独立安装、重复安装、静默卸载退出码均 0；文件哈希与便携版一致；快捷方式/卸载项正确；卸载后安装目录/快捷方式/卸载项清理；用户数据 158 个文件及 `state.json`/`history.json` 哈希保持不变；见 [docs/evidence/installer-acceptance.json](docs/evidence/installer-acceptance.json) |
| 版本升级验收 | 1.0.0 安装成功后覆盖安装 1.1.0：退出码 0，程序版本变为 1.1.0.0，卸载项显示 1.1.0，快捷方式保留，用户数据 158 个文件不变，随后卸载清理干净；见 [docs/evidence/upgrade-acceptance.json](docs/evidence/upgrade-acceptance.json) 与[上一版本](release/AppButler-Setup-1.0.0.exe) |
| 真实应用未被改动 | 全程没有升级或卸载本机任何真实应用；真实下载/安装/历史在隔离测试夹具验证，网页嗅探 UI 通过本地 HTTP 测试页面验证 |

## 已知边界

- **权限与 UAC**：真实 UAC 安全桌面的点击授权无法在非交互自动化会话中完成；已验证普通入口清单、权限说明页展示与退出、发布版 `asInvoker` 元数据以及提权后的同一套界面/业务（使用 `APPBUTLER_ALLOW_NON_ELEVATED_UPDATES=1` 的测试夹具）。没有实际点过“以管理员身份启动”后的 UAC 确认，也没有实测注销重新登录触发的开机任务。
- **DeepSeek 实际线上请求**：需要用户自己的 API Key，本次没有调用真实 DeepSeek 服务；用本地 OpenAI 兼容测试服务器验证了请求结构、Bearer 鉴权、401 错误、JSON 提取与测试连接，并验证了 AI 幻觉 URL 会被拒绝。DeepSeek 服务本身的可用性、额度、内容策略由用户账号决定。
- **网页嗅探能力**：只分析 HTTP(S) 获取到的静态 HTML/页面文本，不执行 JavaScript、不模拟点击、不绕过登录/验证码/Cloudflare；JS 渲染站点、强反爬站点、下载按钮在 JS 事件中的站点可能识别失败。提取的是直接 EXE/MSI 链接，不处理 ZIP/MSIX/APK 或需要人工点击的下载页。页面改版可能导致规则暂时失效。
- **网页源安装包信任**：无 SHA-256 时必须通过嵌入式 Authenticode 签名信任链（catalog-only 签名未覆盖）；未签名或签名无效的安装包会被阻止；无法识别安装器类型时无法静默安装。这只降低风险，不代替用户对官网来源的信任判断。
- **更新源覆盖**：仍以内置 4 个官网直连源 + Winget 官方清单为主；没有匹配项且未绑定官网页面/未成功嗅探的应用仍显示“暂无更新源”。不扫描 Microsoft Store/MSIX、驱动与未注册便携软件。
- **Winget 回退**：清单缺失/不支持的类型/范围不一致时会回退 `winget upgrade`，其下载校验由 winget 完成；Winget 不可用时非官方直连应用无法更新。
- **静默卸载覆盖**：取决于应用是否注册了可靠的 `QuietUninstallString`/`UninstallString` 或 Winget 是否支持卸载；不响应常见静默参数的卸载器可能失败或超时（失败会记录原因），部分卸载器有自己额外的确认机制。未对真实已安装应用执行卸载（避免擅自删除用户软件），真实子进程回退用 FakeInstaller 验证。
- **安装结果以退出码为准**：更新成功按安装程序返回 0/3010/1641 记录；卸载成功按卸载程序返回 0/3010/1641 记录；不强制重启，也不保证清理应用遗留数据目录。更新/卸载过程中不能取消安装进程，退出应用会被阻止。
- **自更新与签名**：没有公网托管的最新版清单，`latest.json` 的 `downloadUrl` 为 `null`；应用内不自更新。安装包和程序均无商业代码签名，分发时请附带 SHA-256。
- **发布版启动**：安装的 1.1.0 最终 EXE 的哈希、版本与嵌入清单已验证；由于 CUA 对新安装路径的应用授权请求超时，没有单独在 UI 自动化中启动最终安装副本，而是用同一源码的普通权限构建验证了权限引导页，用夹具验证了提权后的全部页面。

## 数据目录

默认位于 `%LOCALAPPDATA%\AppButler`：

```text
settings.json        # 自动检查、间隔、托盘、开机启动、排除键、AI 配置（Key 仅 DPAPI 密文）
state.json           # 最近一次扫描的应用与检查结果缓存
history.json         # 更新与静默卸载历史（最多保留 1000 条）
custom-sources.json  # 用户绑定的官网页面及最近一次嗅探结果/错误
icons/               # 应用图标缓存
downloads/           # 直连下载的安装包（成功后清理；失败/中止时可能留作排查）
logs/                # 应用日志与 logs/updates/*.log 完整更新/卸载日志
```

卸载应用管家不会删除该目录，重新安装后仍可查看更新/卸载历史上记录；如需彻底清理，请在确认不需要历史后手动删除。UI 验收夹具使用 `%TEMP%\AppButlerUiFixture`，与正式数据隔离。

## 许可与第三方

- 本项目代码与原创图标素材：[MIT License](LICENSE)。
- 第三方组件与商标说明：[docs/THIRD-PARTY-NOTICES.md](docs/THIRD-PARTY-NOTICES.md)。
- Inno Setup 安装包使用官方简体中文语言文件，来源与该文件许可见 [installer/languages/README.md](installer/languages/README.md)。
