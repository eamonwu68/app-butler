# 验收与测试记录

版本：**AppButler / 应用管家 1.0.0（build 1）**  
日期：2026-12-26  
环境：Windows 10.0.26100 x64 桌面会话；本地测试会话为普通用户（非提升）；屏幕 2560×1440 @96 DPI；Winget v1.30.320；.NET SDK 8.0.428；Inno Setup 6.7.4。

> 证据文件位于 [docs/evidence/](evidence/)。真实更新链路的“下载/校验/安装”在隔离测试夹具中验证；没有对真实已安装软件执行升级。

## 1. 自动化测试（21 项）

命令：

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\test.ps1
```

结果：**21 通过 / 0 失败**，完整结果见 [evidence/test-results.json](evidence/test-results.json)。

| 分组 | 用例 | 覆盖点 |
|---|---|---|
| 版本 | VersionComparer 真实版本号与预发布版本排序 | 26.003.22210 > 22.001.20085；2.56.1.2 > 2.40.1；1.10 > 1.9；SemVer 预发布；前导 v；末尾 0 段等价 |
| 版本 | VersionComparer 回退自然排序 | build-17 > build-9；2026.12-r2 > 2026.11-r10；空值行为 |
| 匹配 | TextNormalizer 归一化 | Git、7-Zip、Notepad++、VS Code (User)、Ollama version、VC++、Python；Winget 包名候选 |
| Winget | WingetTableParser | 中英文名称、缺失“可用版本”列、含双空格名称、MSIX 行跳过 |
| Winget | WingetMatcher | Git、7-Zip、VS Code、同名的两个 VC++ 版本按版本号区分、自定义工具不误匹配 |
| 清单 | WingetManifestParser | 全局/安装器级 switches、MSI/WiX、exe 自定义静默参数、嵌套 AppsAndFeaturesEntries 列表 |
| 清单 | WingetPlanBuilder | 跳过无静默参数的 exe、MSIX、仅 arm64；不支持类型返回 null 以回退 |
| 持久化 | SettingsStore | 默认值、保存/读取、非法间隔回退为 6 小时 |
| 持久化 | HistoryStore | 新增、更新、倒序、重载、清空 |
| 持久化 | StateStore | 应用、更新状态、方案、枚举往返序列化 |
| 检查 | UpdateCheckService 合并官网、Winget 与不可用源 | 官网与 Winget 同版本时官网优先；Winget 独有更新；已最新；无来源；官网失败时 Winget 仍生效 |
| 检查 | UpdateCheckService Winget 不可用 | 仅官网直连仍可给出更新 |
| 方案 | UpdatePlanResolver | 本地 HTTP 测试清单 → 直连方案；404 → Winget 回退；既有官方方案保持官方来源 |
| 下载 | DownloadService 进度/校验/复用 | 本地 loopback HTTP，300,000 字节，进度到达 100%，SHA-256 一致，缓存复用不发第二次请求 |
| 下载 | DownloadService 错误摘要/404/残留 | 摘要错误抛出 `ChecksumMismatchException`；404；无 `.part` 残留 |
| 全流程 | BatchUpdateRunner 真实下载→校验→静默安装→历史 | LZMA 单文件 FakeInstaller 经真实 HTTP 下载到磁盘；校验 SHA-256；带空格参数执行；写版本标记；清理安装包；写入可重新加载的历史与完整日志 |
| 失败 | 摘要不匹配中止安装 | 校验失败时 FakeInstaller 未执行、历史记为失败、下载目录无残留 |
| Winget | Winget 回退路径成功/失败 | FakeWinget 被调用，成功与退出码 5 失败均进入历史并带日志 |
| 权限 | 无管理员权限的提权守卫 | 普通会话未设置测试覆盖变量时抛 `InvalidOperationException`（仅管理员/测试覆盖可执行） |
| 扫描 | 本机真实注册表扫描 | 真实扫描 ≥10 个应用，包含 Git；ID 唯一；无“Update for/Security Update”条目；过滤生效 |
| 图标 | IconService 提取真实 EXE 图标 | 从 `powershell.exe` 提取并缓存 PNG，第二次复用 |

FakeInstaller 是测试专用、自包含单文件可执行程序；只向测试清单指定目录写入 `installed-version.txt` 与日志，不修改真实软件。

## 2. 实时更新源冒烟

命令：

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\test.ps1 -Live
```

结果：

- 扫描本机 **226** 个 Win32 应用。
- Winget **v1.30.320 已就绪**。
- 可更新 **62**，已是最新 **34**，暂无更新源 **130**；实际耗时约 **2.7 秒**（缓存图标后）。
- 官网直连命中：
  - Git `2.40.1 → 2.56.1.2`，来自 `git-for-windows/git` 官方 GitHub Release，资产摘要为 SHA-256。
  - Microsoft Visual Studio Code (User) `1.150.0 → 1.151.1`，来自 VS Code 官方更新接口，带 SHA-256。
- 其余 60 个可更新应用来自 Winget 官方清单。
- 明细见 [evidence/live-check-detail.json](evidence/live-check-detail.json)、[evidence/live-check.json](evidence/live-check.json)。

**说明**：该检查只查询版本和下载地址，不下载或安装任何应用。

## 3. WPF 界面验收（隔离夹具）

构建：

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\build-ui-fixture.ps1 -ResetData
```

夹具使用 `UI_FIXTURE` 条件编译、独立数据目录 `%TEMP%\AppButlerUiFixture` 和普通权限 `asInvoker` 清单，**不会进入 release 构建**。它模拟 10 个应用、7 个可用更新、2 个已是最新、1 个无来源，并预置 4 条历史。

实测步骤与结果：

1. 启动后自动扫描并检查，概览显示 10 个应用 / 7 个可更新 / 2 个已是最新 / 1 个暂无来源；侧边栏徽标 7；最近历史 4 条。
2. 我的应用：10 行全部渲染；搜索 Git 过滤为 5 行；点击 Git 打开详情抽屉，来源、版本概览、安装目录、注册表路径、按钮布局与换行正确。
3. 可更新：初始 7 项，全选/取消全选与单项勾选状态、按钮文案（“更新所选（2）”）、计数（“已选择 2 / 7 项”）正确。
4. 勾选“企业报表助手”和 Git 后执行更新：顶部出现批量进度条与状态；列表项显示下载进度、MB 数、安装中与结果；按钮变为“更新进行中…”并禁用；导航与退出被阻止。
5. 过程完成：结果为 1 项成功、1 项失败；Git 从可更新列表消失，侧边栏徽标 7 → 6；失败项保留；显示“上次批量更新：1 项成功，1 项失败。详情见更新记录。”；底部 Toast 给出警告。
6. 更新记录：共 6 条（预置 4 + 新 2）；全部/成功/失败/已取消筛选切换正确；点击失败记录打开详情抽屉，展示失败原因、退出码 3、更新源、时间、备注与深色日志框。
7. 顶部“检查更新”手动触发成功，完成后显示“检查完成，发现 6 个可用更新。”。
8. 最大化/还原：用 UIA 触发原生最大化；应用转换为工作区最大化（窗口 2560×1392，任务栏不被遮挡，内容填满），再次点击“还原”回到 1280×826 原位置。修复了 WindowChrome 在大于 1280 像素屏幕上的最大化布局异常。

截图（1280×826）：[概览](screenshots/01-dashboard.png)、[我的应用](screenshots/02-apps.png)、[应用详情](screenshots/03-app-detail.png)、[更新选择](screenshots/04-updates-selected.png)、[更新进度](screenshots/05-updates-progress.png)、[批量结果](screenshots/06-updates-result.png)、[更新记录](screenshots/07-history.png)、[失败记录详情](screenshots/08-history-failure-detail.png)、[设置](screenshots/09-settings.png)、[更新后概览](screenshots/10-dashboard-after.png)。

> 截图中的记录和安装进度为夹具模拟数据，特意在备注/日志中标注“UI 验收模拟更新 / 未执行真实安装”。设置页截图为普通权限运行，因此显示橙色权限提醒；正式版以管理员清单启动后显示绿色授权状态。

## 4. 发布产物与安装包验收

发布命令：

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\release.ps1
```

发布产物：

| 产物 | 大小（字节） | SHA-256 |
|---|---:|---|
| `release/AppButler-Setup-1.0.0.exe` | 61,808,071 | `26b01de3e7e40e0d12199998cd1523473669e0e082097934176459f98c6cb382` |
| `release/AppButler-1.0.0-portable.exe`（与 `dist/AppButler-1.0.0/win-x64/AppButler.exe` 相同） | 66,644,810 | `104c1fb803c5b1f74ba869183e9fc5e8e2618fd853c249c31937686163917af4` |

发布验证：

- 安装包由 Inno Setup 6.7.4 编译，使用官方简体中文消息文件与项目品牌位图；包含主程序、使用说明、MIT 许可、第三方声明。
- 便携版为 .NET 8 自包含单文件，`FileVersion=1.0.0.0`、`ProductVersion=1.0.0`、`ProductName=应用管家`。
- 用 Windows SDK `mt.exe` 从最终 EXE 提取清单：`requestedExecutionLevel level="requireAdministrator"`，`PerMonitorV2` DPI。
- 便携版与安装包当前均为 `NotSigned`（无商业代码签名），README 已明确说明 SmartScreen 影响。

安装/升降级/卸载（自动化会话为非管理员，因此用 Inno 的 `/CURRENTUSER` + 自定义 `/DIR`，与生产默认的管理员模式共用同一安装脚本）：

```powershell
AppButler-Setup-1.0.0.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CURRENTUSER /DIR="...\AppButler Final Test" /TASKS=desktopicon
```

实测：

1. 静默安装退出码 0；生成 `AppButler.exe`、`unins000.exe`、`使用说明.txt`、`LICENSE.txt`、`THIRD-PARTY-NOTICES.md`。
2. 安装目录内 `AppButler.exe` 的 SHA-256 与发布版完全一致。
3. 开始菜单与桌面快捷方式均指向安装的 `AppButler.exe`；`HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall` 下生成显示名“应用管家”、版本 1.0.0、发布者 AppButler 的卸载项。
4. 重复安装退出码 0；随后静默卸载退出码 0；安装目录、两个快捷方式与卸载项全部消失。
5. 卸载前用户数据目录 `%LOCALAPPDATA%\AppButler` 有 158 个文件；卸载后仍为 158 个，`state.json` SHA-256 不变，证明卸载保留历史与配置。
6. 默认安装不写开机启动项；开机启动由应用内设置管理，注册最高权限登录计划任务；卸载脚本调用 `taskkill` 与 `schtasks /Delete /TN AppButler /F` 清理。

机器可读结果见 [evidence/installer-acceptance.json](evidence/installer-acceptance.json)：安装、重复安装、卸载退出码均为 0；安装文件哈希一致；安装目录、快捷方式、卸载项清理完成；用户数据文件数与 `state.json`/`history.json` 哈希在卸载前后保持不变。

**未覆盖项**

- 没有在提升权限会话下点击 UAC 后启动发布版做一次实机 UI 巡检；发布版与 UI 验收变体共享同一套界面/业务代码，差异是单文件自包含发布、管理员清单权限以及不编译 UI 夹具（发布版嵌入清单已检查）。安装包的管理员默认安装路径由标准 Inno 行为提供，本次自动化实测使用 `/CURRENTUSER` 覆盖。
- 未实际测试“注销后重新登录”触发的计划任务；在普通会话下无法创建最高权限任务。
- 没有对真实已安装应用执行更新（避免擅自改动用户软件）；真实下载/校验/静默安装/历史链路由全流程隔离测试验证，Winget 回退路径用 FakeWinget 验证，未对真实 Winget 执行升级。
- 自更新源未配置公网存储，未做应用内自更新测试。
- 安装包 UI 向导未做逐页截图验收；只验证了脚本编译与静默安装/卸载。
