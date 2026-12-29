using System.Text;
using System.Text.Json;

namespace AgentHub;

// 轻量界面状态（与 agents.json 分开，损坏时回退默认值）
internal sealed class UiState
{
    public string? SelectedKey { get; set; }
    public List<string> SplitKeys { get; set; } = new();
    public bool InSplit { get; set; }
    public int? X { get; set; }
    public int? Y { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }
    public bool Maximized { get; set; }

    public static UiState? Load()
    {
        try
        {
            if (!File.Exists(AppPaths.StatePath)) return null;
            return JsonSerializer.Deserialize<UiState>(File.ReadAllText(AppPaths.StatePath),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch { return null; }
    }

    public void Save()
    {
        try
        {
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });
            // 与 agents.json 同款原子写：tmp → main 一步完成替换，旧文件轮转为 .bak。
            // 复用 ConfigStore.SaveAtomic 保证「写一半被中断」不会留下半截 ui-state.json
            ConfigStore.SaveAtomic(AppPaths.StatePath, json + Environment.NewLine);
        }
        catch
        {
            // 界面状态丢失只影响下次启动的窗口位置/选中项，不该因此打扰用户；
            // 但仍写日志，便于事后定位（与 ConfigStore 的故障留痕口径一致）
            CrashLog.Write("STATE", "保存 ui-state.json 失败");
        }
    }
}
