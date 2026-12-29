# Dock 界面优化变更说明

> 日期：2026-12-29  
> 范围：左侧 Dock（Agent 图标侧栏）的布局、滚动条、分隔线、视觉层次、状态灯、Tooltip、拖拽重排与悬停联动  
> 涉及文件：`MainForm.cs`、`TabChip.cs`、`README.md`  
> 新增依赖：无（仅使用现有 WinForms / GDI+ / P/Invoke）

---

## 一、变更背景

原 Dock 存在以下体验问题：

1. 「+」按钮混在图标流末尾，Agent 多到出现滚动条后需要滚到底才能点添加；
2. 图标超高时侧栏宽度在 68px ↔ 86px 之间跳变，整窗布局跟着重排，且系统滚动条视觉偏重；
3. 侧栏右分隔线、状态条顶分隔线画在父容器 `Paint` 里，被 `Dock=Fill` 的子控件遮挡；
4. 图标 hover 为深灰块，与选中浅蓝反差突兀；缺图标 fallback 全部同色；每个图标各建一个系统 ToolTip 且配色设置无效；
5. 状态灯 8px 偏小、仅靠颜色区分状态，Starting 无动效；
6. Dock 顺序无法调整（只能手改 `agents.json`），hover 仅自身放大，Dock 感弱。

---

## 二、变更清单

### 1. 布局与滚动

| 项目 | 变更前 | 变更后 | 位置 |
|---|---|---|---|
| 「+」按钮 | 位于 `_chipFlow` 末尾，随列表滚动 | 固定在侧栏底部独立 `_addDock`（高 66px，水平居中），不随列表滚动 | `MainForm.BuildSideBar` |
| 侧栏宽度 | 内容超高时 68 → 86px 动态加宽 | 固定 68px，不再跳变 | `MainForm.BuildSideBar` |
| 滚动方式 | `FlowLayoutPanel.AutoScroll` 系统滚动条 | 自绘 4px 圆角细滚动条（可拖拽），`_chipFlow` 手动按内容高度排布 + `Top` 偏移裁剪 | `MainForm.UpdateDockScroll` |
| 滚轮滚动 | 依赖原生 AutoScroll | 在视口、图标流、底部容器、图标、`+` 按钮上统一接管 `MouseWheel`，一格约 58px（一个图标行） | `MainForm.OnDockMouseWheel` |
| 分隔线 | 父容器 `Paint` 画线，容易被覆盖 | 独立 1px `Panel`（侧栏右侧 `Dock=Right`；状态条顶部 `Dock=Top`），确保可见 | `MainForm.BuildSideBar` / `BuildStatusBar` |
| 旧方法 | `AdjustSideBarWidth()` | 替换为 `UpdateDockScroll()`（增删标签、视口 Resize、初始化时调用） | `MainForm.cs` |

### 2. 视觉与状态

| 项目 | 变更前 | 变更后 | 位置 |
|---|---|---|---|
| 三态层次 | 默认与背景同色；hover 深灰 `ControlDarkDark`；选中/分屏同为浅蓝底+左条 | 默认无底色；hover `#F2F3F5` 浅灰；选中 `#E8F0FE` + 左侧 3px 蓝条；分屏 `#F4F8FF` + 1px 蓝色圆角描边 | `TabChip.OnPaint` |
| 缺图标首字母块 | 统一深灰，选中变蓝 | 使用 Agent 自己的 `Accent` 品牌色作底，按亮度自动选白字/深字（选中态仍用蓝色底+左条统一表达） | `TabChip.OnPaint`、`IsLight` |
| 状态灯 | 8px 圆点，无描边；Starting 静态黄；Failed 仅红色 | 10px 圆点 + 同底色描边环；Starting 呼吸脉冲动画；Failed 红点内叠白色感叹号；glow 分层 | `TabChip.OnPaint`、`MainForm.TickBreathing` / `RefreshAllStates` |
| Tooltip | 每个 chip 各建一个 `ToolTip`，`OwnerDraw=false` 导致自定义配色失效，`Active=false/true` 强显易闪烁 | 新增共享 `DockToolTip`：单实例 + `OwnerDraw` 自绘深色卡片 + 描边，显示在图标右侧 | `TabChip.cs` 末尾 `DockToolTip` |

### 3. 交互

| 项目 | 说明 | 位置 |
|---|---|---|
| 拖拽重排 | 按住图标上下拖动超过 6px 进入拖拽（光标 `SizeAll`，不误触发打开 Agent）；按鼠标 Y 与其余图标中线实时重排 `_keys` 与控件顺序；拖到视口上下 24px 内自动滚动；松手有变化则 `SaveAgentDefs()` 写回 `agents.json`；保存失败回滚顺序并弹窗提示 | `TabChip` 拖拽事件 + `MainForm.BeginChipDrag / MoveChipDrag / EndChipDrag / ApplyKeyOrder` |
| 点击时机变化 | 图标激活由 `MouseDown` 移到 `MouseUp`（未拖动时），用于区分点击与拖拽 | `TabChip.OnMouseDown/Move/Up` |
| 悬停联动放大 | 悬停图标自身放大 1.15，相邻 1 个 `1.06`、隔 1 个 `1.03`，其余 `1.0`；统一经 `DockAnimController` 平滑收敛 | `TabChip.SetNeighborScale`、`MainForm.ApplyHoverMagnification` |
| 顺序同步 | 拖拽重排时重新映射 `_selected`，保持选中项不漂移；同步刷新选中态/提示/联动档位 | `MainForm.MoveChipDrag` |

---

## 三、关键实现说明

- **Dock 布局顺序**：`_sideBar` 子控件按「`_chipViewport`(Fill) → `_addDock`(Bottom) → 分隔线(Right) → 滚动条(无 Dock，`BringToFront` 叠加)」组织，利用 WinForms Dock 倒序布局让底部按钮先占位、视口填充剩余，避免「+」被滚动裁剪。
- **细滚动条**：`_dockMaxScroll = contentH - viewportH`；滑块高度按 `viewportH / contentH` 比例计算并限制 28px 最小高度；拖拽通过 `_dockThumbTravel` 与 `_dockMaxScroll` 比例换算偏移。
- **拖拽阈值与误触**：6px 阈值前不 `Capture`，只有越过后才 `Capture=true`；松手直接结束拖拽，不触发 `Activated`，因此拖拽不会拉起 Agent 进程。
- **持久化与回滚**：拖拽开始记录 `_dragOrderBefore` 与 `_dragSelectedBefore`；松手顺序未变化不写盘；写盘失败通过 `ApplyKeyOrder` 还原 `_keys`、控件顺序、选中索引与联动档位。
- **Tooltip 共用**：`DockToolTip._currentText` 供 `Popup` 测尺寸、`Draw` 自绘；`Show(owner, text)` 使用 `ToolTip.Show(..., 5000)` 直接定位在图标右侧，避免 `Active` 开关闪烁。

---

## 四、兼容性与风险

| 项 | 说明 |
|---|---|
| 配置格式 | 兼容，无字段变化；拖拽排序只改变 `agents.json` 数组顺序 |
| 选中/分屏/热键 | `_keys` 顺序仍是唯一真值源；顺序变化后热键索引与分屏映射按新顺序生效 |
| 交互变化 | 图标点击从按下触发改为松手触发；按住拖动超过 6px 会进入重排而不是打开 Agent |
| 视觉变化 | 缺图标维度由统一蓝/灰变为 Agent 品牌色；选定状态样式未变 |
| 性能 | 细滚动条/拖拽仅重排 `_chipFlow` 子控件与 `UpdateDockScroll`；悬停联动最多 5 个 chip 短暂重绘（16ms 定时器，收敛即停） |
| 未覆盖 | 高 DPI/暗色主题仍为固定像素与浅色调；键盘导航、无障碍标签未在本轮处理 |

---

## 五、验证记录

1. **编译**：`dotnet build -c Release` → 0 警告 0 错误。
2. **布局截图**：隔离副本（16 个测试 Agent、独立临时配置目录）启动截图确认：
   - 侧栏固定 68px，「+」固定在底部；
   - 内容超高时右侧出现 4px 细滚动条；
   - 侧栏右分隔线、状态条顶分隔线清晰可见；
   - 品牌色 fallback 首字母块与选中态正常。
3. **拖拽实测**：脚本向隔离副本发送真实鼠标事件，将第 1 个图标拖到第 3 位：
   - 运行后 `agents.json` 顺序由 `agent0,agent1,agent2,...` 变为 `agent1,agent2,agent0,...`；
   - 运行期 `crash.log` 无异常记录。
4. **未做的验证**：自绘 Tooltip 实际悬停显示、Starting 呼吸动画、拖拽失败回滚分支未做人工点测（代码路径已编译覆盖）。

---

## 六、文件变更

| 文件 | 主要变更 |
|---|---|
| `MainForm.cs` | 重构侧栏构建（视口/底部「+」/分隔线/细滚动条）；`UpdateDockScroll`、`OnDockMouseWheel`；拖拽重排 `Begin/Move/EndChipDrag`、`ApplyKeyOrder`；悬停联动 `OnChipHoverChanged`、`ApplyHoverMagnification`；`TickBreathing`/`RefreshAllStates` 纳入 Starting；`RemoveAgentUi` 清理悬停状态 |
| `TabChip.cs` | 三态配色与分屏描边；Accent fallback 与亮度判色；状态灯 10px/描边/Starting 呼吸/Failed 感叹号；激活改 `MouseUp` + 拖拽事件；`SetNeighborScale` 联动；共享自绘 `DockToolTip` |
| `README.md` | 同步侧栏行为说明：固定 68px、细滚动条、底部「+」、拖拽排序与回滚、悬停联动档位 |

---

## 七、后续可选事项

- 高 DPI / 暗色主题适配（尺寸与颜色集中到 Palette + DPI 缩放）；
- Dock 键盘导航与无障碍（上下键切换、`AccessibleName`、热键扩展到更多图标）；
- 拖拽过程视觉反馈增强（拖动项轻微抬升/阴影、目标位置插入线）。
