using System.Text.Json;
using AIIsland.Agent.Infrastructure;

namespace AIIsland.Agent.Services;

/// <summary>
/// 定时任务存储：把任务持久化到插件配置目录下的 <c>schedules.json</c>。
/// 所有公开成员都带锁，可被后台调度线程与 UI 线程同时访问；
/// 加载 / 保存失败只记录到内存状态，绝不抛异常。
/// </summary>
public sealed class ScheduleStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly object _gate = new();
    private readonly string _filePath;
    private readonly List<ScheduleJob> _jobs = new();

    public ScheduleStore(PluginPaths paths)
    {
        var folder = paths?.ConfigFolder;
        if (string.IsNullOrWhiteSpace(folder))
        {
            folder = AppContext.BaseDirectory;
        }

        _filePath = Path.Combine(folder, "schedules.json");
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch
        {
            // 目录不可写时退化为内存任务列表，不影响对话与调度。
        }

        Load();
        Current = this;
    }

    /// <summary>当前实例，供静态工具处理器（ToolCatalog）访问。尚未创建时为 null。</summary>
    public static ScheduleStore Current { get; private set; }

    /// <summary>
    /// 当前全部任务的快照。返回的是任务对象引用，请勿直接修改；
    /// 增删改请调用本类的 <see cref="Add"/> / <see cref="Remove(string)"/> / <see cref="SetEnabled"/>。
    /// </summary>
    public IReadOnlyList<ScheduleJob> Items
    {
        get
        {
            lock (_gate)
            {
                return _jobs.ToArray();
            }
        }
    }

    /// <summary>新增任务并立即保存。</summary>
    public ScheduleJob Add(ScheduleJob job)
    {
        if (job is null)
        {
            throw new ArgumentNullException(nameof(job));
        }

        lock (_gate)
        {
            _jobs.Add(job);
            SaveCore();
        }

        return job;
    }

    /// <summary>按名称或 id 删除任务并立即保存。</summary>
    public bool Remove(string idOrName)
    {
        lock (_gate)
        {
            var index = IndexOf(idOrName);
            if (index < 0)
            {
                return false;
            }

            _jobs.RemoveAt(index);
            SaveCore();
            return true;
        }
    }

    /// <summary>按名称或 id 删除任务，并返回被删除的任务。</summary>
    public bool Remove(string idOrName, out ScheduleJob removed)
    {
        lock (_gate)
        {
            var index = IndexOf(idOrName);
            if (index < 0)
            {
                removed = null;
                return false;
            }

            removed = _jobs[index];
            _jobs.RemoveAt(index);
            SaveCore();
            return true;
        }
    }

    /// <summary>按名称或 id 查找任务；找不到返回 null。</summary>
    public ScheduleJob Find(string idOrName)
    {
        lock (_gate)
        {
            var index = IndexOf(idOrName);
            return index < 0 ? null : _jobs[index];
        }
    }

    /// <summary>判断是否已有同名任务（忽略大小写）。</summary>
    public bool HasName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var key = name.Trim();
        lock (_gate)
        {
            return _jobs.Any(job => string.Equals(job.Name, key, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>启用或停用任务，并立即保存。</summary>
    public bool SetEnabled(string idOrName, bool enabled, out ScheduleJob job)
    {
        lock (_gate)
        {
            var index = IndexOf(idOrName);
            if (index < 0)
            {
                job = null;
                return false;
            }

            _jobs[index].Enabled = enabled;
            job = _jobs[index];
            SaveCore();
            return true;
        }
    }

    /// <summary>
    /// 记录一次执行：更新最近执行时间；一次性任务执行后自动停用。并立即保存。
    /// 调度器在成功、失败或异常时都应调用它，避免同一时刻被反复触发。
    /// </summary>
    public ScheduleJob MarkRun(string id)
    {
        lock (_gate)
        {
            var job = _jobs.FirstOrDefault(item =>
                string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
            if (job is null)
            {
                return null;
            }

            job.LastRunAt = DateTime.Now;

            var spec = job.Spec;
            if (spec is not null && spec.Kind == ScheduleKind.Once)
            {
                job.Enabled = false;
            }

            SaveCore();
            return job;
        }
    }

    /// <summary>把当前任务列表写入磁盘。失败时静默忽略。</summary>
    public void Save()
    {
        lock (_gate)
        {
            SaveCore();
        }
    }

    private int IndexOf(string idOrName)
    {
        if (string.IsNullOrWhiteSpace(idOrName))
        {
            return -1;
        }

        var key = idOrName.Trim();
        for (var i = 0; i < _jobs.Count; i++)
        {
            var job = _jobs[i];
            if (job is null)
            {
                continue;
            }

            if (string.Equals(job.Id, key, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(job.Name, key, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return;
            }

            var json = File.ReadAllText(_filePath);
            var jobs = JsonSerializer.Deserialize<List<ScheduleJob>>(json, JsonOptions);
            if (jobs is null)
            {
                return;
            }

            foreach (var job in jobs)
            {
                if (job is null)
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(job.Id))
                {
                    job.Id = Guid.NewGuid().ToString("N");
                }

                if (job.Name is null)
                {
                    job.Name = string.Empty;
                }

                if (job.When is null)
                {
                    job.When = string.Empty;
                }

                if (job.Instruction is null)
                {
                    job.Instruction = string.Empty;
                }

                if (job.ProjectId is null)
                {
                    job.ProjectId = string.Empty;
                }

                if (job.ProjectName is null)
                {
                    job.ProjectName = string.Empty;
                }

                if (job.ProjectType is null)
                {
                    job.ProjectType = string.Empty;
                }

                if (job.CaslSource is null)
                {
                    job.CaslSource = string.Empty;
                }

                _jobs.Add(job);
            }
        }
        catch
        {
            // 文件损坏或被占用时从空列表开始，不能影响插件启动。
            _jobs.Clear();
        }
    }

    private void SaveCore()
    {
        try
        {
            var json = JsonSerializer.Serialize(_jobs, JsonOptions);
            File.WriteAllText(_filePath, json);
        }
        catch
        {
            // 保存失败不应打断对话或调度，下次修改时会再次尝试。
        }
    }
}
