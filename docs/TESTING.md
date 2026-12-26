# 验收与测试记录

版本：**AppButler / 应用管家 1.1.0（build 2）**  
日期：2026-12-26  
环境：Windows 10.0.26100 x64 桌面会话；本地测试会话为普通用户（非提升）；屏幕 2560×1440 @96 DPI；Winget v1.30.320；.NET SDK 8.0.428；Inno Setup 6.7.4。

> 证据文件位于 [docs/evidence/](evidence/)。真实更新/卸载链路的“下载/执行/回退”在隔离测试夹具中验证；没有对真实已安装软件执行升级或卸载。

## 1. 自动化测试（35 项）

命令：

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\test.ps1
```

结果：**35 通过 / 0 失败**，完整结果见 [evidence/test-results.json](evidence/test-results.json)。

### 1.1 原有回归（21 项）

- **版本**：VersionComparer 真实版本号、SemVer 预发布、前导 v、末尾 0 段等价、自然排序回退。
- **匹配**：TextNormalizer 归一化；WingetTableParser 中英文/缺失列/含双空格/跳过 MSIX；WingetMatcher 同名版本区分与自定义工具不误匹配。
- **Winget 清单与方案**：ManifestParser 全局/安装器级 switches、MSI/WiX、exe 自定义参数、嵌套列表；PlanBuilder 跳过无静默参数 exe、MSIX、仅 arm64。
- **持久化**：SettingsStore、HistoryStore、StateStore 往返与重载。
- **检查合并**：官网/Winget 同版本时官网优先；Winget 独有更新；已最新；无来源；官网失败不遮蔽 Winget；Winget 不可用时官网直连仍工作；本地 HTTP 清单解析、404 回退与官方方案保持。
- **下载**：本地 loopback HTTP 进度、SHA-256、校验失败、404、缓存复用、失败无 `.part` 残留。
- **真实更新流程**：单文件 FakeInstaller 经真实 HTTP 下载 → 强制 SHA-256 → 带空格参数静默启动 → 版本标记落盘 → 清理安装包 → 历史与完整日志；摘要错误中止且不执行安装器；Winget 回退成功/失败入历史；无管理员/测试覆盖时拒绝静默安装。
- **本机扫描与图标**：扫描真实注册表应用（含 Git、ID 唯一、过滤更新条目）；IconService 提取并缓存真实 PNG。
- **SettingsStore 基础**：默认值、保存/读取、非法间隔回退。

### 1.2 v1.1.0 新增（14 项）

| 用例 | 覆盖点 |
|---|---|
| VersionGap 排序 | 1.0→3.0（主版本 2）、1.2→1.5.2（次版本 3/修订 2）、2.0→2.0.3（修订 3）、2.0→2.0.0.5（构建 5）、无法解析版本排最后；标签文案 |
| AppIdentity 排除键 | 同名不同版本/不同注册表 ID 得到相同排除键；发布者不同则键不同 |
| SecretProtector | DPAPI 加密后可解密；密文不含明文；非法/空输入安全返回空 |
| CustomSourceRegistry | Upsert 覆盖、读取、删除与重新加载后的持久化 |
| SettingsStore v1.1 | 排除列表、AI 开关、Base URL、模型、DPAPI Key 持久化且文件不含明文 Key |
| DeepSeekClient | 本地兼容服务器校验 POST、Bearer、model、response_format=json_object；解析带 Markdown 围栏的 JSON；字符串置信度转 double；401 错误不泄露 Key；TestConnection；Base URL 默认与 `/v1` 端点拼接 |
| WebPageSniffer 规则解析 | 过滤 2.4.0 旧版、x86、portable、arm64；选中 2.5.0 x64；规则置信度 ≥0.8；写回 source 字段 |
| WebPageSniffer + DeepSeek | AI 返回页面真实链接（Full installer）时采用 AI 结果、SHA 与 installerType；AI 返回页面不存在的 `evil.example/fake.exe` 时拒绝整条 AI 结果并回退“规则解析” |
| UpdateCheckService 网页源 | 绑定本地官网页面后应用变为 Available / CustomWeb，方案 InferInstallerType + AllowSignatureFallback；已安装等于页面版本时变 UpToDate；页面 404 时保持 Unknown 并记录错误到应用与注册表 |
| SilentUninstallCommandBuilder | MSI `/I{GUID}` → `/X{GUID}` + `/qn /norestart`；QuietUninstallString 原样优先；Inno `unins000.exe` → `/VERYSILENT`；NSIS `uninst.exe` → `/S`；已有 `/S` 不重复；无命令返回 null |
| AppUninstallService 成功路径 | Winget 优先并记录 `Operation=Uninstall`、退出码 0、来源 Winget；Winget 退出码 5 时回退到 FakeInstaller QuietUninstallString，实际删除标记文件，成功入历史且标注回退 |
| AppUninstallService 失败路径 | 非零退出码 7 失败并记录错误/退出码；无卸载命令失败入历史；历史文件可重新加载 |
| 安装包类型与签名 | `.msi`→msi；含 “Inno Setup” 的 stub→inno；含 “Nullsoft.NSIS” 的 stub→nullsoft；未知→unknown；inno 默认参数；未签名 FakeInstaller 被 WinVerifyTrust 拒绝；Git for Windows 的 `git.exe`（嵌入式签名）通过并取得签名者 |
| 网页源无摘要未签名 | 自定义网页源计划（SHA 为空、AllowSignatureFallback=true）下载未签名 FakeInstaller 后，在安装前因数字签名失败中止；不执行安装器；日志含 `computed; no expected checksum`；历史记失败 |

FakeInstaller 是测试专用、自包含单文件可执行程序；支持写入版本标记、写日志、删除指定标记文件（模拟静默卸载）与返回指定退出码，不修改真实软件。

## 2. 实时更新源冒烟

命令：

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\test.ps1 -Live
```

结果（release 脚本内执行）：

- 扫描本机 **226** 个 Win32 应用；Winget **v1.30.320 已就绪**。
- 可更新 **62**，已是最新 **34**，暂无更新源 **130**；约 **3.1 秒**。
- 官网直连命中：
  - Git `2.40.1 → 2.56.1.2`，来自 `git-for-windows/git` 官方 GitHub Release（带资产 SHA-256）。
  - Microsoft Visual Studio Code (User) `1.150.0 → 1.151.1`，来自 VS Code 官方更新接口（带 SHA-256）。
- 其余 60 个可更新应用来自 Winget 官方清单。
- 明细见 [evidence/live-check-detail.json](evidence/live-check-detail.json)、[evidence/live-check.json](evidence/live-check.json)。

> 该检查只查询版本与下载地址，不下载或安装任何应用。

## 3. WPF 界面验收（隔离夹具 + 本地 HTTP 官网测试页）

构建与重置：

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\build-ui-fixture.ps1 -ResetData
```

夹具使用 `UI_FIXTURE` 条件编译、独立数据目录 `%TEMP%\AppButlerUiFixture` 和普通权限入口，**不会进入 release 构建**。模拟 10 个应用、7 个初始可用更新、2 个已是最新、1 个无来源，并预置 4 条历史；更新/卸载的执行步骤为模拟，但自定义官网源使用**真实 WebPageSniffer + 本地 HTTP 页面**。

实测步骤与结果：

1. **概览**：10 应用 / 7 可更新 / 2 最新 / 1 无来源；待处理更新顺序 Git（主版本差 1）→ 百度网盘（次版本差 8）→ 网易云音乐 → VS Code，符合版本差距排序；侧边栏徽标 7、版本 v1.1.0。
2. **我的应用**：10 行显示每行垃圾桶卸载按钮，顶部筛选为“全部 10 / 可更新 7 / 已是最新 2 / 暂无来源 1 / 已忽略 0”；应用按版本差距→名称排序。
3. **应用详情（无来源应用“某公司内部工具”）**：抽屉展示“官网地址与网页嗅探”卡片、Bing 按钮、官网输入框、“嗅探并保存”和说明；没有更新源时状态为“暂无更新源 / 未覆盖”。
4. **网页嗅探 UI**：启动本地 HTTP 测试页（标题 + “最新版本：1.2.0” + x64 下载链接），在抽屉输入地址并点击“嗅探并保存”。应用状态变为“可更新 / 网页嗅探”，版本 `1.0.0 → 1.2.0`，侧边栏徽标 7→8，可更新列表出现“某公司内部工具 网页嗅探 · 127.0.0.1”；状态栏显示“已识别 1.2.0（规则解析，置信度 86%）”，随后多次检查仍持续识别该页面。[截图](screenshots/11-web-source.png)
5. **静默卸载 UI**：对“系统工具集”点击行内垃圾桶 → 出现确认层（应用、版本、说明）[截图](screenshots/12-uninstall-confirm.png) → 点击“确认静默卸载” → 确认按钮变“正在静默卸载…”且取消/确认禁用，状态文字更新为“正在调用 winget 或应用自带卸载程序…”[截图](screenshots/13-uninstall-progress.png) → 完成后应用由 10→9、已是最新 2→1、Toast“已静默卸载「系统工具集」。”[截图](screenshots/13b-uninstall-result.png)。
6. **更新 UI**：可更新列表 8 项（含网页源应用），行内显示差距标签与“排除”；勾选 Git 与“企业报表助手”后按钮为“更新所选（2）” → 点击后逐项显示下载 MB/百分比进度与整体进度 → 1 项成功（Git 消失、徽标 8→7）、1 项失败（企业报表助手保留），摘要条与 Toast 告知结果。[截图](screenshots/04-updates-selected.png)、[05](screenshots/05-updates-progress.png)、[06](screenshots/06-updates-result.png)
7. **历史 UI**：共 7 条（预置 4 + 更新 2 + 卸载 1），包含“卸载成功”行（垃圾桶图标、卸载前 1.0.0、静默卸载器、1.4 秒）；点击卸载记录显示“卸载记录详情 / 卸载前版本 3.1.0 / 操作结果 已卸载 / 执行方式 / 操作日志”，下载地址与 SHA 行隐藏；点击更新失败记录显示失败原因与退出码 3。[截图](screenshots/07-history.png)、[08](screenshots/08-history-failure-detail.png)、[15](screenshots/15-history-uninstall-detail.png)
8. **排除与恢复**：在可更新列表对“微信”点击“排除”→ 微信从列表消失，徽标 7→6，Toast 告知可在设置恢复；进入设置滚动到“智能网页嗅探（DeepSeek）”与“已忽略的更新”，显示微信 3.9.2.23 → 3.9.12.57 与“恢复”；点击恢复后徽标 6→7、忽略列表 1→0 并显示空说明。[截图](screenshots/16-updates-excluded.png)、[09-settings](screenshots/09-settings.png)
9. **设置页 AI 区域**：Base URL 默认 `https://api.deepseek.com`、模型默认 `deepseek-chat`、密码框、Key 提示、清除按钮、状态文字与“保存并测试连接”均正确显示；默认未启用且无 Key 时仅规则解析。[截图](screenshots/09-settings.png)
10. **启动前权限引导**：以普通权限启动真实非夹具构建，先显示专属 `PreflightWindow`：品牌头图、“先完成一次授权…”、“静默安装更新 / 静默卸载应用 / 受控的系统写入”三项说明、隐私承诺、退出与“以管理员身份启动”按钮；未进入主界面。点击“退出”正常关闭。[截图](screenshots/00-permission-preflight.png)
11. **窗口**：v1.0.0 验证的自定义工作区最大化/还原路径在 v1.1.0 保留；夹具窗口 1280×826 显示全部新增区域无溢出，设置页可正常滚动，所有抽屉/浮层在 1280 宽度下布局正确。

> 截图中的更新/卸载记录和进度为夹具模拟数据，日志/备注明确标注“UI 验收模拟…未执行真实安装/卸载”。夹具以普通权限运行，设置页顶部显示橙色权限提醒；正式版经权限引导并 UAC 授权后为绿色状态。权限引导页截图来自普通权限真实构建（非夹具），发布版嵌入清单已检查为 `asInvoker`。

## 4. 发布产物

发布命令：

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\release.ps1
```

| 产物 | 大小（字节） | SHA-256 |
|---|---:|---|
| `release/AppButler-Setup-1.1.0.exe` | 61,865,380 | `97b40936e4578f5edd6f19bc3d9345a72ecb5b63e053a08af9f8cbea5d403e2f` |
| `release/AppButler-1.1.0-portable.exe`（与 `dist/AppButler-1.1.0/win-x64/AppButler.exe` 相同） | 66,684,751 | `9597168255c2943085fb493455204c5f1a51d35f174c0c8d6d8af0730299ba35` |
| `release/AppButler-Setup-1.0.0.exe`（保留的上一版本） | 61,808,071 | `26b01de3e7e40e0d12199998cd1523473669e0e082097934176459f98c6cb382` |
| `release/AppButler-1.0.0-portable.exe`（保留的上一版本） | 66,644,810 | `104c1fb803c5b1f74ba869183e9fc5e8e2618fd853c249c31937686163917af4` |

验证：

- 安装包由 Inno Setup 6.7.4 编译，使用官方简体中文语言文件与项目品牌位图；包含主程序、新版 `使用说明.txt`（6,376 字节）、MIT 许可、第三方声明。
- 便携版为 .NET 8 自包含单文件；`FileVersion=1.1.0.0`、`ProductVersion=1.1.0+<git commit>`、`ProductName=应用管家`。
- 用 Windows SDK `mt.exe` 从最终 EXE 提取清单：`requestedExecutionLevel level="asInvoker"`、`PerMonitorV2` DPI；管理员权限由启动后的 `PreflightWindow` 通过 UAC 重新启动获得，而不是依赖静态清单。
- 安装包与便携版均为 `NotSigned`（无商业代码签名）；README/使用说明已说明 SmartScreen 影响与哈希核对方式。
- 证据：[evidence/release-manifest.xml](evidence/release-manifest.xml)、[release/latest.json](../release/latest.json)、[release/release-history.json](../release/release-history.json)。

## 5. 安装、升级与卸载验收

自动化会话为非管理员，因此使用 Inno 的 `/CURRENTUSER` + 自定义 `/DIR`（与生产默认的管理员模式共用同一 Inno 脚本；默认向导仍请求管理员并将程序安装到 Program Files，也允许选择仅当前用户）。日志位于 `artifacts/`（未纳入版本控制），摘要见证据 JSON。

### 5.1 1.1.0 独立安装 / 重复安装 / 卸载

1. 静默安装退出码 0；生成 `AppButler.exe`、`unins000.exe`、`使用说明.txt`（6,376 字节）、`LICENSE.txt`、`THIRD-PARTY-NOTICES.md`。
2. 安装目录内 `AppButler.exe` 的 SHA-256 与最终发布版完全一致；`FileVersion=1.1.0.0`。
3. 开始菜单与桌面快捷方式指向安装的 EXE；`HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall` 生成“应用管家 1.1.0”卸载项。
4. 重复安装退出码 0；随后静默卸载退出码 0；安装目录、快捷方式与卸载项全部清除。
5. 卸载前后用户数据目录 `%LOCALAPPDATA%\AppButler` 均为 158 个文件，`state.json` 与 `history.json` 哈希不变。

证据：[evidence/installer-acceptance.json](evidence/installer-acceptance.json)。

### 5.2 从 1.0.0 原地升级到 1.1.0

1. 先安装保留的 [1.0.0 安装包](../release/AppButler-Setup-1.0.0.exe)：退出码 0，安装 EXE 哈希为 `104c1fb8…0917af4`（与 1.0.0 便携版一致）。
2. 在相同目录覆盖安装 [1.1.0 安装包](../release/AppButler-Setup-1.1.0.exe)：退出码 0，EXE 哈希变为 `95971682…99ba35`（与 1.1.0 便携版一致），`FileVersion=1.1.0.0`，卸载项版本变为 1.1.0。
3. 开始菜单/桌面快捷方式保留并指向同一安装目录；用户数据文件数在升级前后均为 158。
4. 运行 1.1.0 安装目录中的 `unins000.exe /VERYSILENT`：退出码 0；安装目录、快捷方式与卸载项清除干净。

证据：[evidence/upgrade-acceptance.json](evidence/upgrade-acceptance.json)。

### 5.3 未覆盖 / 限制

- **UAC 安全桌面点击**：真实自动化会话无法点击 UAC 的“是/否”。已验证普通入口清单、权限引导页展示与退出以及提权后的同一套 UI/业务在测试夹具中运行；没有完成真实点击“以管理员身份启动”后由 UAC 提权进入主界面的端到端人工验收，也没有实测注销登录触发开机任务。
- **最终安装副本的 UI 启动**：安装目录中 1.1.0 EXE 的哈希、版本、嵌入清单与安装包哈希已核对；CUA 对新安装路径的应用授权请求超时，因此未单独启动该安装副本做 UI 巡检；用同源码普通权限构建验证了权限引导页。
- **未对真实已安装应用执行更新或卸载**（避免擅自改动/删除用户软件）。真实 HTTP 下载、SHA-256、静默执行、Winget 回退与失败路径由 35 项测试中的 Fake 夹具验证；真实 Winget 升级/卸载命令本身未执行。
- **DeepSeek 线上接口**：未使用真实 API Key 请求 DeepSeek 云端；用本地 OpenAI 兼容服务器验证请求/响应/错误/测试连接；实际模型质量、限流与额度取决于用户 Key。
- **网页嗅探**：只对本地静态 HTML 页面实测成功提取；未对真实第三方官网做大规模兼容性验证，也没有执行 JavaScript 的能力；AI 真实调用对 JS 渲染页面帮助有限。
- **真实卸载器**：只通过 `FakeInstaller` 验证了 QuietUninstallString 回退执行与 Winget Fake；MSI/Inno/NSIS 参数推导通过单元测试验证，未在真实第三方软件上逐个验收。
- **签名**：未购买/配置商业代码签名证书；Authenticode 正向验证使用本机已签名的 Git for Windows 可执行文件，未对正版签名安装器的完整网页源安装流程做端到端实测；未签名拦截路径已实测。
- **自更新**：未配置公网存储，`downloadUrl=null`，未做自更新测试。
