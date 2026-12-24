namespace AIIsland.Agent.Infrastructure;

/// <summary>插件的配置目录。由插件入口构造并注册到容器，供各存储组件使用。</summary>
public sealed class PluginPaths
{
    public PluginPaths(string configFolder)
    {
        ConfigFolder = configFolder;

        try
        {
            Directory.CreateDirectory(configFolder);
        }
        catch
        {
            // 目录不可写时不影响插件其余功能。
        }
    }

    public string ConfigFolder { get; }

    public string Combine(string fileName) => Path.Combine(ConfigFolder, fileName);
}
