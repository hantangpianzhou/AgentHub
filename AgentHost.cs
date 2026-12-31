using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AgentHub;

internal sealed class AgentDef
{
    public string Key { get; set; } = "";
    public string Title { get; set; } = "";
    public string Launch { get; set; } = "";
    public string ProcessName { get; set; } = "";
    public string Accent { get; set; } = "#808080";
    public string Args { get; set; } = "";
}

internal enum AgentState
{
    Stopped,
    Starting,
    Running,
    Attached,
    Failed
}

internal sealed class AgentHost
{
    private static readonly object ClaimedLock = new();
    private static readonly HashSet<IntPtr> Claimed = new();

    private static bool IsClaimed(IntPtr h)
    {
        lock (ClaimedLock)
        {
            if (!Claimed.Contains(h)) return false;
            if (!Native.IsWindow(h))
            {
                Claimed.Remove(h); // 失效句柄已回收，避免 Windows 复用句柄值后误判为已 Claimed
                return false;
            }
            return true;
        }
    }

    private static void Claim(IntPtr h)
    {
        lock (ClaimedLock) Claimed.Add(h);
    }

    private static void Unclaim(IntPtr h)
    {
        lock (ClaimedLock) Claimed.Remove(h);
    }

    public AgentDef Def { get; }
    public Panel Container { get; }

    public IntPtr Window { get; private set; } = IntPtr.Zero;
    // 本宿主拉起或等待期间确认归属的进程 PID；KillProcess 只结束归属实例，避免误杀用户同名会话
    public int? OwnedPid { get; private set; }
    public bool Embedded => Window != IntPtr.Zero && Native.IsWindow(Window);
    public bool Starting { get; private set; }
    public string Status { get; private set; } = "未启动";
    public AgentState State { get; private set; } = AgentState.Stopped;
    public bool AutoAttach { get; set; }
    public bool PendingConfirm { get; private set; }

    private long _origStyle;
    private long _origExStyle;
    private bool _styleCaptured;
    private Native.RECT _origRect;
    private int _lastW = -1;
    private int _lastH = -1;
    private int _insL, _insT, _insR, _insB; // 黑边补偿：子窗口向左/上偏移、右/下扩宽的像素数

    // 在途启动链的取消源：每次 EnsureStartedAsync 新建一个，CancelPending 只取消「当前这一轮」。
    // 不能用常驻 CTS —— 一旦取消就永久失效，移除后再复用同一 host 将永远无法启动。
    private CancellationTokenSource? _pendingCts;

    // 「下一轮也要取消」标志：CancelPending 若发生在启动链发起之前（例如移除 Agent 时
    // 启动链还没开始），_pendingCts 为 null 就没有东西可取消。用本标志补上这个缺口。
    // 语义上只作用一次：被消费后立即清空，避免变成永久失效（同常驻 CTS 的坑）。
    private int _cancelNextStart;

    public event Action? Changed;

    public AgentHost(AgentDef def, Panel container)
    {
        Def = def;
        Container = container;
        Container.Resize += (_, _) => ResizeChild();
    }

    /// <summary>
    /// 取消本宿主当前在途的启动/接管链（移除或编辑 Agent 前调用）。
    /// 若当前没有在途链，则标记「下一轮启动也要取消」，覆盖「移除动作先于启动链发起」的时序。
    /// </summary>
    /// <param name="alsoCancelNext">
    /// true = 该 Agent 即将被移除/废弃，允许「下一轮也取消」（标志只作用一次，消费后清空）。
    /// false = 该 Agent 仍会继续使用（如编辑后），只取消当前在途链，不影响下一轮。
    /// </param>
    public void CancelPending(bool alsoCancelNext = false)
    {
        try { _pendingCts?.Cancel(); } catch { }
        if (alsoCancelNext) Interlocked.Exchange(ref _cancelNextStart, 1);
        else Interlocked.Exchange(ref _cancelNextStart, 0);
    }

    /// <summary>
    /// 按 PID + 期望进程名双校验结束进程。用于「编辑后结束旧实例」——
    /// 只结束 AgentHub 自己拉起、且进程名仍匹配的实例，避免 PID 复用或同名用户会话被误杀。
    /// </summary>
    public static bool KillProcessByPid(int pid, string expectedProcessName)
    {
        if (!IsProcessAlive(pid, expectedProcessName)) return false;
        try
        {
            using var p = Process.GetProcessById(pid);
            if (p.HasExited) return false;
            p.Kill(true);
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// 静态版存活判定：PID 存在、未退出、且进程名仍与期望一致（防 PID 复用误判）。
    /// </summary>
    public static bool IsProcessAlive(int pid, string expectedProcessName)
    {
        if (pid <= 0 || string.IsNullOrWhiteSpace(expectedProcessName)) return false;
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited &&
                   string.Equals(p.ProcessName, expectedProcessName, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    public async Task EnsureStartedAsync(CancellationToken token = default)
    {
        // 闲置期自动重挂期间（Detach → Embed 的窗口期）拒绝新的接管请求：
        // 此时 Embedded 已被 Detach 置为 false，若同时走 EnsureStartedAsync，
        // 会与重挂并发对同一窗口执行 SetParent / 样式修改，导致窗口挂错容器或样式错乱
        if (_remounting) return;
        if (Starting || token.IsCancellationRequested) return;

        if (Embedded)
        {
            Show(true);
            return;
        }

        // 合并调用方 token（主窗体关闭）与本轮启动链自己的 token（移除/编辑时取消）。
        // 每轮新建：取消只终止当轮，不会让该 host 永久无法再次启动。
        // CTS 在所有提前 return 之后创建，保证任何返回路径都不会泄漏
        var ownCts = new CancellationTokenSource();
        _pendingCts = ownCts;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, ownCts.Token);
        var ct = linked.Token;

        // 取消检查必须在任何副作用之前：已取消时若继续走，会真的拉起进程并改写状态
        // （移除 Agent 的场景下表现为「移除后窗口又冒出来」）
        // _cancelNextStart 覆盖「CancelPending 先于本轮启动」的时序，命中即消费（只作用一次）
        if (ct.IsCancellationRequested || Interlocked.Exchange(ref _cancelNextStart, 0) != 0)
        {
            if (ReferenceEquals(_pendingCts, ownCts)) _pendingCts = null;
            ownCts.Dispose();
            return;
        }

        // 用户手动重连/重启/打开属于新一轮接管：重置闲置期自动重挂的计数与上限提示
        _remountCount = 0;
        _remountCapNotified = false;
        Starting = true;
        State = AgentState.Starting;
        Status = "启动中…";
        Changed?.Invoke();

        try
        {
            ct.ThrowIfCancellationRequested();
            var hwnd = FindExistingWindow();
            if (hwnd != IntPtr.Zero && !AutoAttach && !PendingConfirm)
            {
                PendingConfirm = true;
                State = AgentState.Stopped;
                Status = "已在运行 —— 再点一次「打开」就收进标签页";
                return;
            }
            PendingConfirm = false;
            if (hwnd == IntPtr.Zero)
            {
                ct.ThrowIfCancellationRequested();
                var launchedPid = LaunchProcess();
                if (launchedPid.HasValue) OwnedPid = launchedPid.Value;
                hwnd = await WaitForWindowAsync(TimeSpan.FromSeconds(90), ct);
            }
            ct.ThrowIfCancellationRequested();

            if (hwnd == IntPtr.Zero)
            {
                State = AgentState.Failed;
                Status = "没等到窗口（可能被拦或还在加载），点「重新接管」";
                return;
            }

            await EmbedAsync(hwnd, ct);
            ct.ThrowIfCancellationRequested();
            State = AgentState.Attached;
            Status = "已接管";

            // 嵌入已生效（Embedded 是计算属性，Window 一经赋值即为 true），但容器可见性
            // 由 MainForm.UpdatePanelVisibility 统一决策，只在 Changed 触发或 2 秒定时器
            // 刷新时才会更新。后面还有 800ms + 1500ms 的重绘等待，若等到那里才通知，
            // 用户会看到「窗口已经嵌进去了，界面却一片空白」。这里立即通知一次，
            // 让容器先显示出来（内容随后由 ForceRepaint 补上）。
            Changed?.Invoke();

            // Electron 重新挂载后常常首帧是黑的。与其盲等固定时长（800+1500ms），
            // 不如自适应轮询：抓到有效内容帧立即继续——内容正常时省下全部固定等待；
            // 仍是异常帧才反复重绘，超时后再按最后一帧判定是否需要自动重挂。
            // 白帧不算卡死：刚挂载时的白页通常是正常加载中，等它自己出内容即可。
            // 抓帧在后台线程执行（挂载后紧接着就是一轮全窗口 PrintWindow）。
            var frameSw = Stopwatch.StartNew();
            var lastCaptureBrokenBlack = false;
            while (true)
            {
                await Task.Delay(FrameRecovery.MountFramePollMs, ct);
                ForceRepaint();

                var capture = await CaptureFrameAsync(ct);
                if (capture is not null)
                {
                    if (!capture.Value.Verdict.Broken) break; // 已渲染出内容，不再等
                    lastCaptureBrokenBlack = capture.Value.Verdict.Black;
                }
                if (frameSw.ElapsedMilliseconds >= FrameRecovery.MountFrameTimeoutMs) break;
            }

            // 超时后最后一帧仍是纯黑，说明 Electron 渲染卡死了；自动重挂一次（等效手动「重连」）。
            if (lastCaptureBrokenBlack)
            {
                // 重挂要在 UI 线程做（Detach / EmbedAsync 操作窗口与控件）
                if (!EnsureOnUiThread("启动后自动重挂")) return;

                // 恢复观测（借鉴 Lume：恢复动作必须留痕，供事后统计自动重连是否真有效）
                _embedRecoveryAttempts++;
                Log("检测到黑帧，自动重挂一次: " + Def.Key + "（本会话第 " + _embedRecoveryAttempts + " 次）");
                Status = "检测到黑屏，自动重连…";
                Changed?.Invoke();

                var remountHwnd = Window;
                Detach();
                await Task.Delay(FrameRecovery.DetachSettleDelayMs, ct);
                await EmbedAsync(remountHwnd, ct);
                State = AgentState.Attached;
                Status = "已接管";
                ForceRepaint();

                // 重挂后再观测一次：仍黑则记为恢复失败，日志里能看到自动重连的真实有效率
                await Task.Delay(FrameRecovery.PostRemountObserveMs, ct);
                var afterCapture = await CaptureFrameAsync(ct);
                if (afterCapture is not null && afterCapture.Value.Verdict.Broken && afterCapture.Value.Verdict.Black)
                {
                    _embedRecoveryFailures++;
                    Log("自动重挂后仍为黑帧（累计失败 " + _embedRecoveryFailures + "/" +
                        _embedRecoveryAttempts + " 次）: " + Def.Key);
                }
            }

            // 刚挂载的窗口不会自动拿到键盘焦点，主动给一次
            FocusChild();

            // Electron 首帧布局完成后再校准一次黑边：嵌入瞬间的首帧可能尚未完成布局，
            // 量出的边厚与最终渲染不一致（日志中 T=0 而 B/L/R=7 的不对称多源于此）
            await Task.Delay(2500, token);
            CalibrateFrameInset();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 主窗体关闭或该 Agent 被移除/编辑导致取消，不再更新状态
            return;
        }
        catch (Exception ex)
        {
            // 取消引发的异常（如 LaunchProcess 抛 FileNotFoundException）不应写成失败态：
            // 该 Agent 可能已被移除，写状态会给已消失的 UI 留下无意义提示
            if (ct.IsCancellationRequested) return;
            State = AgentState.Failed;
            Status = "失败: " + ex.Message;
        }
        finally
        {
            Starting = false;
            // 清掉本轮 CTS 引用，避免 CancelPending 误取消已结束的那一轮
            if (ReferenceEquals(_pendingCts, ownCts)) _pendingCts = null;
            ownCts.Dispose();
            Changed?.Invoke();
        }
    }

    private int? LaunchProcess()
    {
        var target = Environment.ExpandEnvironmentVariables(Def.Launch);
        if (!File.Exists(target))
            throw new FileNotFoundException("找不到启动目标: " + target);

        var psi = new ProcessStartInfo(target) { UseShellExecute = true };

        // Chromium 系窗口被 SetParent 嵌成子窗口后会被自己的遮挡检测判为"被盖住"而停止渲染（黑屏），
        // 需要 --disable-features=CalculateNativeWinOcclusion 关掉它；参数只对由 AgentHub 拉起的进程生效
        if (!string.IsNullOrWhiteSpace(Def.Args))
        {
            if (Path.GetExtension(target).Equals(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                Log("launch args ignored for .lnk (ShellExecute 不支持带参数): " + Def.Key);
            }
            else
            {
                psi.UseShellExecute = false;
                psi.Arguments = Def.Args;
                psi.WorkingDirectory = Path.GetDirectoryName(target) ?? "";
            }
        }

        using var proc = Process.Start(psi);
        if (proc is null) return null;
        try
        {
            // ShellExecute 启动 .lnk 可能返回 shell 进程，校验进程名后再记为归属
            return string.Equals(proc.ProcessName, Def.ProcessName, StringComparison.OrdinalIgnoreCase)
                ? proc.Id
                : null;
        }
        catch { return null; }
    }

    private bool ProcessAlive(int pid)
    {
        if (pid <= 0) return false;
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited &&
                   string.Equals(p.ProcessName, Def.ProcessName, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    // 已记录归属 PID 时只在该进程内等窗口，避免本宿主拉起的进程尚未出窗时误接管用户既有实例
    private HashSet<uint> CandidatePids()
    {
        if (OwnedPid.HasValue && ProcessAlive(OwnedPid.Value))
            return new HashSet<uint> { (uint)OwnedPid.Value };
        return TargetPids();
    }

    private IntPtr FindExistingWindow()
    {
        return PickWindow(CollectWindows(CandidatePids()));
    }

    private HashSet<uint> TargetPids()
    {
        var pids = new HashSet<uint>();
        foreach (var p in Process.GetProcessesByName(Def.ProcessName))
        {
            try { pids.Add((uint)p.Id); } catch { }
            finally { p.Dispose(); }
        }
        return pids;
    }

    private static List<IntPtr> CollectWindows(HashSet<uint> pids)
    {
        var found = new List<IntPtr>();
        Native.EnumWindows((h, _) =>
        {
            Native.GetWindowThreadProcessId(h, out var pid);
            if (!pids.Contains(pid)) return true;
            if (!Native.IsWindowVisible(h)) return true;
            if (Native.GetWindowTextLength(h) == 0) return true;
            if (IsClaimed(h)) return true;
            var ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
            if ((ex & Native.WS_EX_TOOLWINDOW) != 0) return true;
            found.Add(h);
            return true;
        }, IntPtr.Zero);
        return found;
    }

    // 候选打分：归属 PID > 标题相关度 > 面积；面积仅作兜底，避免多窗口应用接管错子窗
    private IntPtr PickWindow(List<IntPtr> windows)
    {
        if (windows.Count == 0) return IntPtr.Zero;

        var candidates = new List<(IntPtr Hwnd, uint Pid, string Title, long Area, int Score)>();
        var titleKey = (Def.Title ?? "").Replace(" ", "", StringComparison.OrdinalIgnoreCase);

        foreach (var h in windows)
        {
            if (!Native.GetWindowRect(h, out var r)) continue;
            Native.GetWindowThreadProcessId(h, out var pid);
            var area = (long)Math.Abs(r.Right - r.Left) * Math.Abs(r.Bottom - r.Top);
            var title = GetWindowTitle(h);
            var titleMatch = !string.IsNullOrEmpty(titleKey) &&
                             title.Replace(" ", "", StringComparison.OrdinalIgnoreCase)
                                  .Contains(titleKey, StringComparison.OrdinalIgnoreCase);
            var score = (OwnedPid.HasValue && pid == OwnedPid.Value ? 4 : 0) +
                        (titleMatch ? 2 : 0);
            candidates.Add((h, pid, title, area, score));
        }

        if (candidates.Count == 0) return IntPtr.Zero;

        // 稳定选择：同分保留先枚举到的窗口（EnumWindows 按 Z 序稳定）
        var best = candidates[0];
        var runnerUp = best;
        foreach (var c in candidates)
        {
            if (IsBetterCandidate(c, best))
            {
                runnerUp = best;
                best = c;
            }
            else if (IsBetterCandidate(c, runnerUp))
            {
                runnerUp = c;
            }
        }

        if (candidates.Count >= 2 && best.Score == runnerUp.Score)
        {
            Log($"PickWindow multi-candidate key={Def.Key} owned={OwnedPid} " +
                $"picked=[{best.Title} pid={best.Pid} area={best.Area}] " +
                $"runner-up=[{runnerUp.Title} pid={runnerUp.Pid} area={runnerUp.Area}]");
        }
        return best.Hwnd;
    }

    private static bool IsBetterCandidate(
        (IntPtr Hwnd, uint Pid, string Title, long Area, int Score) a,
        (IntPtr Hwnd, uint Pid, string Title, long Area, int Score) b)
        => a.Score != b.Score ? a.Score > b.Score : a.Area > b.Area;

    private static string GetWindowTitle(IntPtr h)
    {
        var len = Native.GetWindowTextLength(h);
        if (len <= 0) return "";
        var buf = new char[len + 1];
        return Native.GetWindowText(h, buf, buf.Length) > 0 ? new string(buf, 0, len) : "";
    }

    private async Task<IntPtr> WaitForWindowAsync(TimeSpan timeout, CancellationToken token)
    {
        var sw = Stopwatch.StartNew();
        long lastTick = 0;

        while (sw.Elapsed < timeout)
        {
            token.ThrowIfCancellationRequested();
            var hwnd = PickWindow(CollectWindows(CandidatePids()));
            if (hwnd != IntPtr.Zero)
            {
                // ShellExecute / 启动器场景下 LaunchProcess 可能拿不到目标 PID，用窗口所属 PID 兜底
                if (!OwnedPid.HasValue || !ProcessAlive(OwnedPid.Value))
                {
                    Native.GetWindowThreadProcessId(hwnd, out var pid);
                    if (pid != 0 && ProcessAlive((int)pid)) OwnedPid = (int)pid;
                }
                return hwnd;
            }

            if (sw.ElapsedMilliseconds - lastTick > 3000)
            {
                lastTick = sw.ElapsedMilliseconds;
                Status = $"启动中… 已等 {(int)sw.Elapsed.TotalSeconds}s（等窗口出现）";
                Changed?.Invoke();
            }

            await Task.Delay(350, token);
        }
        return IntPtr.Zero;
    }

    private async Task EmbedAsync(IntPtr hwnd, CancellationToken token)
    {
        // 入口先校验：取消与容器存活都必须早于任何窗口操作。
        // 否则「移除/编辑 Agent」与「等待窗口返回」竞态时，会对已 Dispose 的容器
        // 执行 SetParent —— 抛 ObjectDisposedException，或让用户窗口脱离父窗口后无法恢复
        token.ThrowIfCancellationRequested();
        if (Container.IsDisposed)
            throw new OperationCanceledException("容器已释放，取消嵌入");
        // Panel 句柄是惰性创建的：未 Visible 时 IsHandleCreated 为 false。
        // UpdatePanelVisibility 对未嵌入 Agent 置 Visible=false，导致句柄永不创建。
        // 嵌入前必须显式 CreateControl，否则下面 SetParent 会拿到 IntPtr.Zero
        // 临时置 Visible=true 确保句柄创建后不被 WinForms 布局引擎回收，
        // 嵌入完成后由 UpdatePanelVisibility 统一决策可见性
        Container.Visible = true;
        if (!Container.IsHandleCreated) Container.CreateControl();
        if (Container.IsDisposed || !Container.IsHandleCreated)
            throw new OperationCanceledException("容器已释放，取消嵌入");

        var parent = Native.GetParent(hwnd);
        if (parent != IntPtr.Zero) Native.SetParent(hwnd, IntPtr.Zero);

        // 最小化的窗口必须在成为子窗口之前先还原，否则 Electron 会渲染成黑块
        if (Native.IsIconic(hwnd) || Native.IsZoomed(hwnd))
        {
            Native.ShowWindow(hwnd, Native.SW_RESTORE);
            await Task.Delay(200, token);
        }
        token.ThrowIfCancellationRequested();
        if (!Native.IsWindow(hwnd)) throw new InvalidOperationException("目标窗口已关闭");

        if (!_styleCaptured)
        {
            _origStyle = Native.GetWindowLong(hwnd, Native.GWL_STYLE);
            _origExStyle = Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE);
            Native.GetWindowRect(hwnd, out _origRect);
            _styleCaptured = true;
        }

        long style = Native.GetWindowLong(hwnd, Native.GWL_STYLE);
        style &= ~(Native.WS_CAPTION | Native.WS_THICKFRAME | Native.WS_MINIMIZEBOX |
                   Native.WS_MAXIMIZEBOX | Native.WS_SYSMENU | Native.WS_POPUP);
        style |= Native.WS_CHILD;

        long ex = Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE);
        ex &= ~(Native.WS_EX_APPWINDOW | Native.WS_EX_STATICEDGE | Native.WS_EX_CLIENTEDGE);
        ex |= Native.WS_EX_TOOLWINDOW;

        try
        {
            if (!Native.SetWindowLong(hwnd, Native.GWL_STYLE, style) ||
                !Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, ex))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "设置窗口样式失败");

            Native.SetParent(hwnd, Container.Handle);
            if (Native.GetParent(hwnd) != Container.Handle)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "设置父窗口失败");

            _lastW = -1;
            _lastH = -1;
            Window = hwnd;
            Claim(hwnd);

            if (!Native.SetWindowPos(hwnd, Native.HWND_TOP, 0, 0,
                    Math.Max(1, Container.ClientSize.Width), Math.Max(1, Container.ClientSize.Height),
                    Native.SWP_FRAMECHANGED | Native.SWP_SHOWWINDOW))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "设置窗口位置失败");

            Native.ShowWindow(hwnd, Native.SW_RESTORE);
            DisableBlackFrame(hwnd);
            ResizeChild();
            ForceRepaint();
            CalibrateFrameInset();
        }
        catch
        {
            // 任一步失败都要回滚，避免「显示已接管」但窗口未嵌入、句柄还被 Claimed 占住
            try
            {
                if (_styleCaptured)
                {
                    Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, _origExStyle);
                    Native.SetWindowLong(hwnd, Native.GWL_STYLE, _origStyle);
                }
                Native.SetParent(hwnd, IntPtr.Zero);
            }
            catch { }
            if (Window == hwnd)
            {
                Unclaim(hwnd);
                Window = IntPtr.Zero;
                _styleCaptured = false;
            }
            throw;
        }
    }

    public void MoveTo(Control parent)
    {
        if (parent == null) return;
        if (ReferenceEquals(parent, Container)) return;
        if (ReferenceEquals(Container.Parent, parent)) return;

        var targetChain = Chain(parent);
        var ownChain = Chain(Container);

        try
        {
            if (Container.Parent != null) Container.Parent = null;
            parent.Controls.Add(Container);
        }
        catch (Exception ex)
        {
            Log("MoveTo target=[ " + targetChain + " ] container=[ " + ownChain + " ] " + ex.GetType().Name);
            return;
        }

        Container.Dock = DockStyle.Fill;
        // 可见性由 MainForm.UpdatePanelVisibility 统一决策，避免两处争抢
        Container.BringToFront();
        _lastW = -1;
        _lastH = -1;

        if (Embedded)
        {
            Container.CreateControl();
            AttachToContainer();

            // 重设父级会重建容器句柄，延后一帧再挂一次，避免子窗口挂在已销毁的句柄上
            if (Container.IsDisposed || !Container.IsHandleCreated) return;
            try
            {
                Container.BeginInvoke(new Action(() =>
                {
                    if (Container.IsDisposed || !Container.IsHandleCreated) return;
                    if (Embedded)
                    {
                        AttachToContainer();
                        Native.ShowWindow(Window, Native.SW_SHOW);
                        ForceRepaint();
                    }
                }));
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }
    }

    private void AttachToContainer()
    {
        if (!Embedded || Container.IsDisposed || !Container.IsHandleCreated) return;
        Native.SetParent(Window, Container.Handle);
        if (Native.GetParent(Window) != Container.Handle)
        {
            Log("AttachToContainer failed: GetParent != Container.Handle");
            return;
        }
        if (!Native.SetWindowPos(Window, Native.HWND_TOP, 0, 0,
                Math.Max(1, Container.ClientSize.Width), Math.Max(1, Container.ClientSize.Height),
                Native.SWP_FRAMECHANGED | Native.SWP_SHOWWINDOW))
            Log("AttachToContainer failed: SetWindowPos error=" + Marshal.GetLastWin32Error());
    }

    private static string Chain(Control? c)
    {
        var parts = new List<string>();
        while (c != null && parts.Count < 10)
        {
            parts.Add(c.GetType().Name + "#" + c.Name);
            c = c.Parent;
        }
        return string.Join(" > ", parts);
    }

    private static void Log(string message) => CrashLog.Write("HOST", message);

    public void ForceRepaint()
    {
        if (!Embedded) return;
        var w = Math.Max(1, Container.ClientSize.Width);
        var h = Math.Max(1, Container.ClientSize.Height);
        // 重绘时也要保留 CalibrateFrameInset 算出的裁剪偏移。此前这里重置为
        // (0, 0, w, h)，会立刻撤销黑边补偿；ResizeChild 的尺寸缓存又会跳过复位。
        ApplyChildBounds(w, h);
        Native.RedrawWindow(Window, IntPtr.Zero, IntPtr.Zero,
            Native.RDW_INVALIDATE | Native.RDW_ALLCHILDREN | Native.RDW_UPDATENOW | Native.RDW_FRAME);
    }

    // Chromium 系自绘边框窗口被嵌成子窗口后，其保留的不可见 resize 边距与 Win11 圆角/阴影区域
    // 无法透明渲染，会显示为四周黑条。关掉 DWM 非客户区渲染与圆角，再微调 1px 触发其重算客户区。
    private static void DisableBlackFrame(IntPtr hwnd)
    {
        var ncrp = Native.DWMNCRP_DISABLED;
        _ = Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_NCRENDERING_POLICY, ref ncrp, sizeof(int));
        var corner = Native.DWMWCP_DONOTROUND;
        _ = Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));

        Native.GetWindowRect(hwnd, out var rc);
        var w = Math.Max(1, rc.Right - rc.Left);
        var h = Math.Max(1, rc.Bottom - rc.Top);
        Native.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, w + 1, h + 1,
            Native.SWP_NOMOVE | Native.SWP_NOZORDER);
        Native.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, w, h,
            Native.SWP_NOMOVE | Native.SWP_NOZORDER | Native.SWP_FRAMECHANGED);
    }

    // ===== 黑帧检测：抓帧在后台线程，重挂等窗口操作留在 UI 线程 =====
    //
    // PrintWindow 会同步等待目标窗口完成整窗 GPU 回读，放在 UI 线程执行会直接卡住主界面
    // （每 Agent 每 8s 一次，多窗口同屏时负载叠加）。因此把检测拆成两段：
    //   后台线程：PrintWindow + 网格采样（纯 Win32 / 位图运算）
    //   UI 线程  ：Detach / Embed / ForceRepaint 等窗口与控件操作
    // 后台线程不得直接读 WinForms 控件（Container.ClientSize 等），故由 UI 线程先固化快照。

    private readonly record struct FrameSnapshot(IntPtr Hwnd, int Width, int Height)
    {
        public bool IsValid => Hwnd != IntPtr.Zero && Width > 1 && Height > 1;
    }

    private readonly record struct FrameVerdict(bool Broken, bool Black);

    private readonly record struct FrameCapture(FrameSnapshot Snapshot, FrameVerdict Verdict);

    /// <summary>UI 线程：固化抓帧所需的窗口句柄与容器尺寸快照（后台线程不得直接读控件）。</summary>
    private bool TrySnapshotFrame(out FrameSnapshot snap)
    {
        snap = default;
        if (!Embedded) return false;
        var w = Math.Max(1, Container.ClientSize.Width);
        var h = Math.Max(1, Container.ClientSize.Height);
        if (w <= 1 || h <= 1) return false;
        snap = new FrameSnapshot(Window, w, h);
        return snap.Hwnd != IntPtr.Zero;
    }

    /// <summary>
    /// 后台线程：抓帧并判定是否整帧同色（Electron 渲染卡死的黑屏 / 渲染进程崩溃的白屏）。
    /// 用 PrintWindow(PW_RENDERFULLCONTENT) 抓 GPU 合成后的内容，LockBits 后网格采样；
    /// 全部采样点同为纯黑或纯白才算异常帧，黑白混杂或有色内容都视为正常。
    /// 只使用传入的快照，不触碰任何 WinForms 控件。
    /// </summary>
    private static FrameVerdict InspectFrame(FrameSnapshot snap)
    {
        if (!snap.IsValid) return new FrameVerdict(false, true);
        var w = snap.Width;
        var h = snap.Height;

        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        bool ok;
        using (var g = Graphics.FromImage(bmp))
        {
            var hdc = g.GetHdc();
            try { ok = Native.PrintWindow(snap.Hwnd, hdc, Native.PW_RENDERFULLCONTENT); }
            finally { g.ReleaseHdc(hdc); }
        }
        // 抓取失败时位图是未初始化的全零内存，绝不能当作黑帧
        if (!ok) return new FrameVerdict(false, true);

        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            const int step = 24; // 网格采样间距，留 8px 边距避开圆角/阴影
            bool decided = false, isWhite = false;
            for (var y = 8; y < h - 8; y += step)
            {
                var row = data.Scan0 + y * data.Stride;
                for (var x = 8; x < w - 8; x += step)
                {
                    var off = x * 4;
                    int b = Marshal.ReadByte(row, off);
                    int gch = Marshal.ReadByte(row, off + 1);
                    int r = Marshal.ReadByte(row, off + 2);
                    int a = Marshal.ReadByte(row, off + 3);
                    if (a == 0) continue; // 透明采样点（圆角等）不参与判定

                    bool white = r >= 250 && gch >= 250 && b >= 250;
                    if (!white && (r > 6 || gch > 6 || b > 6)) return new FrameVerdict(false, true); // 有正常内容
                    if (!decided) { decided = true; isWhite = white; }
                    else if (isWhite != white) return new FrameVerdict(false, true); // 黑白混杂 = 已渲染的 UI
                }
            }
            if (!decided) return new FrameVerdict(false, true); // 窗口太小没有有效采样点
            return new FrameVerdict(true, !isWhite);
        }
        finally { bmp.UnlockBits(data); }
    }

    /// <summary>
    /// 发起一次抓帧：UI 线程取快照 → 后台线程抓帧与判定。
    /// 同一时刻只允许一轮在飞：抓帧若因机器繁忙超过限频间隔，下一轮定时器会重入，
    /// 两个 PrintWindow 打在同一窗口上会与重挂动作互相踩。
    /// </summary>
    private async Task<FrameCapture?> CaptureFrameAsync(CancellationToken token = default)
    {
        // 用 Interlocked 做「占位-释放」：抓帧可能从不同线程进入，必须保证只有一轮在飞
        if (Interlocked.CompareExchange(ref _frameCheckRunning, 1, 0) != 0) return null;
        FrameSnapshot snap;
        try
        {
            if (!TrySnapshotFrame(out snap)) return null;
            var verdict = await Task.Run(() => InspectFrame(snap), token);
            return new FrameCapture(snap, verdict);
        }
        finally
        {
            Interlocked.Exchange(ref _frameCheckRunning, 0);
        }
    }

    /// <summary>
    /// 重挂等窗口操作必须回到 UI 线程：SetParent / Container.Handle 等 WinForms 与窗口句柄操作
    /// 在非 UI 线程执行会引发跨线程访问问题或句柄状态竞争。
    /// 本项目的调用点（定时器 / 菜单 / chip 事件）本就在 UI 线程，await 后由
    /// WinForms SynchronizationContext 切回；这里再显式校验一次，防止将来新增调用点从后台线程进入。
    /// </summary>
    private bool EnsureOnUiThread(string action)
    {
        try
        {
            // 句柄未创建时 InvokeRequired 恒返回 false（没有窗口句柄可比较线程），
            // 会被误判成「已在 UI 线程」而放行。按「无法确认即拒绝」处理：
            // 容器句柄未创建时本就做不了 Detach/Embed 这类控件操作。
            if (!Container.IsHandleCreated)
            {
                Log("跳过「" + action + "」：容器句柄尚未创建，无法确认在 UI 线程（" + Def.Key + "）");
                return false;
            }
            if (Container.InvokeRequired)
            {
                Log("跳过「" + action + "」：当前不在 UI 线程（" + Def.Key + "）");
                return false;
            }
            return true;
        }
        catch
        {
            // 容器已释放等异常：视为不可安全执行
            return false;
        }
    }

    // 黑帧检测/重挂阈值集中定义：启动挂载路径与闲置看门狗共用，避免魔法数字散落、便于调参与文档对齐
    private static class FrameRecovery
    {
        public const int MountFramePollMs = 400;         // 挂载后首帧轮询间隔（抓到内容帧立即继续）
        public const int MountFrameTimeoutMs = 4_000;    // 挂载后首帧轮询超时，超时按最后一帧判定
        public const int DetachSettleDelayMs = 300;      // 脱离后等待窗口恢复稳定
        public const int PostRemountObserveMs = 800;     // 重挂后二次观测等待
        public const int IdleCheckIntervalMs = 8_000;    // 闲置看门狗两次抓帧最小间隔
        public const int IdleConfirmChecks = 3;          // 连续异常帧确认次数，避免瞬时异常误判
        public const int IdleRemountCooldownMs = 30_000; // 两次自动重挂最小间隔（冷却）
        public const int MaxIdleRemounts = 3;            // 连续自动重挂上限
    }

    private int _blackStreak;
    private long _lastBlackCheck;
    private long _lastRemountTick;
    private int _remountCount;
    private bool _remounting;
    private bool _remountCapNotified;
    // 抓帧在后台线程执行期间置位，防止下一轮定时器重入导致两个 PrintWindow 打在同一窗口上
    // （Interlocked 访问，可能来自不同线程）
    private int _frameCheckRunning;
    // 黑帧自动恢复观测：累计尝试次数与"重挂后仍黑帧"次数，写日志供事后评估恢复有效率
    // （借鉴 Lume presentation_recovery：恢复动作要可观测，而不是盲重试）
    private int _embedRecoveryAttempts;
    private int _embedRecoveryFailures;

    // 运行期异常帧看门狗：长时间闲置后 Chromium 可能停渲染整块变黑，渲染进程崩溃则整块变白。
    // 由主窗体定时器低频调用；连续 IdleConfirmChecks 次确认异常才自动重挂一次，
    // 带 IdleRemountCooldownMs 冷却与 MaxIdleRemounts 次数上限防抖。
    public async Task CheckIdleBlackFrameAsync()
    {
        if (!Embedded || Starting || _remounting) return;
        if (Container.Visible == false) return;

        var now = Environment.TickCount64;
        if (now - _lastBlackCheck < FrameRecovery.IdleCheckIntervalMs) return;
        _lastBlackCheck = now;

        // 抓帧在后台线程执行（PrintWindow 同步等待目标窗口回读，UI 线程执行会卡界面）。
        // 快照在 UI 线程取，await 后回到 UI 线程继续做状态判断与重挂
        var capture = await CaptureFrameAsync();
        if (capture is null) return;
        var black = capture.Value.Verdict.Black;

        if (!capture.Value.Verdict.Broken)
        {
            _blackStreak = 0;
            _remountCount = 0; // 恢复正常后重新计数
            _remountCapNotified = false;
            return;
        }
        _blackStreak++;
        if (_blackStreak < FrameRecovery.IdleConfirmChecks) return;
        // 上限判断先于冷却判断：第 3 次重挂后若连续确认仍异常，立即提示用户，不再白等一个冷却周期
        if (_remountCount >= FrameRecovery.MaxIdleRemounts)
        {
            // 渲染进程真崩了重挂也救不活，停止自动循环，交给用户手动重启（只提示一次，避免每轮定时器重复刷状态）
            _blackStreak = 0;
            if (!_remountCapNotified)
            {
                _remountCapNotified = true;
                Log("连续自动重挂 " + _remountCount + " 次后仍为异常帧，停止自动重连，等待手动重启: " + Def.Key);
                Status = "多次自动重连后仍是" + (black ? "黑屏" : "白屏") + "，请右键「重启」该 Agent";
                Changed?.Invoke();
            }
            return;
        }
        if (now - _lastRemountTick < FrameRecovery.IdleRemountCooldownMs) return;

        _blackStreak = 0;
        _lastRemountTick = now;
        _remounting = true;
        _remountCount++;
        _embedRecoveryAttempts++;
        try
        {
            // 重挂要在 UI 线程做（Detach / EmbedAsync 操作窗口与控件）
            if (!EnsureOnUiThread("闲置期自动重挂")) return;

            Log("闲置期检测到" + (black ? "黑" : "白") + "帧，自动重挂一次: " + Def.Key +
                "（本会话第 " + _embedRecoveryAttempts + " 次，此前失败 " + _embedRecoveryFailures +
                " 次，连续自动重挂 " + _remountCount + "/" + FrameRecovery.MaxIdleRemounts + "）");
            Status = "检测到" + (black ? "黑屏" : "白屏") + "，自动重连…";
            Changed?.Invoke();

            var remountHwnd = Window;
            if (!Embedded || Window != remountHwnd) return; // 用户动作（重启/关闭）已改变挂载状态
            Detach();
            await Task.Delay(FrameRecovery.DetachSettleDelayMs);
            await EmbedAsync(remountHwnd, CancellationToken.None);
            State = AgentState.Attached;
            Status = "已接管";
            ForceRepaint();

            // 重挂后再观测一次：仍黑则记为恢复失败（Lume：恢复必须可观测）
            await Task.Delay(FrameRecovery.PostRemountObserveMs);
            var after = await CaptureFrameAsync();
            if (after is not null && after.Value.Verdict.Broken && after.Value.Verdict.Black)
            {
                _embedRecoveryFailures++;
                Log("自动重挂后仍为异常帧（累计失败 " + _embedRecoveryFailures + "/" +
                    _embedRecoveryAttempts + " 次）: " + Def.Key);
            }
        }
        catch (Exception ex)
        {
            Log("闲置期自动重挂失败: " + Def.Key + " - " + ex.Message);
            State = ProcessRunning ? AgentState.Running : AgentState.Stopped;
            Status = "自动重连失败，可右键「重连」再试";
        }
        finally
        {
            _remounting = false;
            Changed?.Invoke();
        }
    }

    public void Show(bool visible)
    {
        if (!Embedded) return;
        Native.ShowWindow(Window, visible ? Native.SW_SHOW : Native.SW_HIDE);
        if (visible)
        {
            ResizeChild();
            Native.BringWindowToTop(Window);
        }
    }

    public void ResizeChild()
    {
        if (!Embedded) return;

        var w = Math.Max(1, Container.ClientSize.Width);
        var h = Math.Max(1, Container.ClientSize.Height);
        if (w == _lastW && h == _lastH) return;

        _lastW = w;
        _lastH = h;
        ApplyChildBounds(w, h);
    }

    // 子窗口定位：按校准出的黑边厚度向左/上偏移、向右/下扩宽，把黑边推到容器裁剪区外
    private void ApplyChildBounds(int w, int h)
    {
        if (!Native.MoveWindow(Window, -_insL, -_insT, w + _insL + _insR, h + _insT + _insB, true))
            Log("MoveWindow failed, error=" + Marshal.GetLastWin32Error());
    }

    // 自适应黑边补偿：Chromium 自绘边框窗口被嵌入后，其不可见 resize 边距会被画成纯黑条。
    // 抓帧后从四边向内扫描首个非纯黑采样点得到黑边厚度；随后所有子窗口定位按此扩展。
    // 深色主题整帧皆暗时扫描不到边界，得到 0 补偿，无副作用。
    public void CalibrateFrameInset()
    {
        if (!Embedded) return;

        try
        {
            var frameWidth = Math.Max(1, Container.ClientSize.Width);
            var frameHeight = Math.Max(1, Container.ClientSize.Height);
            if (frameWidth < 64 || frameHeight < 64) return;

            // PrintWindow 对超出父容器的子窗口会返回裁剪后的内容，即使位图按
            // GetWindowRect 的完整尺寸创建也一样。先恢复标准位置取样，再在
            // finally 中恢复补偿，避免二次校准把已有的边距测成 0。
            if (!Native.MoveWindow(Window, 0, 0, frameWidth, frameHeight, true))
                return;

            using var bmp = new Bitmap(frameWidth, frameHeight, PixelFormat.Format32bppArgb);
            bool ok;
            using (var g = Graphics.FromImage(bmp))
            {
                var hdc = g.GetHdc();
                try { ok = Native.PrintWindow(Window, hdc, Native.PW_RENDERFULLCONTENT); }
                finally { g.ReleaseHdc(hdc); }
            }
            if (!ok) return;

            var data = bmp.LockBits(new Rectangle(0, 0, frameWidth, frameHeight), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                const int maxScan = 48; // 黑边通常 <=10px，留足余量

                bool AnyInk(int x, int y)
                {
                    var p = data.Scan0 + y * data.Stride + x * 4;
                    int b = Marshal.ReadByte(p);
                    int gch = Marshal.ReadByte(p, 1);
                    int r = Marshal.ReadByte(p, 2);
                    int a = Marshal.ReadByte(p, 3);
                    return a != 0 && (r > 6 || gch > 6 || b > 6);
                }
                int Scan(int x0, int y0, int dx, int dy, int len)
                {
                    for (var i = 0; i < len; i++)
                    {
                        var x = x0 + dx * i;
                        var y = y0 + dy * i;
                        // 沿边线扫一行/列，任一点有内容即认为该线不是黑边
                        var hit = false;
                        for (var k = 4; k < (dx == 0 ? frameWidth : frameHeight) - 4; k += 12)
                        {
                            if (AnyInk(dx == 0 ? k : x, dx == 0 ? y : k)) { hit = true; break; }
                        }
                        if (hit) return i;
                    }
                    return 0;
                }

                var t = Scan(0, 0, 0, 1, Math.Min(maxScan, frameHeight));
                var b = Scan(0, frameHeight - 1, 0, -1, Math.Min(maxScan, frameHeight));
                var l = Scan(0, 0, 1, 0, Math.Min(maxScan, frameWidth));
                var r = Scan(frameWidth - 1, 0, -1, 0, Math.Min(maxScan, frameWidth));

                // 其他边有黑边而顶边判 0：顶边多为深灰而非纯黑（深色主题边框色），
                // 采样首行像素颜色记入日志，供确认是否需要放宽阈值
                if (t == 0 && (b > 0 || l > 0 || r > 0))
                {
                    var samples = new List<string>();
                    for (var k = 4; k < Math.Min(frameWidth, 100) && samples.Count < 6; k += 12)
                    {
                        var p = data.Scan0 + k * 4; // 首行第 k 列
                        samples.Add(Marshal.ReadByte(p, 2) + "," + Marshal.ReadByte(p, 1) + "," + Marshal.ReadByte(p, 0));
                    }
                    Log("顶边未检出黑边，首行采样 RGB: " + string.Join(" | ", samples) + " - " + Def.Key);
                }

                var newT = Math.Min(t, 32);
                var newB = Math.Min(b, 32);
                var newL = Math.Min(l, 32);
                var newR = Math.Min(r, 32);
                if (newT != _insT || newB != _insB || newL != _insL || newR != _insR)
                {
                    _insT = newT;
                    _insB = newB;
                    _insL = newL;
                    _insR = newR;
                    Log("黑边补偿: " + Def.Key + $" T={_insT} B={_insB} L={_insL} R={_insR}");
                }
            }
            finally { bmp.UnlockBits(data); }
        }
        catch (Exception ex)
        {
            Log("CalibrateFrameInset failed: " + Def.Key + " - " + ex.Message);
        }
        finally
        {
            if (Embedded) ForceRepaint();
        }
    }

    public void FocusChild()
    {
        if (!Embedded) return;

        // SetFocus 只对同线程窗口有效，跨进程要临时挂线程输入队列
        var tid = Native.GetWindowThreadProcessId(Window, out _);
        var myTid = Native.GetCurrentThreadId();
        if (tid != 0 && tid != myTid)
        {
            if (Native.AttachThreadInput(myTid, tid, true))
            {
                try { Native.SetFocus(Window); }
                finally { Native.AttachThreadInput(myTid, tid, false); }
            }
        }
        else
        {
            Native.SetFocus(Window);
        }
    }

    public bool OwnsWindow(IntPtr hwnd)
    {
        if (!Embedded || hwnd == IntPtr.Zero) return false;
        return hwnd == Window || Native.IsChild(Window, hwnd);
    }

    public bool HasKeyboardFocus()
    {
        if (!Embedded) return false;
        var tid = Native.GetWindowThreadProcessId(Window, out _);
        if (tid == 0) return false;

        var info = new Native.GUITHREADINFO
        {
            cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.GUITHREADINFO>()
        };
        if (!Native.GetGUIThreadInfo(tid, ref info)) return false;

        var focus = info.hwndFocus;
        if (focus == IntPtr.Zero) return false;
        return focus == Window || Native.IsChild(Window, focus);
    }

    public void Detach()
    {
        if (!Embedded) return;
        var hwnd = Window;
        Unclaim(hwnd);

        Native.ShowWindow(hwnd, Native.SW_HIDE);
        Native.SetParent(hwnd, IntPtr.Zero);

        // 必须先恢复顶层样式，再 SetWindowPos(..., SWP_FRAMECHANGED)，让系统按顶层样式重算非客户区
        if (_styleCaptured)
        {
            Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, _origExStyle);
            Native.SetWindowLong(hwnd, Native.GWL_STYLE, _origStyle);
            _styleCaptured = false;
        }

        int w = Math.Max(600, _origRect.Right - _origRect.Left);
        int hh = Math.Max(400, _origRect.Bottom - _origRect.Top);
        Native.SetWindowPos(hwnd, IntPtr.Zero, _origRect.Left, _origRect.Top, w, hh,
            Native.SWP_NOZORDER | Native.SWP_FRAMECHANGED | Native.SWP_SHOWWINDOW);

        Window = IntPtr.Zero;
        _lastW = -1;
        _lastH = -1;
        State = ProcessRunning ? AgentState.Running : AgentState.Stopped;
        Status = "已脱离";
        Changed?.Invoke();
    }

    public void KillProcess()
    {
        // 只结束归属实例：本宿主拉起的 PID，或当前已接管的窗口所属 PID
        var pids = new HashSet<int>();
        if (OwnedPid.HasValue && ProcessAlive(OwnedPid.Value))
            pids.Add(OwnedPid.Value);

        if (Window != IntPtr.Zero)
        {
            Native.GetWindowThreadProcessId(Window, out var wpid);
            if (wpid != 0 && ProcessAlive((int)wpid))
                pids.Add((int)wpid);

            Unclaim(Window);
            Window = IntPtr.Zero;
        }
        _styleCaptured = false;
        _lastW = -1;
        _lastH = -1;

        if (pids.Count == 0)
        {
            // 非本宿主拉起且未接管的实例：不结束进程，只脱离，避免误杀用户会话
            State = ProcessRunning ? AgentState.Running : AgentState.Stopped;
            PendingConfirm = false;
            Status = "该实例非 AgentHub 拉起，已仅脱离，未结束进程";
            Changed?.Invoke();
            return;
        }

        foreach (var pid in pids)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                p.Kill(true);
            }
            catch { }
        }

        OwnedPid = null;
        State = AgentState.Stopped;
        PendingConfirm = false;
        Status = "已结束";
        Changed?.Invoke();
    }

    private bool? _runningCached;         // 最近一次快照结果
    private long _runningCachedTick;      // 快照时间，超时视为失效

    // 优先读 RefreshState 写入的快照（3s 内有效），过期才回退到进程枚举
    public bool ProcessRunning
    {
        get
        {
            if (_runningCached.HasValue && Environment.TickCount64 - _runningCachedTick < 3000)
                return _runningCached.Value;
            return TargetPids().Count > 0;
        }
    }

    public void RefreshState(bool? running = null)
    {
        if (running.HasValue)
        {
            _runningCached = running.Value;
            _runningCachedTick = Environment.TickCount64;
        }

        // 二次确认期间保持「再点一次打开」文案，避免被定时刷新覆盖；进程退出时解除确认态
        if (PendingConfirm)
        {
            if (running ?? ProcessRunning) return;
            PendingConfirm = false;
            State = AgentState.Stopped;
            Status = "未启动";
            return;
        }

        var isRunning = running ?? ProcessRunning;

        if (State == AgentState.Attached && !Embedded)
        {
            State = isRunning ? AgentState.Running : AgentState.Stopped;
            Status = isRunning ? "进程在跑，未接管" : "未启动";
        }
        else if (State == AgentState.Attached && !isRunning)
        {
            State = AgentState.Stopped;
            Status = "进程已退出";
        }
        else if (State == AgentState.Stopped && isRunning)
        {
            State = AgentState.Running;
            Status = "进程在跑，未接管";
        }
        else if (State == AgentState.Running && !isRunning)
        {
            State = AgentState.Stopped;
            Status = "未启动";
        }
    }
}
