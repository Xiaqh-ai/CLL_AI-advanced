using System.Text.Json;
using AIIsland.Agent.Agent;
using AIIsland.Agent.Automation;
using AIIsland.Agent.Infrastructure;
using AIIsland.Agent.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using ClassIsland.Core;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Shared;

namespace AIIsland.Agent.Views;

/// <summary>展示并手动启用/停用所有 CASL 自动化任务的对话框。</summary>
public static class CaslTaskDialog
{
    public static async Task ShowAsync(Visual owner = null)
    {
        var ownerWindow = owner is not null ? TopLevel.GetTopLevel(owner) as Window : null;
        ownerWindow ??= AppBase.Current?.GetRootWindow();
        if (ownerWindow is null)
        {
            throw new InvalidOperationException("找不到可用的父窗口，无法打开 CASL 任务对话框。");
        }

        await new CaslTaskDialogWindow().ShowDialog(ownerWindow);
    }
}

/// <summary>CASL 任务管理窗口。任务读取复用 casl_list_tasks 工具，启停直接写入调度器/自动化配置。</summary>
public sealed class CaslTaskDialogWindow : Window
{
    private readonly ToggleSwitch _globalToggle;
    private readonly TextBlock _warning;
    private readonly Border _warningHost;
    private readonly WrapPanel _summaryChips;
    private readonly Button _refreshButton;
    private readonly TextBox _searchBox;
    private readonly ListBox _list;
    private readonly TextBlock _emptyListText;
    private Border _leftBorder;
    private Border _rightBorder;
    private readonly DockPanel _detailHeader;
    private readonly TextBlock _detailTitle;
    private readonly ToggleSwitch _taskToggle;
    private readonly StackPanel _metaPanel;
    private readonly DockPanel _sourceHeader;
    private readonly Border _sourceBorder;
    private readonly TextBox _sourceBox;
    private readonly Button _copyButton;
    private readonly StackPanel _detailEmpty;
    private readonly TextBlock _detailEmptyTitle;
    private readonly TextBlock _detailEmptyHint;

    private readonly List<CaslTaskViewItem> _allTasks = new();
    private List<CaslTaskViewItem> _filteredTasks = new();
    private CaslTaskViewItem _selectedTask;
    private string _selectedId;
    private bool _loading;
    private bool _syncingGlobalToggle;
    private bool _syncingTaskToggle;
    private bool _isDark;

    public CaslTaskDialogWindow()
    {
        Title = "CASL 自动化任务";
        Width = 1140;
        Height = 760;
        MinWidth = 940;
        MinHeight = 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        _globalToggle = new ToggleSwitch
        {
            Name = "CaslGlobalToggle",
            IsChecked = CaslFeatureState.IsEnabled,
            OnContent = "已启用",
            OffContent = "已禁用",
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(_globalToggle, "关闭后所有 CASL 时间与事件任务暂停执行，已有任务和脚本会保留");
        _globalToggle.IsCheckedChanged += async (_, _) => await OnGlobalToggleChangedAsync();

        _warning = new TextBlock
        {
            Name = "CaslTaskWarning",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap
        };
        _warningHost = new Border
        {
            Child = _warning,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8),
            Margin = new Thickness(0, 0, 0, 10),
            IsVisible = false
        };

        _summaryChips = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };

        _refreshButton = new Button
        {
            Content = "刷新",
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center
        };
        _refreshButton.Click += async (_, _) => await LoadAsync();

        _searchBox = new TextBox
        {
            Watermark = "搜索任务名、ID、引擎或触发器…",
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 8)
        };
        _searchBox.TextChanged += (_, _) => ApplyFilter();

        _list = new ListBox
        {
            Name = "CaslTaskList",
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            SelectionMode = SelectionMode.Single,
            IsVisible = false,
            ItemTemplate = new FuncDataTemplate<CaslTaskViewItem>((item, _) => BuildTaskRow(item))
        };
        _list.SelectionChanged += (_, _) =>
        {
            if (_list.SelectedItem is CaslTaskViewItem task)
            {
                ShowTask(task);
            }
        };

        _emptyListText = new TextBlock
        {
            Text = "正在读取 CASL 自动化任务…",
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.6,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(16)
        };

        _detailTitle = new TextBlock
        {
            Name = "CaslTaskTitle",
            FontSize = 19,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        _taskToggle = new ToggleSwitch
        {
            Name = "CaslTaskToggle",
            OnContent = "已启用",
            OffContent = "已停用",
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false,
            Margin = new Thickness(10, 0, 0, 0)
        };
        _taskToggle.IsCheckedChanged += async (_, _) => await OnTaskToggleChangedAsync();
        DockPanel.SetDock(_taskToggle, Dock.Right);
        _detailHeader = new DockPanel
        {
            LastChildFill = true,
            IsVisible = false
        };
        _detailHeader.Children.Add(_taskToggle);
        _detailHeader.Children.Add(_detailTitle);

        _metaPanel = new StackPanel
        {
            IsVisible = false,
            Margin = new Thickness(0, 10, 0, 4)
        };

        _copyButton = new Button
        {
            Content = "复制源码",
            FontSize = 11,
            Padding = new Thickness(9, 3),
            IsEnabled = false
        };
        _copyButton.Click += async (_, _) => await CopySourceAsync();
        DockPanel.SetDock(_copyButton, Dock.Right);
        _sourceHeader = new DockPanel
        {
            LastChildFill = true,
            IsVisible = false,
            Margin = new Thickness(0, 4, 0, 6)
        };
        _sourceHeader.Children.Add(_copyButton);
        _sourceHeader.Children.Add(new TextBlock
        {
            Text = "脚本源码",
            FontSize = 11,
            Opacity = 0.6,
            VerticalAlignment = VerticalAlignment.Center
        });

        _sourceBox = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Consolas, Cascadia Mono, Menlo, monospace"),
            FontSize = 12,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(12),
            Text = string.Empty
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(_sourceBox, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(_sourceBox, ScrollBarVisibility.Auto);
        _sourceBorder = new Border
        {
            Child = _sourceBox,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(0),
            IsVisible = false
        };

        _detailEmptyTitle = new TextBlock
        {
            FontSize = 16,
            FontWeight = FontWeight.SemiBold,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        };
        _detailEmptyHint = new TextBlock
        {
            FontSize = 12,
            Opacity = 0.6,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 380
        };
        _detailEmpty = new StackPanel
        {
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            IsVisible = true
        };
        _detailEmpty.Children.Add(_detailEmptyTitle);
        _detailEmpty.Children.Add(_detailEmptyHint);
        SetEmptyDetail("正在读取…", "正在从 Agent 调度器与 ClassIsland 自动化读取任务。");

        Opened += async (_, _) =>
        {
            ApplyTheme();
            await LoadAsync();
        };
        KeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape && !_loading)
            {
                Close();
                args.Handled = true;
            }
        };

        Content = BuildLayout();
    }

    private Control BuildLayout()
    {
        var titleStack = new StackPanel { Spacing = 1 };
        titleStack.Children.Add(new TextBlock
        {
            Text = "CASL 自动化任务",
            FontSize = 22,
            FontWeight = FontWeight.SemiBold
        });
        titleStack.Children.Add(new TextBlock
        {
            Text = "查看由脚本驱动的时间任务与 ClassIsland 自动化；可单独启用或停用某个任务。",
            FontSize = 12,
            Opacity = 0.65,
            TextWrapping = TextWrapping.Wrap
        });
        titleStack.Children.Add(_summaryChips);

        var globalPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };
        globalPanel.Children.Add(new TextBlock
        {
            Text = "总开关",
            FontSize = 12,
            Opacity = 0.65,
            VerticalAlignment = VerticalAlignment.Center
        });
        globalPanel.Children.Add(_globalToggle);
        var controls = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Top
        };
        controls.Children.Add(globalPanel);
        controls.Children.Add(_refreshButton);

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        header.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        Grid.SetColumn(titleStack, 0);
        Grid.SetColumn(controls, 1);
        titleStack.Margin = new Thickness(0, 0, 16, 0);
        header.Children.Add(titleStack);
        header.Children.Add(controls);

        var leftGrid = new Grid();
        leftGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        leftGrid.RowDefinitions.Add(new RowDefinition(new GridLength(1, GridUnitType.Star)));
        Grid.SetRow(_searchBox, 0);
        Grid.SetRow(_list, 1);
        Grid.SetRow(_emptyListText, 1);
        leftGrid.Children.Add(_searchBox);
        leftGrid.Children.Add(_emptyListText);
        leftGrid.Children.Add(_list);
        _leftBorder = new Border
        {
            Child = leftGrid,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10)
        };

        var rightGrid = new Grid();
        rightGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        rightGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        rightGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        rightGrid.RowDefinitions.Add(new RowDefinition(new GridLength(1, GridUnitType.Star)));
        Grid.SetRow(_detailHeader, 0);
        Grid.SetRow(_metaPanel, 1);
        Grid.SetRow(_sourceHeader, 2);
        Grid.SetRow(_sourceBorder, 3);
        Grid.SetRow(_detailEmpty, 0);
        Grid.SetRowSpan(_detailEmpty, 4);
        rightGrid.Children.Add(_detailHeader);
        rightGrid.Children.Add(_metaPanel);
        rightGrid.Children.Add(_sourceHeader);
        rightGrid.Children.Add(_sourceBorder);
        rightGrid.Children.Add(_detailEmpty);
        _rightBorder = new Border
        {
            Child = rightGrid,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16),
            Margin = new Thickness(14, 0, 0, 0)
        };

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(400)));
        body.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        Grid.SetColumn(_leftBorder, 0);
        Grid.SetColumn(_rightBorder, 1);
        body.Children.Add(_leftBorder);
        body.Children.Add(_rightBorder);

        var closeButton = new Button
        {
            Content = "关闭",
            FontSize = 12,
            MinWidth = 72,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        closeButton.Click += (_, _) => Close();
        var bottom = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(closeButton, Dock.Right);
        bottom.Children.Add(closeButton);
        bottom.Children.Add(new TextBlock
        {
            Text = "任务由 AI 的 casl_* 工具创建；这里可手动启用/停用任务或切换全局开关。",
            FontSize = 11,
            Opacity = 0.55,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 12, 0)
        });

        var root = new Grid { Margin = new Thickness(22) };
        root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        root.RowDefinitions.Add(new RowDefinition(new GridLength(1, GridUnitType.Star)));
        root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        Grid.SetRow(header, 0);
        Grid.SetRow(_warningHost, 1);
        Grid.SetRow(body, 2);
        Grid.SetRow(bottom, 3);
        root.Children.Add(header);
        root.Children.Add(_warningHost);
        root.Children.Add(body);
        root.Children.Add(bottom);
        return root;
    }

    private void ApplyTheme()
    {
        _isDark = ActualThemeVariant == ThemeVariant.Dark;
        Background = Brush(_isDark ? "#1E1E1E" : "#F5F5F5");
        var card = Brush(_isDark ? "#2A2A2A" : "#FFFFFF");
        var border = Brush(_isDark ? "#3C3C3C" : "#E5E5E5");
        _leftBorder.Background = card;
        _leftBorder.BorderBrush = border;
        _rightBorder.Background = card;
        _rightBorder.BorderBrush = border;
        _sourceBorder.Background = Brush(_isDark ? "#202020" : "#F8F8F8");
        _sourceBorder.BorderBrush = border;
        _searchBox.Background = Brush(_isDark ? "#303030" : "#FFFFFF");
        _searchBox.BorderBrush = border;
        _warningHost.Background = Brush(_isDark ? "#33B26A00" : "#1FB26A00");
        _warningHost.BorderBrush = Brush(_isDark ? "#66D18B00" : "#55B26A00");
        _warning.Foreground = Brush(_isDark ? "#FFC857" : "#7A4D00");
    }

    private Control BuildTaskRow(CaslTaskViewItem task)
    {
        // ListBox 在换 ItemsSource / 回收容器时可能用 null 调用模板；返回空占位，避免 NRE。
        if (task is null)
        {
            return new Border { Height = 0 };
        }

        var engineAccent = EngineColor(task.Engine);
        var statusColor = task.Enabled ? EnabledColor : DisabledColor;

        var statusPill = new Border
        {
            Background = Tint(statusColor, _isDark ? 42 : 28),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(8, 2),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Name = "CaslTaskStatus",
                Text = task.StatusText,
                FontSize = 10.5,
                Foreground = Brush(statusColor)
            }
        };
        DockPanel.SetDock(statusPill, Dock.Right);
        var nameRow = new DockPanel { LastChildFill = true };
        nameRow.Children.Add(statusPill);
        nameRow.Children.Add(new TextBlock
        {
            Text = task.Name,
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        });

        var engine = new TextBlock
        {
            Text = task.EngineLabel,
            FontSize = 10.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brush(engineAccent),
            VerticalAlignment = VerticalAlignment.Top
        };
        var detail = new TextBlock
        {
            Text = task.CardDetail,
            FontSize = 11,
            Opacity = 0.72,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(6, 0, 0, 0)
        };
        var detailRow = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 4, 0, 0) };
        DockPanel.SetDock(engine, Dock.Left);
        detailRow.Children.Add(engine);
        detailRow.Children.Add(detail);

        var content = new StackPanel { Spacing = 0 };
        content.Children.Add(nameRow);
        content.Children.Add(detailRow);

        var accent = new Border
        {
            Width = 3,
            CornerRadius = new CornerRadius(1.5),
            Background = Brush(engineAccent),
            VerticalAlignment = VerticalAlignment.Stretch,
            Margin = new Thickness(0, 2, 10, 2)
        };
        var root = new Grid
        {
            Width = 330,
            Margin = new Thickness(2, 5, 2, 5)
        };
        root.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        root.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        Grid.SetColumn(accent, 0);
        Grid.SetColumn(content, 1);
        root.Children.Add(accent);
        root.Children.Add(content);
        return root;
    }

    private async Task LoadAsync()
    {
        if (_loading)
        {
            return;
        }

        _loading = true;
        _refreshButton.IsEnabled = false;
        _globalToggle.IsEnabled = false;
        _searchBox.IsEnabled = false;
        _warningHost.IsVisible = false;
        _summaryChips.Children.Clear();
        AddChip("正在读取…", AccentColor);
        _list.IsVisible = false;
        _emptyListText.IsVisible = true;
        _emptyListText.Text = "正在读取 CASL 自动化任务…";
        SetEmptyDetail("正在读取…", "正在从 Agent 调度器与 ClassIsland 自动化读取任务。");
        try
        {
            ToolCatalog catalog;
            try
            {
                catalog = IAppHost.TryGetService<ToolCatalog>() ?? new ToolCatalog();
            }
            catch
            {
                catalog = new ToolCatalog();
            }

            var tool = catalog.Find("casl_list_tasks");
            if (tool is null)
            {
                ShowLoadError("找不到 casl_list_tasks 工具。");
                return;
            }

            var arguments = JsonSerializer.SerializeToElement(new { include_source = true });
            var outcome = await tool.Handler(arguments, CancellationToken.None);
            if (!outcome.Success)
            {
                ShowLoadError(outcome.Observation ?? "读取 CASL 任务失败。");
                return;
            }

            using var document = JsonDocument.Parse(outcome.Observation);
            var root = document.RootElement;
            var triggerNames = GetTriggerNames();
            var tasks = ParseTasks(root, triggerNames);
            var warnings = BuildWarnings(root);

            _allTasks.Clear();
            _allTasks.AddRange(tasks);
            _summaryChips.Children.Clear();
            var globalEnabled = GetBool(root, "casl_enabled");
            SetGlobalToggle(globalEnabled);
            SetWarnings(warnings);
            UpdateStats();
            ApplyFilter();
        }
        catch (Exception ex)
        {
            ShowLoadError(ex.Message);
        }
        finally
        {
            _loading = false;
            _refreshButton.IsEnabled = true;
            _globalToggle.IsEnabled = true;
            _searchBox.IsEnabled = true;
            _taskToggle.IsEnabled = !_loading && _selectedTask is not null && !_selectedTask.IsMixed;
        }
    }

    private void ApplyFilter()
    {
        var query = (_searchBox.Text ?? string.Empty).Trim();
        _filteredTasks = query.Length == 0
            ? _allTasks.ToList()
            : _allTasks.Where(task => Matches(task, query)).ToList();
        // 每次都用新的 List 实例，确保任务启停后的状态胶囊和列表及时重绘。
        _list.ItemsSource = _filteredTasks;
        if (_allTasks.Count == 0)
        {
            _list.IsVisible = false;
            _emptyListText.IsVisible = true;
            _emptyListText.Text = "还没有 CASL 自动化任务";
            _selectedId = null;
            SetEmptyDetail(
                "还没有 CASL 自动化任务",
                "让 AI 在「AI 智能助理」里描述一个自动化需求，例如“每节下课时如果下节是英语就切到 111”；创建成功后会显示在这里，也会出现在 casl_list_tasks 的结果里。");
            return;
        }

        if (_filteredTasks.Count == 0)
        {
            _list.IsVisible = false;
            _emptyListText.IsVisible = true;
            _emptyListText.Text = "没有匹配的任务";
            SetEmptyDetail("没有匹配的任务", "换一个关键词，或清空搜索框查看全部任务。");
            return;
        }

        _list.IsVisible = true;
        _emptyListText.IsVisible = false;
        var selected = _filteredTasks.FirstOrDefault(task => task.Id == _selectedId) ?? _filteredTasks[0];
        _list.SelectedItem = selected;
        ShowTask(selected);
    }

    private static bool Matches(CaslTaskViewItem task, string query)
    {
        return task.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               task.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               task.EngineLabel.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               task.CardDetail.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               task.TriggerText.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               task.ScheduleText.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void UpdateStats()
    {
        _summaryChips.Children.Clear();
        if (_allTasks.Count == 0)
        {
            AddChip("0 个任务", AccentColor);
            return;
        }

        AddChip($"全部 {_allTasks.Count}", AccentColor);
        AddChip($"Agent 调度器 {_allTasks.Count(task => task.Engine == "agent_scheduler")}", AgentColor);
        AddChip(
            $"ClassIsland 自动化 {_allTasks.Count(task => task.Engine == "classisland_automation")}",
            AutomationColor);
        var disabled = _allTasks.Count(task => !task.Enabled);
        if (disabled > 0)
        {
            AddChip($"已停用 {disabled}", DisabledColor);
        }
    }

    private void AddChip(string text, string colorHex)
    {
        _summaryChips.Children.Add(new Border
        {
            Background = Tint(colorHex, _isDark ? 42 : 26),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(9, 4),
            Margin = new Thickness(0, 0, 6, 6),
            Child = new TextBlock
            {
                Text = text,
                FontSize = 11,
                Foreground = Brush(colorHex)
            }
        });
    }

    private void ShowTask(CaslTaskViewItem task)
    {
        _selectedTask = task;
        _selectedId = task.Id;
        _detailEmpty.IsVisible = false;
        _detailHeader.IsVisible = true;
        _metaPanel.IsVisible = true;
        _sourceHeader.IsVisible = true;
        _sourceBorder.IsVisible = true;
        _detailTitle.Text = task.Name;

        _syncingTaskToggle = true;
        _taskToggle.IsVisible = true;
        _taskToggle.IsChecked = task.Enabled;
        _syncingTaskToggle = false;
        _taskToggle.IsEnabled = !task.IsMixed;
        ToolTip.SetTip(
            _taskToggle,
            task.IsMixed
                ? "这个工作流还包含非 CASL 行动；请到 ClassIsland 自动化设置里启用/停用或编辑它"
                : "启用或停用这个 CASL 任务");

        _metaPanel.Children.Clear();
        foreach (var row in task.BuildMetaRows())
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(82)));
            grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
            var label = new TextBlock
            {
                Text = row.Label,
                FontSize = 11,
                Opacity = 0.55,
                VerticalAlignment = VerticalAlignment.Top
            };
            var value = new TextBlock
            {
                Text = row.Value,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Top
            };
            Grid.SetColumn(label, 0);
            Grid.SetColumn(value, 1);
            grid.Children.Add(label);
            grid.Children.Add(value);
            _metaPanel.Children.Add(grid);
        }

        var source = string.IsNullOrWhiteSpace(task.Source) ? "（没有脚本源码）" : task.Source;
        _sourceBox.Text = source;
        _copyButton.IsEnabled = !string.IsNullOrWhiteSpace(task.Source);
    }

    private void SetEmptyDetail(string title, string hint)
    {
        _selectedTask = null;
        _detailHeader.IsVisible = false;
        _metaPanel.IsVisible = false;
        _sourceHeader.IsVisible = false;
        _sourceBorder.IsVisible = false;
        _taskToggle.IsVisible = false;
        _detailEmpty.IsVisible = true;
        _detailEmptyTitle.Text = title;
        _detailEmptyHint.Text = hint;
    }

    private void ShowLoadError(string error)
    {
        _allTasks.Clear();
        _filteredTasks = new List<CaslTaskViewItem>();
        _list.ItemsSource = null;
        _summaryChips.Children.Clear();
        AddChip("读取失败", WarningColor);
        _list.IsVisible = false;
        _emptyListText.IsVisible = true;
        _emptyListText.Text = "读取失败";
        SetWarning("无法读取 CASL 自动化任务：" + error);
        SetEmptyDetail("读取失败", "请确认 ClassIsland 已完成启动，然后点「刷新」重试。");
        _globalToggle.IsEnabled = true;
        SetGlobalToggle(CaslFeatureState.IsEnabled);
    }

    private void SetWarnings(IEnumerable<string> warnings)
    {
        var text = string.Join(Environment.NewLine, warnings.Where(line => !string.IsNullOrWhiteSpace(line)));
        _warning.Text = text;
        _warningHost.IsVisible = text.Length > 0;
    }

    private void SetWarning(string message)
    {
        _warning.Text = message;
        _warningHost.IsVisible = !string.IsNullOrWhiteSpace(message);
    }

    private void SetGlobalToggle(bool enabled)
    {
        _syncingGlobalToggle = true;
        _globalToggle.IsChecked = enabled;
        _syncingGlobalToggle = false;
    }

    private async Task OnGlobalToggleChangedAsync()
    {
        if (_syncingGlobalToggle || _loading)
        {
            return;
        }

        var enabled = _globalToggle.IsChecked == true;
        _globalToggle.IsEnabled = false;
        try
        {
            if (!CaslFeatureState.TrySetEnabled(enabled))
            {
                throw new InvalidOperationException("插件设置存储尚未就绪。");
            }

            await LoadAsync();
        }
        catch (Exception ex)
        {
            SetGlobalToggle(CaslFeatureState.IsEnabled);
            SetWarning("更新 CASL 全局开关失败：" + ex.Message);
        }
        finally
        {
            _globalToggle.IsEnabled = true;
        }
    }

    private async Task OnTaskToggleChangedAsync()
    {
        if (_syncingTaskToggle || _loading || _selectedTask is null)
        {
            return;
        }

        var task = _selectedTask;
        var enabled = _taskToggle.IsChecked == true;
        if (enabled == task.Enabled)
        {
            return;
        }

        _taskToggle.IsEnabled = false;
        try
        {
            var (success, error) = SetTaskEnabled(task, enabled);
            if (!success)
            {
                throw new InvalidOperationException(error ?? "更新任务状态失败。");
            }

            await LoadAsync();
        }
        catch (Exception ex)
        {
            _syncingTaskToggle = true;
            _taskToggle.IsChecked = task.Enabled;
            _syncingTaskToggle = false;
            SetWarning("更新任务状态失败：" + ex.Message);
        }
        finally
        {
            _taskToggle.IsEnabled = !_loading && _selectedTask is not null && !_selectedTask.IsMixed;
        }
    }

    private static (bool Success, string Error) SetTaskEnabled(CaslTaskViewItem task, bool enabled)
    {
        if (task.IsMixed)
        {
            return (false, "这个工作流还包含非 CASL 行动，请到 ClassIsland 自动化设置里启用/停用或编辑它。");
        }

        if (task.Engine == "agent_scheduler")
        {
            var store = ScheduleStore.Current;
            if (store is null)
            {
                return (false, "AIIsland Agent 调度器存储尚未就绪。");
            }

            return store.SetEnabled(task.Id, enabled, out _)
                ? (true, null)
                : (false, "找不到这个时间任务，可能已被其他操作删除。");
        }

        if (task.Engine == "classisland_automation")
        {
            var automation = ClassIslandBridge.Automation;
            if (automation is null)
            {
                return (false, "ClassIsland 自动化服务尚未就绪。");
            }

            if (!Guid.TryParse(task.Id, out var workflowId))
            {
                return (false, "任务 ID 不是有效的自动化工作流 GUID。");
            }

            try
            {
                var error = UiThread.Invoke(() =>
                {
                    var workflow = automation.Workflows.FirstOrDefault(item =>
                        item?.ActionSet is not null && item.ActionSet.Guid == workflowId);
                    if (workflow is null)
                    {
                        return "找不到这个自动化工作流，可能已被其他操作删除。";
                    }

                    if (workflow.ActionSet.ActionItems.Any(item =>
                            item is null ||
                            !string.Equals(item.Id, CaslRunAction.ActionId, StringComparison.OrdinalIgnoreCase)))
                    {
                        return "这个工作流还包含非 CASL 行动；请到 ClassIsland 自动化设置里启用/停用或编辑它。";
                    }

                    var previous = workflow.ActionSet.IsEnabled;
                    workflow.ActionSet.IsEnabled = enabled;
                    try
                    {
                        automation.SaveConfig($"CASL 任务{(enabled ? "启用" : "停用")}：{task.Name}");
                    }
                    catch (Exception ex)
                    {
                        workflow.ActionSet.IsEnabled = previous;
                        return "保存自动化配置失败：" + ex.Message;
                    }

                    return null;
                });

                return (error is null, error);
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        return (false, "不支持的任务引擎：" + task.Engine);
    }

    private async Task CopySourceAsync()
    {
        var text = _selectedTask?.Source;
        if (string.IsNullOrWhiteSpace(text))
        {
            SetWarning("这个任务没有可复制的源码。");
            return;
        }

        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is null)
            {
                SetWarning("当前窗口无法访问剪贴板。");
                return;
            }

            await clipboard.SetTextAsync(text);
            _copyButton.Content = "已复制";
            await Task.Delay(1200);
            _copyButton.Content = "复制源码";
        }
        catch (Exception ex)
        {
            SetWarning("复制源码失败：" + ex.Message);
        }
    }

    private static List<CaslTaskViewItem> ParseTasks(
        JsonElement root,
        IReadOnlyDictionary<string, string> triggerNames)
    {
        var tasks = new List<CaslTaskViewItem>();
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("tasks", out var taskArray) ||
            taskArray.ValueKind != JsonValueKind.Array)
        {
            return tasks;
        }

        foreach (var item in taskArray.EnumerateArray())
        {
            var engine = GetString(item, "engine") ?? string.Empty;
            var triggers = new List<string>();
            if (item.TryGetProperty("triggers", out var triggerArray) &&
                triggerArray.ValueKind == JsonValueKind.Array)
            {
                foreach (var trigger in triggerArray.EnumerateArray())
                {
                    var triggerId = GetString(trigger, "id") ?? string.Empty;
                    var cron = GetString(trigger, "cron");
                    var triggerName = triggerNames.TryGetValue(triggerId, out var name)
                        ? name
                        : triggerId;
                    if (!string.IsNullOrWhiteSpace(cron))
                    {
                        triggers.Add($"{triggerName}：{cron}");
                    }
                    else if (!string.IsNullOrWhiteSpace(triggerName))
                    {
                        triggers.Add(
                            triggerId.Length > 0 &&
                            !string.Equals(triggerName, triggerId, StringComparison.OrdinalIgnoreCase)
                                ? $"{triggerName}（{triggerId}）"
                                : triggerId);
                    }
                }
            }

            tasks.Add(new CaslTaskViewItem
            {
                Id = GetString(item, "id") ?? string.Empty,
                Name = GetString(item, "name") ?? "（未命名任务）",
                Engine = engine,
                Enabled = GetBool(item, "enabled"),
                Source = GetString(item, "source") ?? string.Empty,
                ScheduleText = GetString(item, "describe") ?? GetString(item, "when") ?? string.Empty,
                Next = GetString(item, "next") ?? string.Empty,
                LastRunAt = GetString(item, "last_run_at") ?? string.Empty,
                TriggerText = triggers.Count > 0 ? string.Join("；", triggers) : "（未读取到触发器）",
                IsConditionEnabled = GetBool(item, "is_condition_enabled"),
                IsMixed = GetBool(item, "is_mixed")
            });
        }

        return tasks;
    }

    private static List<string> BuildWarnings(JsonElement root)
    {
        var warnings = new List<string>();
        if (!GetBool(root, "casl_enabled"))
        {
            warnings.Add("CASL 全局开关已关闭：所有 CASL 时间与事件任务暂停执行，已有任务保留。可在顶部开关或设置页重新启用。");
        }

        if (!GetBool(root, "agent_scheduler_available"))
        {
            warnings.Add("AIIsland Agent 调度器尚未就绪，when 时间任务可能无法显示。");
        }

        if (!GetBool(root, "classisland_automation_available"))
        {
            warnings.Add("ClassIsland 自动化服务尚未就绪，cron / 事件触发器任务可能无法显示。");
        }
        else if (ClassIslandBridge.Settings?.IsAutomationEnabled == false)
        {
            warnings.Add("ClassIsland 自动化总开关已关闭，cron / 事件触发器任务暂时不会触发；when 时间任务不受影响。");
        }

        return warnings;
    }

    private static Dictionary<string, string> GetTriggerNames()
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var info in IAutomationService.RegisteredTriggers)
            {
                if (info is not null && !string.IsNullOrWhiteSpace(info.Id))
                {
                    names[info.Id] = string.IsNullOrWhiteSpace(info.Name) ? info.Id : info.Name;
                }
            }
        }
        catch
        {
            // 触发器清单不可用时退回显示 id。
        }

        return names;
    }

    private static string GetString(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty(name, out var value) ||
            value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString();
    }

    private static bool GetBool(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty(name, out var value))
        {
            return false;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.String => bool.TryParse(value.GetString(), out var parsed) && parsed,
            JsonValueKind.Number => value.TryGetInt32(out var number) && number != 0,
            _ => false
        };
    }

    private string AccentColor => _isDark ? "#60CDFF" : "#0078D4";

    private string AgentColor => _isDark ? "#60CDFF" : "#0078D4";

    private string AutomationColor => _isDark ? "#C6A0F6" : "#7B4FB3";

    private string EnabledColor => _isDark ? "#6CCB5F" : "#107C10";

    private string DisabledColor => _isDark ? "#A0A0A0" : "#7A7A7A";

    private string WarningColor => _isDark ? "#FFC857" : "#8A5A00";

    private string EngineColor(string engine)
    {
        return engine == "agent_scheduler" ? AgentColor : AutomationColor;
    }

    private static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));

    private static IBrush Tint(string hex, int alpha)
    {
        var color = Color.Parse(hex);
        return new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(alpha, 0, 255), color.R, color.G, color.B));
    }

    private sealed class CaslTaskViewItem
    {
        public string Id { get; init; } = string.Empty;

        public string Name { get; init; } = string.Empty;

        public string Engine { get; init; } = string.Empty;

        public bool Enabled { get; init; }

        public string Source { get; init; } = string.Empty;

        public string ScheduleText { get; init; } = string.Empty;

        public string Next { get; init; } = string.Empty;

        public string LastRunAt { get; init; } = string.Empty;

        public string TriggerText { get; init; } = string.Empty;

        public bool IsConditionEnabled { get; init; }

        public bool IsMixed { get; init; }

        public string StatusText => Enabled ? "已启用" : "已停用";

        public string EngineLabel => Engine switch
        {
            "agent_scheduler" => "Agent 调度器",
            "classisland_automation" => "ClassIsland 自动化",
            _ => string.IsNullOrWhiteSpace(Engine) ? "未知引擎" : Engine
        };

        public string CardDetail
        {
            get
            {
                if (Engine == "agent_scheduler")
                {
                    var schedule = string.IsNullOrWhiteSpace(ScheduleText) ? "未设置时间" : ScheduleText;
                    return Next.Length > 0 ? $"{schedule} · 下次 {Next}" : schedule;
                }

                if (Engine == "classisland_automation")
                {
                    return TriggerText;
                }

                return "—";
            }
        }

        public IReadOnlyList<(string Label, string Value)> BuildMetaRows()
        {
            var rows = new List<(string Label, string Value)>
            {
                ("任务 ID", Id),
                ("执行引擎", EngineLabel),
                ("状态", StatusText)
            };

            if (Engine == "agent_scheduler")
            {
                rows.Add(("时间规则", string.IsNullOrWhiteSpace(ScheduleText) ? "—" : ScheduleText));
                rows.Add(("下次触发", string.IsNullOrWhiteSpace(Next) ? "—" : Next));
                rows.Add(("上次触发", string.IsNullOrWhiteSpace(LastRunAt) ? "—" : LastRunAt));
            }
            else if (Engine == "classisland_automation")
            {
                rows.Add(("触发器", TriggerText));
                rows.Add(("原生条件", IsConditionEnabled
                    ? "已启用（条件与脚本内逻辑同时生效）"
                    : "未启用（条件写在 CASL 脚本内）"));
                if (IsMixed)
                {
                    rows.Add(("工作流提示", "还包含非 CASL 行动；请到 ClassIsland 自动化设置里启用/停用或编辑"));
                }
            }

            rows.Add(("脚本长度", $"{Source.Length} 字符"));
            return rows;
        }
    }
}
