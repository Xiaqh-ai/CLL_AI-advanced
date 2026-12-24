using System.Text.Json;

namespace AIIsland.Agent.Infrastructure;

/// <summary>负责读写 <see cref="AgentSettings"/>。</summary>
public sealed class AgentSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _filePath;

    public AgentSettingsStore(string configFolder)
    {
        try
        {
            Directory.CreateDirectory(configFolder);
        }
        catch
        {
            // 目录不可写时退化为内存设置，不影响插件其余功能。
        }

        _filePath = Path.Combine(configFolder, "agent-settings.json");
        Current = Load();
    }

    public AgentSettings Current { get; private set; }

    public void Save()
    {
        try
        {
            File.WriteAllText(_filePath, JsonSerializer.Serialize(Current, JsonOptions));
        }
        catch
        {
            // 保存失败不应打断对话。
        }
    }

    private AgentSettings Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return new AgentSettings();
            }

            var json = File.ReadAllText(_filePath);
            return JsonSerializer.Deserialize<AgentSettings>(json) ?? new AgentSettings();
        }
        catch
        {
            return new AgentSettings();
        }
    }
}
