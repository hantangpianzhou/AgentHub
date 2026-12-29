# AgentHub

<img src="assets/agenthub-app.svg" width="76" align="right" alt="AgentHub logo">

一个 Windows 窗口，用标签页管理多个 AI Agent 桌面客户端：WorkBuddy、QwenWork、Trae CN、Kimi、Claude、ChatGPT 等 37 款常见客户端，以及任何你自己加的 Electron/Win32 程序。

不修改目标程序、不共享登录态、不注入代码 —— 只是用 Win32 `SetParent` 把它们的真实窗口挂进标签页。

![预览](docs/preview.png)

## 特性

- **真窗口嵌入**：嵌入的是原生窗口，不是截图、不是 WebView 壳，键盘鼠标全部照常。
- **标签式切换**：`Ctrl+Alt+1~4` 全局热键，焦点在被嵌入的窗口里也能切。
- **状态灯**：常亮绿=已接管，呼吸绿=进程在跑但没接管，黄=启动中，红=失败，灰=没开。
- **打开 / 关闭**：直接拉起或结束对应 Agent 的进程。
- **多选分屏**：2 个左右分屏、3~4 个 2×2，同屏对照。
- **主题与高 DPI**：跟随 Windows 明暗主题自动切换（也可用环境变量 `AGENTHUB_THEME=dark` / `light` 临时覆盖），标题栏、侧栏、菜单、状态条与对话框同步配色；侧栏图标、滚动条等按当前显示器 DPI 缩放。
- **自动让出空间**：左侧 68px 固定宽度图标侧栏承载标签列表，底部固定「+」按钮，其余全是 Agent 的工作区；标签多到放不下时右侧出现 4px 细滚动条（可拖拽，也支持滚轮），侧栏不再自动加宽挤占工作区。按住图标上下拖拽可调整标签顺序并自动保存到 `agents.json`（靠近上下边缘自动滚动，保存失败会回滚顺序）；悬停图标时自身放大并联动相邻图标微放大（相邻 1.06、隔一个 1.03）。
- **托盘常驻 + 开机自启**：关闭或最小化窗口默认只收进托盘，不退出、不脱离已嵌入的 Agent；托盘菜单可显示/退出/打开配置目录。开机自启默认关闭，可在「添加 Agent」面板底部勾选或托盘右键开启（登录后在托盘静默运行，不弹窗、不自动拉起 Agent）；单实例，重复双击只会唤起已有窗口。
- **状态恢复**：自动记住上次选中的标签、分屏组合与窗口位置/大小，下次启动恢复。
- **可配置 + 内置扫描**：`agents.json` 里增删标签，不用改代码；默认空白区直接内嵌「添加 Agent」表单，自动扫描本机常见 Agent（内置 37 个桌面 Agent：WorkBuddy / QClaw / QwenWork / QoderWork CN / Qoder / Trae CN / TRAE Work / CodeBuddy / Kimi / Kimi Code / 豆包 / 豆包工作 / LobsterAI / AutoClaw / ZCode / 阶跃 AI / MiniMax Code / DuMate / 纳米 Work / Loomy / 元宝 / 智谱清言 / 通义 / 文心 / Marvis / 牛马 AI / Alice / Cursor / Cherry Studio / Claude / ChatGPT / Codex / Manus / Google Antigravity / Windsurf / TeleAgent / QoderWake），按精确路径、安装目录别名、运行中进程、开始菜单快捷方式四层扫描，**点选即直接加入**；也可点「选择快捷方式或应用 exe…」选任意 `.lnk` / `.exe`，自动识别名称与进程后直接加入，写入 `agents.json` 并即时出现在侧边栏，无需弹窗、无需填写表单。

## 快速开始

### 下载

不想自己构建？直接到 [Releases](https://github.com/hantangpianzhou/AgentHub/releases/latest)（[Gitee Releases](https://gitee.com/hantangpianzhou/AgentHub/releases) 同步）下载最新的单文件 `AgentHub.exe` 双击运行即可。

### 环境

- Windows 10 / 11
- .NET 10 SDK

### 构建

```powershell
git clone https://github.com/hantangpianzhou/AgentHub.git
cd AgentHub
dotnet build -c Release
bin\Release\net10.0-windows\AgentHub.exe
```

> 镜像仓库：[Gitee](https://gitee.com/hantangpianzhou/AgentHub)（与 GitHub 同步）
>
> 运行测试：`dotnet test tests/AgentHub.Tests`

### 首次使用

1. 启动 `AgentHub.exe`（`dist\AgentHub.exe` 为免安装单文件版，内置空配置；首次运行会在 `%APPDATA%\AgentHub\` 生成 `agents.json`，内容为 `[]`；若 exe 同目录已有旧的 `agents.json`，首次会自动复制迁移到该目录）。
2. 在默认空白区点选扫描到的常见 Agent 直接加入；也可点「选择快捷方式或应用 exe…」选开始菜单/桌面上的 `.lnk` 或应用对应的 `.exe` 自动加入；点左侧「+」可随时调出该面板。已添加的 Agent 会标记「已在列表」并禁用，点「重新扫描」可刷新检测结果。面板底部可勾选「开机自启（登录后收进托盘运行，不显示窗口）」。也可直接编辑 `%APPDATA%\AgentHub\agents.json` 后重启（托盘右键有「打开配置目录」）。
3. 点标签 → 点「打开」。如果该程序已经在跑，第一次点只会提示，**再点一次才接管**（防止误抢正在用的窗口）。

## 配置

配置与运行状态统一放在 `%APPDATA%\AgentHub\`：

| 文件 | 作用 |
|---|---|
| `agents.json` | Agent 列表（下面结构化字段） |
| `agents.json.bak` | 上一次保存成功时的配置备份；`agents.json` 损坏时自动从这里恢复 |
| `agents.json.corrupt-<时间戳>` | 损坏的配置原件（隔离保留证据，不自动删除） |
| `ui-state.json` | 界面状态：上次选中标签、分屏组合、窗口位置/大小/最大化（可删，删了恢复默认） |
| `crash.log` | 崩溃/诊断日志（超过 1 MB 轮转为 `crash.old.log`） |
| `AgentHub-*.dmp` | 崩溃/挂死转储（每进程最多 1 份，只保留最新 3 份） |

`agents.json` 是一个数组，每一项对应一个标签。默认空白区的「添加 Agent」面板（点左侧「+」可随时调出）会异步扫描内置常见 Agent 清单，覆盖精确安装路径、常见安装根目录、运行中进程与开始菜单快捷方式，按「已安装 / 运行中 / 快捷方式」标注来源；点选扫描结果即直接加入，或点「选择快捷方式或应用 exe…」选任意 `.lnk` / `.exe`（自动识别名称、进程名，快捷方式会解析目标 exe）直接加入，写入 `agents.json` 并立刻出现在侧边栏（不自动启动，再点「打开」即可；重复应用会提示已在列表）。右键标签可「编辑 / 移除 / 脱离 / 关闭」，需要细调字段时用右键「编辑」。

`agents.json` 的条目结构：

```json
[
  {
    "key": "zcode",
    "title": "ZCode",
    "launch": "%LOCALAPPDATA%\\Programs\\ZCode\\ZCode.exe",
    "processName": "ZCode",
    "accent": "#8B5CF6"
  }
]
```

| 字段 | 说明 |
|---|---|
| `key` | 唯一标识，命令行参数会用到 |
| `title` | 标签上显示的名字 |
| `launch` | 启动目标，支持 `%APPDATA%`、`%LOCALAPPDATA%`、`%ProgramFiles%` 环境变量；也可以是 `.lnk` |
| `processName` | 任务管理器里的进程名，用于查找窗口和判断是否在运行 |
| `accent` | 标签强调色，`#RRGGBB` |

> MSIX / 商店应用（例如 Codex）不能直接用 exe 路径启动，请在 `launch` 里写开始菜单快捷方式，例如
> `%APPDATA%\Microsoft\Windows\Start Menu\Programs\ChatGPT.lnk`。

## 使用

| 操作 | 说明 |
|---|---|
| 点标签 / `Ctrl+Alt+1~4` | 切换；`Ctrl+Alt` 是全局热键 |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | 下一个 / 上一个标签（只在真实标签间循环） |
| 打开 | 未运行则启动；已在运行第一次只提示，再点一次接管 |
| 关闭（右键某标签） | 结束该 Agent 的进程（二次确认） |
| 关闭窗口 / 最小化 | 收进托盘，**不退出、不脱离**已嵌入的 Agent；真正退出请右键托盘图标 →「退出 AgentHub（脱离所有 Agent）」 |
| 托盘右键 | 显示主窗口 / 开机自启开关 / 打开配置目录 / 退出 |
| 脱离 | 把窗口还回桌面，恢复原来的位置和标题栏 |
| 重连 | 解除挂载再挂一次，用于白屏/黑块时救场 |
| 重启 | 结束并重新拉起该 Agent |
| 分屏 | 选 2~4 个同屏显示；**只接管已在运行的，不会顺手拉起进程** |

命令行：

```powershell
AgentHub.exe --tab=zcode                      # 启动并接管 ZCode
AgentHub.exe --split=workbuddy,zcode          # 直接进 2 分屏
AgentHub.exe --autostart                      # 开机自启使用：隐藏到托盘启动，不弹窗、不自动拉起 Agent
```

## 工作原理

```
MainForm
 ├─ SideBar（68px 竖向标签图标流 +「+」按钮）
 ├─ Content Panel
     ├─ AgentHost[0].Container  ← SetParent(目标窗口)
     ├─ AgentHost[1].Container
     └─ ...
```

- 通过 `EnumWindows` 按进程名找到目标主窗口。
- 去掉 `WS_CAPTION` 等样式，加上 `WS_CHILD`，再 `SetParent` 到容器面板。
- 容器 `Resize` 事件即时铺满子窗口，另有 1s 低频兜底校正。
- 跨进程键盘焦点用 `AttachThreadInput` + `SetFocus` 处理，接管完成后主动给一次焦点。

## 稳定性保障

- **配置主备与损坏恢复**：每次保存 `agents.json` 时通过 `File.Replace` 一步完成原子替换，旧内容同时轮转为 `agents.json.bak`。启动时若主文件无法读取、超过 4 MiB 或内容不是合法 JSON 数组，会把损坏文件隔离为 `agents.json.corrupt-<时间戳>`，自动从 `.bak` 恢复并回写主文件，然后弹窗提示恢复来源；若没有可用备份则报错提示。磁盘 I/O 失败（占用、权限、磁盘故障）与内容损坏分开处理，**不会隔离主文件**。
- **崩溃日志与转储**：托管未处理异常、SEH 级原生崩溃与 UI 挂死（看门狗每 5 秒探测，持续挂死 15 秒记录 `HANG`）都会写入 `%APPDATA%\AgentHub\crash.log` 并尝试生成 `.dmp` 转储；诊断路径自身异常全部吞掉，不阻塞主流程。
- **黑帧自动恢复**：嵌入后连续重绘仍为黑帧、或闲置期检测到整块黑/白帧时，会自动解除挂载再挂一次，日志记录尝试与失败次数。闲置期按「每 8 秒最多抓帧一次、连续 3 次确认异常、两次重挂至少间隔 30 秒、连续最多 3 次」的阈值执行；达到上限仍异常则停止自动重连并提示右键「重启」（手动重启/重连后计数重置）；恢复失败详情见 `crash.log`。

## 已知限制

- **侧栏标签可滚动**：侧栏固定 68px 竖向排列，放不下时右侧出现 4px 细滚动条（支持拖拽与滚轮滚动，「+」按钮固定在底部不随列表滚动）；窗口最小尺寸 1100×620，再窄会挤。
- **弹窗会浮在整屏**：文件选择框、系统对话框不属于主窗口，会出现在屏幕中央而不是标签页里。
- **进程内存**：每个 Electron 客户端都是独立进程组，四五个全开大约 1.5–3 GB。
- **最大化状态还原**：接管时记录窗口位置，脱离时放回；但最大化状态会被还原成"同等大小"而不是最大化按钮状态。
- **任务栏**：嵌入后的窗口不再出现在任务栏，切回桌面请用热键或宿主窗口。

## 常见问题

**Q：接管后打字没反应？**
A：程序会在接管完成后自动聚一次焦；之后鼠标移到目标窗口内且焦点不在其中时会校正一次（指针/窗口未变化时跳过，避免抢焦点）。如果仍然没反应，点一下目标窗口的输入区，或按 `Ctrl+Alt+1~4` 重新切一次。

**Q：窗口黑屏 / 白屏？**
A：Electron 重新挂载后偶发首帧异常，程序会自动重绘两次；若挂载阶段仍为黑帧会自动重挂一次，闲置期检测到整块黑/白帧也会按冷却间隔自动重挂；还不行可右键「重连」或「重启」。

**Q：能加别的软件吗？**
A：可以。点「添加 Agent」面板里的「选择快捷方式或应用 exe…」选 `.lnk` 或 `.exe` 即可自动识别加入，也可手改 `%APPDATA%\AgentHub\agents.json`。只要是独立顶层窗口、有固定进程名，就能加。

**Q：点关闭窗口后程序去哪了？**
A：默认收进系统托盘，Agent 进程和嵌入关系都保留；需要完全退出时右键托盘图标 →「退出 AgentHub（脱离所有 Agent）」。若要结束时退出全部 Agent 进程，先逐个右键「关闭」再退出。

**Q：怎么开启 / 关闭开机自启？**
A：在「添加 Agent」面板底部勾选，或右键托盘图标勾选/取消「开机自启（登录后在托盘运行）」。默认关闭；开启后写入当前用户启动项 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`，无需管理员权限，移动 exe 后下次启动会自动修正路径。若在任务管理器 →「启动」里被系统禁用，需要在那里重新启用。

## 许可

[MIT](LICENSE)
