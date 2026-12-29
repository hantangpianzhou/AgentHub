# AgentHub 测试工程

常驻回归测试。覆盖 2026-12-29 几轮修复中靠单元测试逼出来的缺陷，
避免这些易回归的逻辑以后只能靠人工点击验证。

## 运行

```bash
# 全部用例
dotnet run --project tests/AgentHub.Tests -c Release

# 按分组/用例名过滤（子串匹配，不区分大小写）
dotnet run --project tests/AgentHub.Tests -c Release -- 取消语义
dotnet run --project tests/AgentHub.Tests -c Release -- 图标
```

退出码 0 = 全通过，1 = 有失败。

## 设计取舍

| 取舍 | 原因 |
|---|---|
| **零外部依赖**（不引入 xunit / NuGet） | 保持离线可构建，不给主项目增加包管理与还原风险 |
| **引用主项目程序集**（`ProjectReference`）而非复制源码 | 测试自动跟随主项目代码变化，不会出现「改了源码忘了改测试工程里的副本」 |
| `InternalsVisibleTo("AgentHub.Tests")` | `AgentHost` / `CommonAgents` / `MainForm` 等都是 `internal`，需开放给测试 |
| 自制断言框架（`TestRunner`） | 只需 PASS/FAIL/耗时，无需测试发现、并行、fixture 等能力 |
| 配置目录指向临时目录（`AGENTHUB_CONFIG_DIR`） | 测试**绝不碰**用户的 `%APPDATA%\AgentHub` |
| 预置空 `agents.json`（`[]`） | 否则会加载内置默认配置（4 个真实 Agent），MainForm 初始化时自动接管它们 → 每个用例白等 `WaitForWindowAsync` 的 90 秒超时 |

## 用例分组

| 分组 | 覆盖内容 |
|---|---|
| `AgentHost · 取消语义` | 调用方令牌已取消时不产生副作用；`WaitForWindowAsync` 立即抛取消；取消只作用一次（不永久失效）；移除 vs 编辑两种语义区分 |
| `AgentHost · 进程归属校验` | `IsProcessAlive` / `KillProcessByPid` 对进程名不匹配的 PID 一律拒绝（防 PID 复用误杀） |
| `AgentHost · 嵌入后可见性时序` | 嵌入成功后立即触发 `Changed`（不等 800+1500ms 重绘等待）；`EnsureOnUiThread` 在非 UI 线程时拒绝 |
| `AgentHost · 关闭竞态` | 窗体关闭时定时器回调不抛 `ObjectDisposedException`（消息已入队 vs 控件被释放） |
| `热键 · 注册与释放` | 注册记录正确；反注册并清空；反注册后系统热键确实可被外部再注册；句柄重建不累积；句柄销毁后释放 |
| `热键 · 冲突反馈` | 被占用时记录冲突并在状态栏常驻显示；冲突解除后提示消失 |
| `扫描器 · 结果与稳定性` | 命中结果正确；多次扫描结果完全一致（并行化不得引入不确定性） |
| `扫描器 · 进程采集` | 同名进程只保留一条；有路径的实例不会被无路径的顶掉；抽查进程路径真实存在 |
| `扫描器 · AddAgentPanel 完整链路` | 扫描结果填充到 UI 列表；标题更新；二次调用走缓存 |
| `应用图标` | 所有窗口（含两个对话框）使用同一份应用图标；图标内容为「深色卡片 + 白色星芒」而非系统默认图标 |

## 外部程序依赖

全工程**只有一个**用例依赖外部程序：`AgentHost · 嵌入后可见性时序`。

原因：验证「嵌入」必须有真实的 GUI 窗口。零外部依赖的替代方案（测试自己造窗口）会撞上
`AgentHost.FindExistingWindow` 按进程名选窗的歧义 —— 测试进程里往往有多个可见窗口
（MainForm 实例、对话框、测试用 Form），选出来的未必是目标窗口。

该用例对记事本的两点特殊处理（Windows 记事本是**单实例**应用，第二次启动会把请求
转交给已有实例、新进程立即退出）：

- 机器上已有记事本窗口时**不启动、也不 kill** —— 那是用户自己的会话；
- 断言用**事件快照里的 `embedded` 瞬时值**，不看事后的 `IsWindow` ——
  Windows 11 记事本启动时会重建窗口，事后句柄可能已失效。

其余用例全部零外部依赖。早期版本曾用 powershell 当「取消在途」的目标进程，现已改为
「调用方令牌已取消」+「反射直调 `WaitForWindowAsync`」的确定性写法 —— 更可控，
也不受单实例与进程权限影响。

## 新增用例的写法

```csharp
r.Add("分组名", "用例名", () =>
{
    TestRunner.Assert(条件, "失败时的说明");
    TestRunner.Skip("环境不具备时跳过，不算失败");
});
```

- 需要访问 `private` 成员时走反射（`BindingFlags.NonPublic`）。
- 需要 UI 消息泵时在循环里调 `Application.DoEvents()`。
- 断言失败抛 `AssertionException`，运行器会捕获并计入失败；其它异常同样捕获，不会中断整轮。

## 未处理异常

`Program.cs` 接管了 `Application.ThreadException`。若不接管，WinForms 会弹模态
「未处理的异常」对话框**把测试进程卡死**（曾导致一次 442 秒的假性超时）。
现在异常会被记录，汇总时算作失败并输出计数：

```
SUMMARY passed=26 failed=0 skipped=0 ms=22496 unhandled=0
```
