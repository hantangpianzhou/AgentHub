# DPI 与暗色主题适配变更说明

> 日期：2026-12-29  
> 范围：系统明暗主题跟随、Dock 高 DPI 度量、主窗体/菜单/对话框配色统一  
> 新增文件：`UiTheme.cs`  
> 涉及文件：`Program.cs`、`MainForm.cs`、`TabChip.cs`、`AddButton.cs`、`AddAgentPanel.cs`、`AgentEditDialog.cs`、`SplitDialog.cs`、`README.md`  
> 新增依赖：无（沿用 WinForms / GDI+ / DWM P/Invoke；主题检测使用 `Microsoft.Win32.Registry`）

---

## 一、变更背景

1. 此前界面颜色大量硬编码（`SystemColors.Control`、`Color.White`、`Color.FromArgb(...)`），没有暗色主题，Windows 深色模式下仍为浅色界面；
2. Dock 自绘图标（`TabChip` / `AddButton`）、侧栏尺寸、状态条、滚动条等均为 96 DPI 固定像素，高 DPI 屏幕下会显小/错位；
3. 弹出菜单、Tooltip、添加面板、编辑/分屏对话框各自使用独立配色，无法随主题统一切换。

---

## 二、变更清单

### 1. 主题系统（`UiTheme.cs`）

| 项目 | 说明 |
|---|---|
| 暗色检测 | 读取 `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\AppsUseLightTheme`，值为 `0` 即暗色；读取失败默认浅色 |
| 调试覆盖 | 环境变量 `AGENTHUB_THEME=dark` / `light` 可强制主题（便于截图/测试），优先级高于注册表 |
| 实时切换 | 主窗体 2 秒定时器调用 `UiTheme.Refresh()` 检测变化，变化后 `ApplyTheme()` 重刷整体配色 |
| 标题栏 | `UiTheme.ApplyTitleBar(hwnd)` 通过 `DwmSetWindowAttribute(DWMWA_USE_IMMERSIVE_DARK_MODE=20)` 同步暗色标题栏，旧系统失败静默忽略 |
| 调色板 | 集中提供 WindowBack / WindowText / Surface / Border / SubtleBorder / TextMuted / InputBack / Danger / Warning / Hover、Active、Split、ScrollThumb、ToolTip、Menu、Glyph、Button 等颜色，亮/暗各一套 |

### 2. DPI 适配

| 项目 | 变更前 | 变更后 | 位置 |
|---|---|---|---|
| 换算工具 | 无 | `UiTheme.S(control, px)` / `UiTheme.F(control, px)` 按 `control.DeviceDpi / 96.0` 换算整数/浮点像素 | `UiTheme.cs` |
| Draggable Dock 度量 | 侧栏 68、图标 52、间距 6、内边距(8,10,8,6)、底部栏 66、状态条 26 全为固定像素 | 新增 `MainForm.ApplyDockMetrics()` 统一重算；构造、`OnHandleCreated`、`DpiChanged` 时调用；同时重算 `MinimumSize` | `MainForm.cs` |
| 图标块 | `TabChip` 固定 52×52、绘制坐标写死 | 新增 `TabChip.ApplyDockMetrics()` 设置 `Size`/`Margin`；`OnPaint` 内边距、圆角、图标尺寸、左侧条、状态灯、描边、感叹号全部按 `S()/F()` 缩放 | `TabChip.cs` |
| 首字母字号 | 直接由像素换算成 pt 偏大 | 按 `iconSize * 0.45 * 72 / DeviceDpi` 换算为磅值并随 DPI 变化重建字体 | `TabChip.GetLetterFont` |
| 「+」按钮 | 固定 52×52 / 固定段落 | `AddButton.ApplyDockMetrics()` + 缩放绘制；位置由 `CenterAddButton` 按缩放后的 6px 顶部间距计算 | `AddButton.cs` |
| 滚动条/滚轮/拖拽自动滚动 | 6/28/24/12/58 等魔法数字 | 全部改用 `UiTheme.S(this, ...)` | `MainForm.cs` |
| 对话框 | 固定像素布局 | 编辑 Agent / 分屏对话框设置 `AutoScaleMode.Dpi` + `AutoScaleDimensions(96,96)` 由 WinForms 自动缩放 | `AgentEditDialog.cs`、`SplitDialog.cs` |

### 3. 主题应用到各控件

| 区域 | 变更内容 | 位置 |
|---|---|---|
| 主窗体框架 | 背景/文字、内容区底色 `Surface`、侧栏视口/图标流/底部栏/滚动条/两条分隔线、状态条文字与状态色（失败红/启动中橙随主题） | `MainForm.ApplyTheme`、`UpdateStatus` |
| Dock 图标 | 三态底色、选中蓝条、分屏描边、滚动条拇指、状态灯底色环、Tooltip 卡片全部改为 `UiTheme` 取色；`Accent` 首字母块保持不变 | `TabChip.cs`、`AddButton.cs`、`DockToolTip` |
| 菜单 | 右键菜单/托盘菜单背景、文字、hover/pressed、分隔线、箭头、菜单图标（按主题分键缓存两套） | `MainForm.CreateBaseMenu / AddMenuItem / MakeGlyph / EdgeMenuRenderer / EdgeColorTable / ApplyTheme` |
| 添加 Agent 面板 | 背景、标题/副标题、扫描列表、分隔线、提示文字改用主题色；按钮由 `FlatStyle.System` 改为按主题着色的 `FlatStyle.Flat`，重新扫描生成的结果按钮同步套用 | `AddAgentPanel.ApplyTheme / StyleButton / RenderScan` |
| 编辑/分屏对话框 | 背景/文字、输入框底色与边框、只读底色、按钮、底部分隔线、暗色标题栏 | `AgentEditDialog.cs`、`SplitDialog.cs` |
| 空态/分屏占位 | 内容提示字色、分屏网格与单元格底色随主题 | `MainForm.AddAgentToUi / BuildSplitSurface / ApplyTheme` |

---

## 三、关键实现说明

- **主题无需重启**：`UiTheme.Initialize()` 在 `Program.Main` 中调用一次；`MainForm` 的 2 秒定时器先 `Refresh()` 再刷新状态，主题变化时调用 `ApplyTheme()` 更新所有常驻控件并 `Invalidate` 图标；弹出菜单每次新建，直接读取当前 `UiTheme` 属性。
- **不改配置格式**：主题与 DPI 均为运行时行为，不写入 `agents.json` / `ui-state.json`。
- **图标缓存**：`MakeGlyph` 使用 `kind + ":d"/":l"` 分键缓存，避免主题切换时复用旧颜色图标，也不反复释放正在菜单中显示的位图。
- **标题栏暗色**：仅对主窗体与两个自绘对话框调用 `DwmSetWindowAttribute(20)`；系统 MessageBox / 文件对话框由系统自身主题决定。
- **Dock 自绘缩放**：所有绘制尺寸以 96 DPI 逻辑值书写，经 `S()/F()` 换算；动画缩放 `_scale` 仍围绕控件中心变换，不受 DPI 影响。

---

## 四、兼容性与风险

| 项 | 说明 |
|---|---|
| 默认外观 | 浅色主题下配色与原版基本一致（个别 hover/分隔线色值统一），不会改变既有使用习惯 |
| 主题检测 | 系统读不到注册表或值异常时回退浅色；`AGENTHUB_THEME` 可强制指定，避免误判影响使用 |
| 轮询开销 | 每 2 秒读一次注册表键值，耗时可忽略；与现有状态刷新同周期，不新增定时器 |
| 已适配 DPI 范围 | Dock（图标、滚动条、底部「+」、分隔线）、状态条、主窗体最小尺寸、编辑/分屏对话框（系统自动缩放） |
| 未适配 DPI 范围 | `AddAgentPanel`（内嵌添加面板）仍为固定像素布局，仅完成主题配色；高 DPI 下位置不会整体缩放，需后续按 DPI 重排 |
| 嵌入窗口 | 第三方 Agent 窗口保持自身主题/DPI，不受宿主影响 |
| 高对比度/辅助功能 | 未针对 Windows 高对比度模式单独处理 |
| 验证局限 | 当前仅在本机 100% DPI 环境做暗色/浅色截图验证；150%/200% DPI 未实际目测，已完成代码路径与换算审查 |

---

## 五、验证记录

1. **编译**：`dotnet build -c Release` → 0 警告 0 错误。
2. **暗色主题截图**：隔离副本（独立临时配置、16 个测试 Agent）+ `AGENTHUB_THEME=dark` 启动：
   - 主窗体、侧栏、状态条均为暗色底色，状态条文字为次级浅灰；
   - 选中图标为深蓝底+亮蓝左条，滚动条为半透明灰细条，「+」按钮为深灰块；
   - 品牌色首字母块在暗色背景上清晰可辨；
   - 标题栏切换为暗色。
3. **浅色主题**：同一副本不设环境变量时保持原有浅色外观（此前截图基线）。
4. **未做的验证**：菜单/Tooltip/添加面板/编辑与分屏对话框的暗色截图，高 DPI 实机目测，系统主题实时切换（注册表变化后 2 秒内刷新）未做人工点测。

---

## 六、文件变更

| 文件 | 主要变更 |
|---|---|
| `UiTheme.cs`（新增） | 明暗调色板、系统主题检测与 `Refresh()`、`AGENTHUB_THEME` 覆盖、DPI 换算 `S/F`、暗色标题栏辅助 |
| `Program.cs` | `ApplicationConfiguration.Initialize()` 后调用 `UiTheme.Initialize()` |
| `MainForm.cs` | `ApplyTheme()`、`ApplyDockMetrics()`、`DpiChanged` 处理、2 秒主题轮询；侧栏/状态条/菜单/图标/分屏区域主题化；常量改为 DPI 换算；菜单渲染器与图标缓存随主题取色 |
| `TabChip.cs` | 去掉硬编码配色改用 `UiTheme`；`OnPaint` 全量 DPI 缩放；新增 `ApplyDockMetrics`；Tooltip 自绘配色随主题 |
| `AddButton.cs` | 主题配色 + `ApplyDockMetrics` + DPI 缩放绘制 |
| `AddAgentPanel.cs` | 新增 `ApplyTheme()` 与 `StyleButton()`，主题化面板/卡片/列表/提示与全部按钮 |
| `AgentEditDialog.cs` | 主题化背景、标签、输入框、按钮、分隔线；暗色标题栏；`AutoScaleMode.Dpi` |
| `SplitDialog.cs` | 主题化背景、复选框、按钮；暗色标题栏；`AutoScaleMode.Dpi` |
| `README.md` | 特性列表补充「主题与高 DPI」说明 |

---

## 七、后续可选事项

- `AddAgentPanel` 按 DPI 重排固定像素布局（或改为自适应布局），补齐添加面板的高 DPI 适配；
- 增加手动主题切换入口（托盘菜单：跟随系统 / 浅色 / 暗色），并将偏好持久化；
- 高对比度模式适配与键盘/屏幕阅读器无障碍；
- 为暗色主题补充菜单、Tooltip、对话框的回归截图，以及 150%/200% DPI 实机走查。
