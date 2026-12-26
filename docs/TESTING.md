# 验收与测试记录

版本：**AppButler / 应用管家 1.2.0（build 3）**  
日期：2026-12-26  
环境：Windows 10.0.26100 x64 桌面会话；本地测试会话为普通用户（非提升）；屏幕 2560×1440 @96 DPI；Winget v1.30.320；.NET SDK 8.0.428；Inno Setup 6.7.4。

> 证据文件位于 [docs/evidence/](evidence/)。真实更新/卸载链路的“下载/执行/回退”在隔离测试夹具中验证；没有对真实已安装软件执行升级或卸载。

## 1. 自动化测试（42 项）

命令：

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\test.ps1
```

结果：**42 通过 / 0 失败**，完整结果见 [evidence/test-results.json](evidence/test-results.json)（`version=1.2.0`）。

### 1.1 前序回归（35 项）

- **21 项基础回归**：版本号比较/归一化；Winget 表格解析、匹配、清单与方案构建；Settings/History/State 持久化；官网与 Winget 合并、回退；DownloadService 进度、SHA-256、404、缓存、残留清理；真实 HTTP 下载 → 校验 → FakeInstaller 静默安装 → 历史全流程；摘要不匹配中止；Winget 回退成功/失败；无管理员且非测试模式拒绝安装；真实注册表扫描与真实图标提取。
- **14 项 v1.1 回归**：VersionGap 排序；AppIdentity 排除键；DPAPI 加密往返；CustomSourceRegistry；Settings 排除/AI 配置；DeepSeek 请求、鉴权错误、JSON 解析、测试连接；WebPageSniffer 规则解析；AI 结果需来自页面链接、拒绝幻觉 URL；UpdateCheckService 网页源成功/404；静默卸载命令推导（MSI/Quiet/Inno/NSIS/`/S`）；AppUninstallService Winget 优先与失败回退、非零退出、无命令；安装包类型识别与 WinVerifyTrust（FakeInstaller 未签名拒绝、已签名 Git 通过）；网页源无摘要未签名在安装前中止。

### 1.2 v1.2.0 新增（7 项）

| 用例 | 覆盖点与结果 |
|---|---|
| UpdatePauseGate：暂停/继续等待与取消语义 | 未暂停立即返回；暂停时 `WaitWhilePausedAsync` 不完成，`Pause` 幂等，`Resume` 释放并返回“确实等待过”；暂停中取消令牌抛出 `OperationCanceledException` |
| UpdateRunOptions：默认 5 并发并限制在 2–10 | 默认/归一化=5；1→2、-3→2、11→10、99→10、8→8 |
| SettingsStore：并发默认 5、保存后重载，非法值回退 5 | 新 store 默认 5；保存 8 后重载为 8且 `Copy()` 携带；写入手工 JSON 的 1 与 99 读取为 5；10 读取为 10 |
| BatchUpdateRunner：默认 5 并发，可按设置限制为 2 或 10 | 8 个 Winget-only Fake 任务默认运行：同时活跃峰值 **5**，全部成功，返回记录按请求顺序；5 个任务设置 `MaxConcurrency=2`：峰值 **2**；3 个任务设置 10：峰值 **3**；历史累计 16 条 |
| BatchUpdateRunner：暂停不启动新任务，继续后全部完成 | 6 个任务、并发 2、每个 Fake 处理 140ms；启动 45ms 后暂停；320ms 后只调用了 **2** 次、活跃为 0（没有启动新任务）；继续后 6 项全部成功、峰值 2 |
| DownloadService：暂停后字节不再增长，继续后完成并校验 | 自定义慢速 HTTP 响应内容（2 MB+123 字节，每 32KB 延迟 12ms）；读取到 >0 字节后暂停；250ms 后记录字节，再等 400ms 字节完全不变且下载未完成；继续后在 15 秒内完成、长度/SHA-256/校验标志正确、文件存在 |
| BatchUpdateRunner：取消时停止当前任务，未开始任务也返回已取消记录 | 6 个任务默认并发 5，Fake 等待 30s；确认 5 个已开始后取消：5 秒内返回 6 条记录全部 `Cancelled`，其中 5 条“更新已取消”、1 条“任务尚未开始”，历史 6 条，活跃清零；暂停中再取消 4 个请求：3 秒内返回 4 条取消记录、Winget 调用数不变、历史累计 10 条 |

测试专用 `FakeWingetClient` 新增可注入的异步 `UpgradeHandler` 与线程安全列表，用于并发与取消测试；`ElevationHelper.AllowNonElevatedEnvironmentVariable=1` 仅在这些测试期间设置并在 `finally` 恢复。FakeInstaller 仍为自包含单文件测试夹具，不修改真实软件。

## 2. 实时更新源冒烟

命令：

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\test.ps1 -Live
```

本次 release 中运行结果：

- 扫描本机 **217** 个 Win32 应用；Winget **v1.30.320 已就绪**。
- 可更新 **53**，已是最新 **34**，暂无更新源 **130**；约 **5.9 秒**。
- 官网直连命中 Git `2.40.1 → 2.56.1.2`（`git-for-windows/git` 官方 GitHub Release，带资产 SHA-256）。
- **本次环境波动**：Visual Studio Code 官网更新接口返回 `The SSL connection could not be established, see inner exception.`，被记入 `notices`；VS Code 本次未通过官网直连命中，应用数由上次 226/62 变为 217/53。Winget 清单与 Git 官方源正常，冒烟测试通过（不隐藏该网络错误）。
- 明细见 [evidence/live-check-detail.json](evidence/live-check-detail.json)、[evidence/live-check.json](evidence/live-check.json)、完整发布日志 [evidence/release-run.log](evidence/release-run.log)。

> 该检查只查询版本与下载地址，不下载或安装任何应用。
> 公开仓库中的 [evidence/live-check-detail.json](evidence/live-check-detail.json) 已移除本机真实已安装软件的名称、版本、Winget 标识、注册表路径与安装位置，仅保留聚合统计、阈值与官网直连示例；完整本机明细只保留在被 `.gitignore` 忽略的本地 `artifacts/` 中，未上传。

## 3. WPF 界面验收（v1.2.0 隔离夹具 + 前台 CUA）

构建与重置：

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\build-ui-fixture.ps1 -ResetData
```

夹具使用 `UI_FIXTURE` 条件编译、独立数据目录 `%TEMP%\AppButlerUiFixture` 和普通权限入口，**不会进入 release 构建**。模拟 10 个应用、7 个初始可用更新、2 个已是最新、1 个无来源，并预置 4 条历史。`FixtureRunner` 已重写为与正式 `BatchUpdateRunner` 相同的固定工作协程并发调度、协作式暂停闸门、取消与未开始任务补记取消逻辑；更新/卸载执行仍为模拟，不修改真实软件。

### 3.1 v1.2.0 新增行为实测

1. **可更新列表卸载入口**：在“可更新”页每行可见红色垃圾桶“卸载”按钮；点击 Git 的“卸载”后，仍在可更新页即弹出全局确认层（Git / 当前版本 2.40.1 / 发布者 / 确认与取消按钮）；点击取消关闭确认层。确认层已从仅 AppsView 移到 MainWindow 全局层。[截图](screenshots/12-uninstall-confirm.png)
2. **默认并发 5**：重建数据后，可更新页全选 7 项并开始更新；进度横幅显示“并发 5 · 5 个进行中 · …”，总体进度“并发 5 · 已处理 0 / 7”；列表前 5 项同时显示下载/安装进度，后 2 项仍为未开始状态。[截图 04](screenshots/04-updates-selected.png)、[05](screenshots/05-updates-progress.png)
3. **暂停冻结下载**：在首轮 5 项仍在下载时点击“暂停”。横幅切换为“已暂停 · 下载停在当前进度，已启动的安装程序会先完成”，出现琥珀色提示行，按钮变“继续更新”；5 个任务进度条变琥珀色，状态文字显示“已暂停，等待继续…”与“已暂停”。等待 1.1 秒后再次读取（并截图），这些任务的下载字节与进度均未变化，确定下载被冻结。[截图 17](screenshots/17-batch-paused.png)
4. **跨选项卡与全局进度条**：暂停状态下点击左侧“更新记录”，页面成功切换（v1.1 的导航阻断已移除）；更新记录页顶部显示全局深绿进度条：状态、暂停提示、总进度、“继续更新”和“查看进度”，下方历史列表正常可交互。[截图 18](screenshots/18-batch-progress-other-tab.png)
5. **继续与运行中退出**：在“更新记录”页全局进度条点击“继续更新”，按钮立即变回“暂停”，横幅出现“并发 5 · …进行中”并继续处理；随后点击窗口关闭按钮：窗口不再拒绝退出，应用在数秒内关闭（CUA `getWindows()` 返回空）。检查夹具 `history.json`：本轮 7 项产生 5 条 `Success` 与 2 条 `Cancelled`（错误的取消任务错误为“批量更新已取消，任务尚未完成。”），加上预置 4 条后共 11 条；后续暂停后关闭测试得到本轮 2 条成功、5 条未开始取消（错误“批量更新已取消，任务尚未开始。”），预置失败记录保持。
6. **并发数可选 2–10 并持久化**：设置页新增“下载与安装并发”卡片，9 个选项“2 个 … 10 个”，默认选中“5 个 · 默认”，说明文字提示下载/安装共用槽位及安装程序无法安全暂停。选择“2 个”后检查 `%TEMP%\AppButlerUiFixture\settings.json`：`MaxParallelUpdates: 2`；返回可更新页显示“并发 2”；全选 7 项并开始后仅前 2 项同时下载/安装，横幅“并发 2 · 2 个进行中 · …”。该轮最终在 12.5 秒后结束为 6 项成功、1 项失败（企业报表助手模拟失败），状态与 Toast 正确。[截图 09a](screenshots/09a-settings-top.png)、[19](screenshots/19-concurrency-2.png)、[06](screenshots/06-updates-result.png)
7. **暂停中退出**：在并发 2 运行中点击“暂停”，此时 2 项已成功、5 项排队；直接点击窗口关闭，窗口正常关闭；`history.json` 记录本轮 2 条成功 + 5 条 `Cancelled`（尚未开始），共 11 条（含预置 4 条）。
8. **窗口关闭与托盘设置**：夹具设置“关闭窗口时最小化到托盘”默认关闭，上述关闭测试均走真正退出路径；开启托盘时关闭按钮仍隐藏到托盘（既有行为），托盘菜单“退出应用管家”调用同一 `CancelBatchForExit`/`ExitReady` 路径，但 WinForms NotifyIcon 菜单未纳入本轮 CUA 点击验证。

### 3.2 v1.1 功能回归与沿用截图

- 版本差距排序、排除/恢复、DeepSeek 设置区与真实 HTTP 静态页网页嗅探在 v1.1.0 轮次实测通过；v1.2.0 的夹具仍保留这些数据和页面并可正常访问。
- v1.2.0 重新拍摄：`01-dashboard`、`02-apps`、`04-updates-selected`、`05-updates-progress`、`06-updates-result`、`09a-settings-top`、`09-settings`、`12-uninstall-confirm`、`17-batch-paused`、`18-batch-progress-other-tab`、`19-concurrency-2`（侧边栏版本显示 v1.2.0）。
- 沿用 v1.1.0 截图（页面布局未变，侧边栏显示 v1.1.0）：`03-app-detail`、`07-history`、`08-history-failure-detail`、`10-dashboard-after`、`11-web-source`、`13-uninstall-progress`、`13b-uninstall-result`、`15-history-uninstall-detail`、`16-updates-excluded`；`00-permission-preflight` 为真实普通权限构建截图，不显示版本页脚。

> 截图中的更新/卸载记录、进度与时间为夹具模拟数据，日志/备注明确标注“UI 验收…未执行真实安装/卸载”。夹具以普通权限运行，设置页顶部显示橙色权限提醒；正式版经 UAC 授权后为绿色状态。

## 4. 发布产物

发布命令：

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\release.ps1
```

本次运行输出：`版本 1.2.0（build 3）`；测试 42 项通过；实时冒烟通过（含 VS Code SSL notice）；发布自包含单文件并编译 Inno 中文安装包；退出码 0。

| 产物 | 大小（字节） | SHA-256 |
|---|---:|---|
| `release/AppButler-Setup-1.2.0.exe` | 61,879,761 | `d8de57a8a5788dca336da7d8baa077622929fe023ec677ae08faba2aae4d4ca1` |
| `release/AppButler-1.2.0-portable.exe`（与 `dist/AppButler-1.2.0/win-x64/AppButler.exe` 相同） | 66,690,887 | `8ab4b353dc285d3958896167d22b75a983e7fd479762800067463851c09f0fe0` |
| `release/AppButler-Setup-1.1.0.exe`（保留） | 61,865,380 | `97b40936e4578f5edd6f19bc3d9345a72ecb5b63e053a08af9f8cbea5d403e2f` |
| `release/AppButler-Setup-1.0.0.exe`（保留） | 61,808,071 | `26b01de3e7e40e0d12199998cd1523473669e0e082097934176459f98c6cb382` |

验证：

- `release/latest.json`：`version=1.2.0`、`build=3`、`releaseDate=2026-12-26`；安装包/便携版字节数与 SHA-256 与实际文件重新计算一致。
- `release/release-history.json`：三项扁平数组，`1.0.0/build 1`、`1.1.0/build 2`、`1.2.0/build 3`（无嵌套对象）；`release/RELEASE_NOTES.md`、`release/SHA256SUMS.txt` 已刷新。
- 便携版 .NET 8 自包含单文件；`FileVersion=1.2.0.0`、`ProductName=应用管家`；`ProductVersion=1.2.0+<构建时 git 提交>`。
- `mt.exe` 从最终 EXE 提取清单：`requestedExecutionLevel level="asInvoker"`（`docs/evidence/release-manifest.xml`），DPI/长路径设置保留。
- 安装包内 `使用说明.txt` 为 v1.2.0 版本（8,980 字节，包含并发/暂停/退出章节）；安装包与便携版均未商业签名。

## 5. 安装、升级与卸载验收

自动化会话为非管理员，使用 Inno `/CURRENTUSER` + 自定义 `/DIR`（与默认管理员向导共用同一脚本；默认向导仍请求管理员并安装到 Program Files）。日志位于 `artifacts/upgrade-test-v12/` 等未纳入版本控制目录。

### 5.1 1.2.0 独立安装 / 重复安装 / 卸载

- 静默安装退出码 0；生成 `AppButler.exe`、`unins000.exe`、`使用说明.txt`（8,980 字节）、`LICENSE.txt`、`THIRD-PARTY-NOTICES.md`。
- 安装目录内 `AppButler.exe` SHA-256 = `8ab4b353…c09f0fe0`，与 1.2.0 便携版一致；`FileVersion=1.2.0.0`。
- 开始菜单与桌面快捷方式存在；`HKCU` 卸载项显示“应用管家 1.2.0”。
- 重复安装退出码 0；静默卸载退出码 0；安装目录、快捷方式、卸载项全部清除。
- 卸载前后用户数据目录 `%LOCALAPPDATA%\AppButler` 均为 171 个文件，`state.json` 与 `history.json` 哈希不变。

证据：[evidence/installer-acceptance.json](evidence/installer-acceptance.json)。

### 5.2 从 1.1.0 原地升级到 1.2.0

- 先静默安装 [1.1.0 安装包](https://github.com/eamonwu68/app-butler/releases/download/v1.1.0/AppButler-Setup-1.1.0.exe)：退出码 0，安装 EXE 哈希与 1.1.0 便携版一致。
- 在相同目录覆盖安装 [1.2.0 安装包](https://github.com/eamonwu68/app-butler/releases/download/v1.2.0/AppButler-Setup-1.2.0.exe)：退出码 0，安装 EXE 哈希与 1.2.0 便携版一致（`8ab4b353…c09f0fe0`），`FileVersion=1.2.0.0`，卸载项显示“应用管家 1.2.0”。
- 开始菜单/桌面快捷方式保留；新 `使用说明.txt` 存在且为 8,980 字节（含 v1.2 章节）；用户数据文件数升级前后均为 171。
- 运行 1.2.0 安装目录的 `unins000.exe /VERYSILENT`：退出码 0；安装目录、快捷方式、卸载项全部清除。

证据：[evidence/upgrade-1.2.0-acceptance.json](evidence/upgrade-1.2.0-acceptance.json)。  
更早的 1.0.0 → 1.1.0 验收记录继续保留：[evidence/upgrade-acceptance.json](evidence/upgrade-acceptance.json)。

### 5.3 未覆盖 / 限制

- **UAC 安全桌面点击**：无法在自动化会话点击“是/否”。已验证普通入口清单、权限说明页展示/退出以及测试夹具下完整 UI 行为；没有实际点击 UAC 完成提权后的正式版主界面验收，也没有实测注销登录触发开机任务。
- **最终安装副本的 UI 启动**：安装目录 1.2.0 EXE 的哈希、版本、嵌入清单、安装包哈希已验证；本轮 UI 自动化使用 v1.2.0 夹具（`UI_FIXTURE`），未再次启动真实安装副本巡检界面。
- **托盘退出点击**：未自动化点击 WinForms NotifyIcon 菜单；窗口关闭退出路径已实测，托盘退出复用相同 `CancelBatchForExit`/`ExitReady` 代码路径。
- **并发安装真实第三方软件**：并发 5/2 的真实调度用 Fake Winget 与 UI 夹具验证；未对真实应用以高并发执行升级/卸载（避免改动用户软件）。MSI/Winget 可能由 Windows 自身进一步串行化。
- **真实 DeepSeek 服务**：未使用真实 Key 请求云端；用本地 OpenAI 兼容测试服务器验证请求、鉴权、错误、解析和测试连接；模型质量/额度取决于用户账号。
- **网页嗅探**：只对静态 HTML 实测；不执行 JS，不处理 ZIP/MSIX/APK；第三方站点兼容性未大规模验证。
- **真实卸载器**：只通过 Fake 与夹具验证参数推导、Winget 优先级与回退；未在真实已安装应用上卸载。
- **发布版启动与 UAC**：最终 EXE 未在 CUA 中启动安装副本；普通权限构建已验证权限说明页，发布清单为 `asInvoker`，版本 1.2.0.0。
- **自更新**：未配置公网存储，`latest.json.downloadUrl=null`，未做自更新。
