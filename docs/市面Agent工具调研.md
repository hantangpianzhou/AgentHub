# 市面 Agent 工具调研（2026-12）

> 目的：盘点当前市面上的桌面 Agent 产品，对照 `CommonAgents.cs` 内置扫描表（11 项），给出第二批可加入 AgentHub 的候选清单。
> 口径：只列 **有 Windows 桌面客户端、可被 `SetParent` 嵌入** 的产品；纯网页 / CLI / IDE 插件 / 系统内置 / 开源网关单独归类。
> 调研时间：2026-12-28，信息来源为公开网页检索（厂商官网、下载页、官方文档、社区帖），进程名/路径未在本机实测的均已标注。

---

## 1. 结论先行

1. **2026 年是桌面 Agent 爆发年**：腾讯、阿里、字节、百度、网易、智谱、阶跃、MiniMax、月之暗面、讯飞、360 等密集发布桌面端产品；易观 2026-06 数据显示 17 款主流桌面 AI 原生办公智能体月访问量合计突破 6000 万，前九为：WorkBuddy、CodeBuddy、QClaw、TRAE、扣子、QoderWork、悟空、LobsterAI。
2. **AgentHub 现有 11 项覆盖主流但缺头部**：已有 WorkBuddy / CodeBuddy / QwenWork / TeleAgent / Trae CN / Cursor / Cherry Studio / Claude / 元宝 / 豆包 / Windsurf；**缺 QClaw、QoderWork CN、Kimi Work、LobsterAI、AutoClaw、阶跃 AI、纳米 Work、豆包工作（独立品牌）、MiniMax Code、DuMate、Loomy、Marvis** 等。
3. **加进扫描表的关键字段是 `ProcessName`**：`CommonAgents.Scan()` 的第 3 条路径是「运行中进程 → 主模块路径」，第 4 条是「开始菜单快捷方式 → 目标 exe」，只要 `ProcessName` / `ExeNames` / `DirNames` 对得上，精确路径写错也能扫到；反之进程名写错就完全扫不到。
4. **注意产品整合与停运风险**：QoderWork 官方已公告 2027-09-05 停运（建议迁移到 Qoder 桌面版）；QoderWork/悟空/MuleRun 被整合进「千问办公 QwenWork」；豆包工作与飞书团队整合；QClaw 业务并入 WorkBuddy 所在部门。扫描表需按季度复核。

---

## 2. 筛选标准：什么样的工具能被 AgentHub 嵌入

| 条件 | 说明 |
|---|---|
| 独立桌面客户端 | 必须是 exe 安装的 Electron / Win32 / .NET 应用 |
| 有顶层主窗口 | 能被 `EnumWindows` 枚举到、有标题、非 ToolWindow |
| 进程名稳定 | `ProcessName` 在多版本间基本不变，用于查窗口与判断运行状态 |
| 多开不冲突 | AgentHub 关闭只杀归属 PID，同名多实例不会误杀（FIX-02 已落地） |

不适用：纯网页（Manus 网页版、Devin、Coze 网页）、CLI（Codex CLI、OpenClaw CLI、Kimi Code CLI）、IDE 插件（Cline、通义灵码插件）、系统内置（Windows Copilot、WPS 灵犀嵌入版）。

---

## 3. 国内市场清单

| 产品 | 厂商 | 形态 | Windows | AgentHub 现状 | 建议 |
|---|---|---|---|---|---|
| WorkBuddy | 腾讯云 CodeBuddy 团队 | 桌面工作台 | ✅ | 已内置 `workbuddy` | 保持 |
| CodeBuddy | 腾讯云 | 桌面 IDE/Agent | ✅ | 已内置 `codebuddy` | 保持 |
| QClaw（小龙虾 AI） | 腾讯电脑管家（基于 OpenClaw） | 本地桌面 Agent，微信远程 | ✅ | ❌ 未收录 | **P0 新增** |
| Marvis | 腾讯应用宝（2026-05 发布） | 桌面 Agent，文件/应用管理 | ✅ | ❌ 未收录 | P1 新增 |
| 元宝 | 腾讯 | 桌面 AI 助手 | ✅ | 已内置 `yuanbao` | 保持 |
| QwenWork（千问办公，原 QoderWork/悟空/MuleRun 整合） | 阿里（钉钉统筹） | 桌面智能体 + 云端 + 企业协作 | ✅ | 已内置 `qwenwork` | 保持并关注版本更名 |
| QoderWork CN | 阿里 | 本地优先桌面工作助手 | ✅ | ❌ 未收录 | **P0 新增**（注：官方公告 2027-09-05 停运） |
| Qoder / Qoder CN | 阿里（原灵码） | AI 原生 IDE / 桌面版 | ✅ | ❌ 未收录 | 可选（IDE 形态，可嵌入） |
| QoderWake | 阿里 | 全天候 AI 员工（桌面/云端） | ✅ | ❌ 未收录 | 观察 |
| Kimi Work（Kimi 桌面端） | 月之暗面 | 桌面 Agent（Work/Chat 模式） | ✅ | ❌ 未收录 | **P0 新增** |
| Kimi Code 桌面端 | 月之暗面 | 代码 Agent 桌面端 | ✅ | ❌ 未收录 | P1 新增（与 Kimi 同进程名则合并） |
| 豆包 / 豆包专业版 | 字节跳动 | 桌面 AI 助手 | ✅ | 已内置 `doubao` | 保持 |
| 豆包工作 | 字节跳动（豆包+飞书整合） | 办公 Agent（桌面/网页/飞书） | ✅ | ❌ 未收录 | 观察（可能复用豆包进程） |
| TRAE CN | 字节跳动 | AI IDE | ✅ | 已内置 `trae` | 保持 |
| TRAE Work | 字节跳动（TRAE SOLO 升级） | AI 原生工作台（Work/Code/Design） | ✅ | ❌ 未收录 | P1 新增（可能复用 Trae 进程） |
| 扣子 Coze | 字节跳动 | Agent 搭建平台（偏网页） | 网页为主 | ❌ | 不适配（非桌面主形态） |
| 飞书 aily | 字节跳动 | 办公智能体（嵌入飞书） | 飞书内 | ❌ | 不适配（不是独立 Agent 窗口） |
| LobsterAI（有道龙虾） | 网易有道（MIT 开源） | 桌面办公 Agent，IM 远程 | ✅ | ❌ 未收录 | **P0 新增** |
| AutoClaw（澳龙） | 智谱 AI | 本地桌面 Agent（Windows/macOS/Linux） | ✅ | ❌ 未收录 | **P0 新增** |
| ZCode | 智谱 AI | 代码 Agent 桌面端 | ✅ | ❌ 未收录 | P1 新增 |
| 阶跃 AI 桌面版（StepClaw） | 阶跃星辰 | 桌面常驻 Agent + 悬浮球 | ✅ | ❌ 未收录 | **P0 新增** |
| MiniMax Code / Mavis | MiniMax | 多智能体协作桌面 Agent | ✅ | ❌ 未收录 | P1 新增 |
| DuMate 搭子 | 百度智能云 | 桌面执行智能体 | ✅ | ❌ 未收录 | P1 新增 |
| 纳米 Work | 360 | AI 办公平台桌面端 | ✅ | ❌ 未收录 | P1 新增 |
| Loomy | 科大讯飞（AstronClaw） | 桌面 AI 助理 | ✅ | ❌ 未收录 | P1 新增 |
| 牛马 AI | 独立团队 | 本地优先离线 AI 工作站 | ✅ | ❌ | P2 可选 |
| Alice | 洛小山 | 人格化陪伴型桌面 Agent | ✅ | ❌ | P2 可选 |
| WPS 灵犀 / WPS Comate | 金山办公 | 嵌入 WPS 的办公智能体 | WPS 内 | ❌ | 不适配（嵌入宿主软件） |
| JVS Claw 龙虾 AI | 阿里云 | SaaS 云电脑 Agent | 网页/云端 | ❌ | 不适配 |
| CoPaw / QwenPaw | 阿里通义 AgentScope | 开源个人 AI 助手工作台 | 可本地部署 | ❌ | 观察（形态偏服务/IM 接入） |
| 智谱清言 / 通义 / 文心 | 各家模型厂 | 桌面聊天客户端 | ✅ | ❌（Cherry Studio 已覆盖聚合场景） | P2 可选 |

---

## 4. 海外市场清单

| 产品 | 厂商 | 形态 | Windows | AgentHub 现状 | 建议 |
|---|---|---|---|---|---|
| Claude / Claude Cowork | Anthropic | 桌面 AI 同事 | ✅ | 已内置 `claude` | 保持 |
| ChatGPT / ChatGPT Work | OpenAI | 桌面应用（Chat/Work/Codex 入口） | ✅ | ❌ 未收录 | **P0 新增**（进程名 `ChatGPT`，需实测） |
| Codex | OpenAI | 桌面/CLI/云端代码 Agent | ✅ 桌面 | ❌ 未收录 | P1（若与 ChatGPT 同进程则合并） |
| Cursor | Anysphere | AI IDE | ✅ | 已内置 `cursor` | 保持 |
| Windsurf | Windsurf（原 Codeium） | AI IDE | ✅ | 已内置 `windsurf` | 保持 |
| Cherry Studio | 独立开源 | 多模型聊天/Agent 客户端 | ✅ | 已内置 `cherry` | 保持 |
| Manus Studio（原 Manus Desktop） | Manus | 桌面 Agent | ✅ | ❌ 未收录 | P1 新增 |
| Google Antigravity 2.0 | Google | 开发型桌面 Agent | ✅ | ❌ 未收录 | P1 新增 |
| Microsoft Copilot | 微软 | 系统/Office 内置 | 系统内 | ❌ | 不适配（无独立主窗） |
| OpenClaw | 开源（MIT） | 自托管 Agent 网关（CLI/WSL2/Hub） | 有 CLI/Hub | ❌ | 不适配（非 GUI 嵌入对象） |
| Cline / OpenHands / AutoGen | 开源 | IDE 插件 / 开发框架 | — | ❌ | 不适配 |
| Devin | Cognition | 云端软件 Agent | 网页 | ❌ | 不适配 |

---

## 5. 现有内置扫描表（`CommonAgents.cs:18-53`，11 项）

| Key | Title | ProcessName | 备注 |
|---|---|---|---|
| `workbuddy` | WorkBuddy | `WorkBuddy-app` | 本机已装 |
| `qwenwork` | QwenWork | `QwenWorkCN` | 本机已装（Launcher.exe 启动） |
| `teleagent` | TeleAgent | `TeleAgent` | 本机已装 |
| `trae` | Trae CN | `Trae CN` | 本机已装 |
| `codebuddy` | CodeBuddy | `CodeBuddy` | — |
| `cursor` | Cursor | `Cursor` | — |
| `cherry` | Cherry Studio | `Cherry Studio` | — |
| `claude` | Claude | `Claude` | — |
| `yuanbao` | 元宝 | `Yuanbao` | — |
| `doubao` | 豆包 | `Doubao` | — |
| `windsurf` | Windsurf | `Windsurf` | — |

本机实测（2026-12-28 扫描 `%LOCALAPPDATA%\Programs`、`Program Files`、`Program Files (x86)`）：仅命中 WorkBuddy、QwenWorkCN、Trae CN、TeleAgent 四个目录，与内置表一致。

---

## 6. 第二批建议新增（按优先级）

### P0（头部产品 / 装机率高，建议优先加）

| Key | Title | ProcessName（待实测） | 路径/目录/Exe 候选 | 依据 |
|---|---|---|---|---|
| `qclaw` | QClaw | `QClaw` | 目录 `QClaw`；`QClaw.exe`；安装到 `Program Files\QClaw` 或用户指定目录 | 安装教程示例 `E:\Program Files\QClaw\resources\...`；官网 `qclaw.qq.com` |
| `qoderwork` | QoderWork CN | `QoderWork CN` | `%LOCALAPPDATA%\Programs\QoderWork CN\QoderWork CN.exe`、`%ProgramFiles%\QoderWork CN\QoderWork CN.exe` | 官方安装文档：用户版装 `%LOCALAPPDATA%`，系统版装 `Program Files`；论坛同系列进程名 `Qoder CN.exe` |
| `kimi` | Kimi Work | `Kimi` | `%LOCALAPPDATA%\Programs\Kimi\Kimi.exe`；目录 `Kimi`、`kimi-desktop` | 卸载指南 `Get-Process Kimi`、`%LOCALAPPDATA%\Programs\Kimi`；换肤工具提到 `kimi-desktop\Kimi.exe` |
| `lobsterai` | LobsterAI | `LobsterAI` | `%LOCALAPPDATA%\Programs\LobsterAI\LobsterAI.exe` | 安装实测默认目录 `...\AppData\Local\Programs\LobsterAI`（2026.10.16 安装包） |
| `autoclaw` | AutoClaw | `AutoClaw` | 目录 `AutoClaw`；`AutoClaw.exe` | 官方下载页：安装版写入 `%APPDATA%`，另有便携版 |
| `jueyue` | 阶跃 AI | 待实测（可能 `StepClaw`/`Jueyue`） | 待实测 | 阶跃 AI 桌面版 / StepClaw |
| `chatgpt` | ChatGPT | `ChatGPT`（待实测） | `%LOCALAPPDATA%\Programs\ChatGPT\ChatGPT.exe` 或 `%LOCALAPPDATA%\Programs\OpenAI\...` | 新版 ChatGPT 桌面应用已提供 Work/Codex |
| `doubao-work` | 豆包工作 | 待实测（可能沿用 `Doubao`） | 待实测 | 豆包工作为独立品牌，若同进程则只加 Title 别名不加新项 |

### P1（有 Windows 桌面端，增量覆盖）

| Key | Title | 说明 |
|---|---|---|
| `trae-work` | TRAE Work | 若与 `Trae CN.exe` 同进程则并入 `trae`，改标题即可 |
| `zcode` | ZCode | 智谱代码 Agent 桌面端 |
| `marvis` | Marvis | 腾讯应用宝桌面 Agent |
| `minimax` | MiniMax Code | MiniMax 桌面 Agent（Mavis / MiniMax Code） |
| `dumate` | DuMate 搭子 | 百度智能云桌面执行智能体 |
| `nanowork` | 纳米 Work | 360 AI 办公平台桌面端 |
| `loomy` | Loomy | 讯飞桌面 AI 助理 |
| `manus` | Manus Studio | 海外桌面 Agent |
| `antigravity` | Google Antigravity | 海外开发型桌面 Agent |
| `kimi-code` | Kimi Code | 若与 Kimi 桌面端同进程则并入 `kimi` |

### 不建议纳入

| 产品 | 原因 |
|---|---|
| 扣子 Coze / CoPaw / JVS Claw / OpenClaw | 非独立 GUI 主窗（网页 / SaaS / CLI / 网关） |
| WPS 灵犀 / 豆包工作（若嵌飞书）/ Microsoft Copilot | 嵌入宿主软件或系统层，无独立可嵌入主窗 |
| Cline / OpenHands / AutoGen / Devin | IDE 插件 / 开发框架 / 云端服务 |
| 牛马 AI / Alice | 小众，优先级低，可按用户要求再加 |

---

## 7. 落地方式与验证

1. 在 `CommonAgents.cs` 的 `Catalog` 追加 `CommonAgentSpec`：`Key / Title / ProcessName / Accent / Paths / DirNames / ExeNames`。
2. 精确路径不确定时把 `Paths` 留空或填最可信一条，依赖扫描第 3、4 条（运行中进程 + 开始菜单快捷方式）兜底；`DirNames` 放安装目录名，`ExeNames` 放 exe 文件名。
3. **进程名不能猜**：需在实机安装后跑一次「扫描 → 添加 → 打开」，或从任务管理器读取正在运行的进程名反推；`ProcessName` 错则该产品永远扫不到。
4. 回归点：`AddAgentPanel` 扫描结果是否出现新卡片、`已在列表` 禁用是否正常、添加后写入 `agents.json` 是否成功、启动后能否接管。

---

## 8. 风险与后续观察

| 项 | 说明 |
|---|---|
| 产品整合 | QoderWork/悟空/MuleRun → 千问办公 QwenWork；豆包工作与飞书团队整合；QClaw 业务并入 WorkBuddy 所在部门 |
| 停运 | QoderWork 官方公告 2027-09-05 停止运营，长期需评估迁移至 Qoder 桌面版 |
| 进程名漂移 | Electron 应用升级可能改 exe 名（如 Kimi 存在 `Kimi` 与 `kimi-desktop` 两种目录名），`DirNames`/`ExeNames` 可多值兼容 |
| 同名多实例 | 依赖 FIX-02 的归属 PID 语义，不要回退到按进程名全杀 |

---

*调研结束。候选清单只做调研结论，未修改任何源码；确认要纳入哪些后，再按 `CommonAgents.cs` 规范补 `CommonAgentSpec` 并实测进程名。*

---

## 9. 落地记录（2026-12-28）

> 按「把这些都放到内置的扫描中」将候选桌面端全部写入 `CommonAgents.cs`，从 11 项扩到 37 项。

| 变更 | 说明 |
|---|---|
| 目录扩充 | 新增 QClaw、Marvis、QoderWork CN、Qoder、QoderWake、Kimi、Kimi Code、豆包工作、TRAE Work、LobsterAI、AutoClaw、ZCode、阶跃 AI、MiniMax Code、DuMate 搭子、纳米 Work、Loomy、牛马 AI、Alice、智谱清言、通义、文心、ChatGPT、Codex、Manus、Google Antigravity 共 26 项 |
| 匹配模型 | `CommonAgentSpec` 字段由 `DirNames + ExeNames` 合并为 `Aliases`，归一化（小写、去空格/连字符/点/下划线）后统一匹配目录名、exe 名、进程名、快捷方式目标；安装目录扫描改为一次枚举后按别名匹配，匹配目录内优先取同名 exe、否则取首个非辅助 exe（排除 uninstall/updater/repair/crash/helper/setup/squirrel） |
| 进程名推导 | 新条目 `ProcessName` 留空，由扫描到的 exe 文件名推导；运行中的同名进程命中时优先采用真实进程名；原有 11 项显式 `ProcessName` 保持不变（WorkBuddy-app / QwenWorkCN） |
| 扫描根 | 新增 `%LOCALAPPDATA%` 一级目录作为安装根（覆盖 `AnthropicClaude` 一类直接装在 LocalAppData 下的应用） |
| 未纳入 | 按调研 §6「不建议纳入」：Coze、CoPaw、JVS Claw、OpenClaw、WPS 灵犀、Microsoft Copilot、Cline、OpenHands、AutoGen、Devin |

**验证**：`dotnet build -c Release` 0 警告 0 错误；独立扫描程序实测命中 5 项（WorkBuddy / QwenWork / TeleAgent / Trae CN 已安装 + 元宝 快捷方式），无新增误报；扫描耗时约 3.5s（其中运行中进程枚举 1.7s、快捷方式 COM 解析 1.5s，37 项别名匹配仅约 0.2s，与扩充前同一量级）。

**说明**：新条目的精确路径/别名均为按官方下载页与社区实测资料给出的候选，未在本机安装的新品进程名由 exe 推导；若某产品实际进程名与 exe 名不一致（类似 WorkBuddy-app），需在实机安装后实测补充显式 `ProcessName`。
