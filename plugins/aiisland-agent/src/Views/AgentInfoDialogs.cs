using System.Text;
using AIIsland.Agent.Agent;
using AIIsland.Agent.Automation;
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
using ClassIsland.Shared;

namespace AIIsland.Agent.Views;

/// <summary>
/// 聊天页的只读信息窗口入口：查看注入系统提示词的大模型 skill，以及 Agent 调度器的定时任务。
/// 两个窗口都只做读取与展示，不提供任何写操作。
/// </summary>
public static class AgentInfoDialogs
{
    /// <summary>打开「大模型技能」只读查看窗口。</summary>
    public static async Task ShowSkillsAsync(Visual owner = null)
    {
        var ownerWindow = ResolveOwner(owner, "大模型技能");
        await new AgentSkillsWindow().ShowDialog(ownerWindow);
    }

    /// <summary>打开「Agent 定时任务」只读查看窗口。</summary>
    public static async Task ShowSchedulesAsync(Visual owner = null)
    {
        var ownerWindow = ResolveOwner(owner, "Agent 定时任务");
        await new AgentSchedulesWindow().ShowDialog(ownerWindow);
    }

    /// <summary>父窗口解析方式与 <see cref="CaslTaskDialog.ShowAsync"/> 保持一致。</summary>
    private static Window ResolveOwner(Visual owner, string title)
    {
        var ownerWindow = owner is not null ? TopLevel.GetTopLevel(owner) as Window : null;
        ownerWindow ??= AppBase.Current?.GetRootWindow();
        if (ownerWindow is null)
        {
            throw new InvalidOperationException($"找不到可用的父窗口，无法打开{title}查看窗口。");
        }

        return ownerWindow;
    }
}

/// <summary>
/// 两个只读窗口共用的配色，数值与 <see cref="CaslTaskDialogWindow"/> 的现代化卡片风格保持一致。
/// </summary>
internal sealed class AgentInfoPalette
{
    public AgentInfoPalette()
    {
        Update(null);
    }

    public bool IsDark { get; private set; }

    public IBrush WindowBackground { get; private set; }

    public IBrush CardBackground { get; private set; }

    public IBrush CardBorder { get; private set; }

    public IBrush SubtleBackground { get; private set; }

    public IBrush SubtleBorder { get; private set; }

    public IBrush CodeBackground { get; private set; }

    public IBrush WarningBackground { get; private set; }

    public IBrush WarningBorder { get; private set; }

    public IBrush WarningForeground { get; private set; }

    public string AccentHex => IsDark ? "#60CDFF" : "#0078D4";

    public string EnabledHex => IsDark ? "#6CCB5F" : "#107C10";

    public string DisabledHex => IsDark ? "#A0A0A0" : "#7A7A7A";

    public string WarningHex => IsDark ? "#FFC857" : "#8A5A00";

    public string PurpleHex => IsDark ? "#C6A0F6" : "#7B4FB3";

    public string TealHex => IsDark ? "#4EC9B0" : "#0F7B6C";

    public void Update(ThemeVariant variant)
    {
        IsDark = variant == ThemeVariant.Dark;
        WindowBackground = AgentInfoUi.Brush(IsDark ? "#1E1E1E" : "#F5F5F5");
        CardBackground = AgentInfoUi.Brush(IsDark ? "#2A2A2A" : "#FFFFFF");
        CardBorder = AgentInfoUi.Brush(IsDark ? "#3C3C3C" : "#E5E5E5");
        SubtleBackground = AgentInfoUi.Brush(IsDark ? "#202020" : "#F8F8F8");
        SubtleBorder = AgentInfoUi.Brush(IsDark ? "#3A3A3A" : "#E8E8E8");
        CodeBackground = AgentInfoUi.Brush(IsDark ? "#1B1B1B" : "#FFFFFF");
        WarningBackground = AgentInfoUi.Brush(IsDark ? "#33B26A00" : "#1FB26A00");
        WarningBorder = AgentInfoUi.Brush(IsDark ? "#66D18B00" : "#55B26A00");
        WarningForeground = AgentInfoUi.Brush(IsDark ? "#FFC857" : "#7A4D00");
    }
}

/// <summary>只读窗口共用的控件构建辅助。</summary>
internal static class AgentInfoUi
{
    public static FontFamily MonoFont => new("Consolas, Cascadia Mono, Menlo, monospace");

    public static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));

    public static IBrush Tint(string hex, int alpha)
    {
        var color = Color.Parse(hex);
        return new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(alpha, 0, 255), color.R, color.G, color.B));
    }

    /// <summary>小圆角状态/类型胶囊。</summary>
    public static Border Pill(string text, string colorHex, bool isDark, double fontSize = 10.5)
    {
        return new Border
        {
            Background = Tint(colorHex, isDark ? 42 : 26),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(8, 2.5),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = text,
                FontSize = fontSize,
                Foreground = Brush(colorHex)
            }
        };
    }

    public static void ConfigureDialog(Window window, string title)
    {
        window.Title = title;
        window.Width = 900;
        window.Height = 680;
        window.MinWidth = 720;
        window.MinHeight = 520;
        window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        window.ShowInTaskbar = false;
    }

    public static string FormatSize(int bytes)
    {
        return bytes < 1024 ? bytes + " B" : (bytes / 1024.0).ToString("0.0") + " KB";
    }

    public static int CountLines(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        var count = 1;
        foreach (var ch in text)
        {
            if (ch == '\n')
            {
                count++;
            }
        }

        return count;
    }
}

/// <summary>
/// 「大模型技能」只读查看窗口：列出当前会随系统提示词发给模型的 skill，并展示完整 Markdown 原文。
/// 数据来自 <see cref="SystemPromptProvider.SkillDocuments"/>，不修改任何内容。
/// </summary>
public sealed class AgentSkillsWindow : Window
{
    private readonly AgentInfoPalette _palette = new();

    private readonly TextBlock _subtitle;
    private readonly WrapPanel _summaryChips;
    private readonly Button _refreshButton;
    private readonly Border _warningHost;
    private readonly TextBlock _warning;
    private readonly ListBox _list;
    private readonly TextBlock _listCountText;
    private readonly TextBlock _listEmptyText;
    private readonly StackPanel _detailHeader;
    private readonly TextBlock _detailName;
    private readonly TextBlock _fileNameText;
    private readonly TextBlock _description;
    private readonly DockPanel _sourceHeader;
    private readonly TextBlock _sourceInfo;
    private readonly Button _copyButton;
    private readonly TextBox _sourceBox;
    private readonly Border _sourceBorder;
    private readonly StackPanel _detailEmpty;
    private readonly TextBlock _detailEmptyTitle;
    private readonly TextBlock _detailEmptyHint;

    private Border _listBorder;
    private Border _detailBorder;

    private readonly List<SkillViewItem> _skills = new();
    private SkillViewItem _selected;
    private bool _loading;
    private bool _loaded;

    public AgentSkillsWindow()
    {
        AgentInfoUi.ConfigureDialog(this, "大模型技能");

        _subtitle = new TextBlock
        {
            Text = "正在读取当前注入系统提示词的 skill…",
            FontSize = 12,
            Opacity = 0.65,
            TextWrapping = TextWrapping.Wrap
        };
        _summaryChips = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };

        _refreshButton = new Button
        {
            Content = "刷新",
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Top
        };
        _refreshButton.Click += async (_, _) => await RefreshAsync();

        _warning = new TextBlock
        {
            Name = "AgentSkillsWarning",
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

        _listCountText = new TextBlock
        {
            FontSize = 11,
            Opacity = 0.55,
            VerticalAlignment = VerticalAlignment.Center
        };

        _list = new ListBox
        {
            Name = "AgentSkillsList",
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            SelectionMode = SelectionMode.Single,
            IsVisible = false,
            ItemTemplate = new FuncDataTemplate<SkillViewItem>((item, _) => BuildSkillRow(item))
        };
        _list.SelectionChanged += (_, _) =>
        {
            if (_list.SelectedItem is SkillViewItem item)
            {
                ShowSkill(item);
            }
        };

        _listEmptyText = new TextBlock
        {
            Text = "正在读取 skill…",
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.6,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(16)
        };

        _detailName = new TextBlock
        {
            Name = "AgentSkillName",
            FontSize = 19,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap
        };
        _fileNameText = new TextBlock
        {
            FontSize = 11.5,
            FontFamily = AgentInfoUi.MonoFont,
            Opacity = 0.7,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        var fileRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 7, 0, 0)
        };
        fileRow.Children.Add(new TextBlock
        {
            Text = "文件名",
            FontSize = 11,
            Opacity = 0.55,
            VerticalAlignment = VerticalAlignment.Center
        });
        fileRow.Children.Add(_fileNameText);
        _description = new TextBlock
        {
            FontSize = 12,
            LineHeight = 19,
            Opacity = 0.82,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0)
        };
        _detailHeader = new StackPanel();
        _detailHeader.Children.Add(_detailName);
        _detailHeader.Children.Add(fileRow);
        _detailHeader.Children.Add(_description);

        _sourceInfo = new TextBlock
        {
            FontSize = 11,
            Opacity = 0.55,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };
        _copyButton = new Button
        {
            Content = "复制 Markdown",
            FontSize = 11,
            Padding = new Thickness(9, 3),
            IsEnabled = false
        };
        _copyButton.Click += async (_, _) => await CopySelectedSkillAsync();
        DockPanel.SetDock(_copyButton, Dock.Right);

        var sourceTitle = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        sourceTitle.Children.Add(new TextBlock
        {
            Text = "Markdown 原文",
            FontSize = 11,
            Opacity = 0.6,
            VerticalAlignment = VerticalAlignment.Center
        });
        sourceTitle.Children.Add(_sourceInfo);
        _sourceHeader = new DockPanel
        {
            LastChildFill = true,
            IsVisible = false,
            Margin = new Thickness(0, 14, 0, 6)
        };
        _sourceHeader.Children.Add(_copyButton);
        _sourceHeader.Children.Add(sourceTitle);

        _sourceBox = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = AgentInfoUi.MonoFont,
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
        SetDetailEmpty("正在读取…", "正在读取随系统提示词发送的 skill 文档。");

        Opened += async (_, _) =>
        {
            ApplyTheme();
            await RefreshAsync();
        };
        ActualThemeVariantChanged += (_, _) =>
        {
            ApplyTheme();
            if (_loaded)
            {
                _ = RefreshAsync();
            }
        };
        KeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape)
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
            Text = "大模型技能",
            FontSize = 22,
            FontWeight = FontWeight.SemiBold
        });
        titleStack.Children.Add(_subtitle);
        titleStack.Children.Add(_summaryChips);

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        header.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        titleStack.Margin = new Thickness(0, 0, 16, 0);
        Grid.SetColumn(titleStack, 0);
        Grid.SetColumn(_refreshButton, 1);
        header.Children.Add(titleStack);
        header.Children.Add(_refreshButton);

        var listHeader = new DockPanel { LastChildFill = true, Margin = new Thickness(2, 0, 2, 6) };
        DockPanel.SetDock(_listCountText, Dock.Right);
        listHeader.Children.Add(_listCountText);
        listHeader.Children.Add(new TextBlock
        {
            Text = "内嵌 skill",
            FontSize = 11,
            Opacity = 0.6,
            VerticalAlignment = VerticalAlignment.Center
        });

        var leftGrid = new Grid();
        leftGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        leftGrid.RowDefinitions.Add(new RowDefinition(new GridLength(1, GridUnitType.Star)));
        Grid.SetRow(listHeader, 0);
        Grid.SetRow(_list, 1);
        Grid.SetRow(_listEmptyText, 1);
        leftGrid.Children.Add(listHeader);
        leftGrid.Children.Add(_listEmptyText);
        leftGrid.Children.Add(_list);
        _listBorder = new Border
        {
            Child = leftGrid,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10)
        };

        var rightGrid = new Grid();
        rightGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        rightGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        rightGrid.RowDefinitions.Add(new RowDefinition(new GridLength(1, GridUnitType.Star)));
        Grid.SetRow(_detailHeader, 0);
        Grid.SetRow(_sourceHeader, 1);
        Grid.SetRow(_sourceBorder, 2);
        Grid.SetRow(_detailEmpty, 0);
        Grid.SetRowSpan(_detailEmpty, 3);
        rightGrid.Children.Add(_detailHeader);
        rightGrid.Children.Add(_sourceHeader);
        rightGrid.Children.Add(_sourceBorder);
        rightGrid.Children.Add(_detailEmpty);
        _detailBorder = new Border
        {
            Child = rightGrid,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16),
            Margin = new Thickness(14, 0, 0, 0)
        };

        var body = new Grid();
        body.RowDefinitions.Add(new RowDefinition(new GridLength(1, GridUnitType.Star)));
        body.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(280)));
        body.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        Grid.SetColumn(_listBorder, 0);
        Grid.SetColumn(_detailBorder, 1);
        body.Children.Add(_listBorder);
        body.Children.Add(_detailBorder);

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
            Text = "skill 来自插件内嵌资源（skills/*.md），这里只读预览；要新增或修改 skill，请更新项目后重新构建插件。",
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
        _palette.Update(ActualThemeVariant);
        Background = _palette.WindowBackground;
        _warningHost.Background = _palette.WarningBackground;
        _warningHost.BorderBrush = _palette.WarningBorder;
        _warning.Foreground = _palette.WarningForeground;
        _sourceBorder.Background = _palette.SubtleBackground;
        _sourceBorder.BorderBrush = _palette.SubtleBorder;
        if (_listBorder is not null)
        {
            _listBorder.Background = _palette.CardBackground;
            _listBorder.BorderBrush = _palette.CardBorder;
        }

        if (_detailBorder is not null)
        {
            _detailBorder.Background = _palette.CardBackground;
            _detailBorder.BorderBrush = _palette.CardBorder;
        }
    }

    private async Task RefreshAsync()
    {
        if (_loading)
        {
            return;
        }

        _loading = true;
        _refreshButton.IsEnabled = false;
        _warningHost.IsVisible = false;
        try
        {
            // 让「正在读取」状态先画出来；读取本身是同步的内嵌资源访问。
            await Task.Yield();
            LoadSkills();
        }
        catch (Exception ex)
        {
            ShowLoadError(ex.Message);
        }
        finally
        {
            _loading = false;
            _loaded = true;
            _refreshButton.IsEnabled = true;
        }
    }

    private void LoadSkills()
    {
        SystemPromptProvider provider;
        try
        {
            provider = IAppHost.TryGetService<SystemPromptProvider>() ?? new SystemPromptProvider();
        }
        catch
        {
            provider = new SystemPromptProvider();
        }

        _skills.Clear();
        var documents = provider.SkillDocuments;
        if (documents is not null)
        {
            foreach (var document in documents)
            {
                if (document is not null)
                {
                    _skills.Add(new SkillViewItem(document));
                }
            }
        }

        RenderSkills();
    }

    private void RenderSkills()
    {
        _warningHost.IsVisible = false;
        _summaryChips.Children.Clear();
        _list.ItemsSource = null;
        _list.IsVisible = false;
        _listEmptyText.IsVisible = true;
        _listCountText.Text = $"{_skills.Count} 个";

        if (_skills.Count == 0)
        {
            _subtitle.Text = "当前共 0 个 skill，会随系统提示词一起发给模型（此时提示词使用「暂无默认技能」占位）。";
            AddChip("共 0 个 skill", _palette.AccentHex);
            AddChip("随系统提示词发送", _palette.EnabledHex);
            _listEmptyText.Text = "还没有内嵌 skill";
            SetDetailEmpty(
                "还没有内嵌 skill",
                "当前插件没有内嵌 skill 文档，系统提示词里会显示「（暂无默认技能）」。把 skill 放进项目的 skills 目录并重新构建插件后，就会显示在这里。");
            return;
        }

        var totalBytes = _skills.Sum(item => item.ByteCount);
        _subtitle.Text = $"当前共 {_skills.Count} 个 skill，会随系统提示词一起发给模型；这里只读预览，不会修改内嵌资源。";
        AddChip($"共 {_skills.Count} 个 skill", _palette.AccentHex);
        AddChip("随系统提示词发送", _palette.EnabledHex);
        AddChip(AgentInfoUi.FormatSize(totalBytes) + " 原文", _palette.PurpleHex);

        _listEmptyText.IsVisible = false;
        _list.IsVisible = true;
        // 每次都用新的 List 实例，保证主题切换后列表项按新配色重绘。
        _list.ItemsSource = _skills.ToList();
        var selected = _skills.FirstOrDefault(item => item.ResourceName == _selected?.ResourceName) ?? _skills[0];
        _list.SelectedItem = selected;
        ShowSkill(selected);
    }

    private void ShowSkill(SkillViewItem item)
    {
        if (item is null)
        {
            SetDetailEmpty("还没有内嵌 skill", "当前插件没有内嵌 skill 文档。");
            return;
        }

        _selected = item;
        _detailEmpty.IsVisible = false;
        _detailHeader.IsVisible = true;
        _sourceHeader.IsVisible = true;
        _sourceBorder.IsVisible = true;
        _detailName.Text = item.Name;
        _fileNameText.Text = item.FileName;
        var hasDescription = !string.IsNullOrWhiteSpace(item.Description);
        _description.Text = hasDescription ? item.Description : "（这个 skill 没有填写 description）";
        _description.Opacity = hasDescription ? 0.82 : 0.45;
        _sourceInfo.Text = $"{item.LineCount} 行 · {item.Content.Length} 字符 · {item.SizeText}";
        _sourceBox.Text = item.Content;
        _copyButton.Content = "复制 Markdown";
        _copyButton.IsEnabled = item.Content.Length > 0;
    }

    private void SetDetailEmpty(string title, string hint)
    {
        _selected = null;
        _detailHeader.IsVisible = false;
        _sourceHeader.IsVisible = false;
        _sourceBorder.IsVisible = false;
        _sourceBox.Text = string.Empty;
        _copyButton.IsEnabled = false;
        _detailEmpty.IsVisible = true;
        _detailEmptyTitle.Text = title;
        _detailEmptyHint.Text = hint;
    }

    private void ShowLoadError(string error)
    {
        _skills.Clear();
        _list.ItemsSource = null;
        _list.IsVisible = false;
        _listEmptyText.IsVisible = true;
        _listEmptyText.Text = "读取失败";
        _listCountText.Text = "0 个";
        _summaryChips.Children.Clear();
        AddChip("读取失败", _palette.WarningHex);
        _subtitle.Text = "无法读取当前注入系统提示词的 skill。";
        SetWarning("读取 skill 失败：" + error);
        SetDetailEmpty("读取失败", "请点右上角「刷新」重试；如果仍然失败，请检查插件是否完整安装（内嵌资源可能缺失）。");
    }

    private void SetWarning(string message)
    {
        _warning.Text = message;
        _warningHost.IsVisible = !string.IsNullOrWhiteSpace(message);
    }

    private void AddChip(string text, string colorHex)
    {
        _summaryChips.Children.Add(new Border
        {
            Background = AgentInfoUi.Tint(colorHex, _palette.IsDark ? 42 : 26),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(9, 4),
            Margin = new Thickness(0, 0, 6, 6),
            Child = new TextBlock
            {
                Text = text,
                FontSize = 11,
                Foreground = AgentInfoUi.Brush(colorHex)
            }
        });
    }

    private Control BuildSkillRow(SkillViewItem item)
    {
        // ListBox 在换 ItemsSource / 回收容器时可能用 null 调用模板；返回空占位，避免 NRE。
        if (item is null)
        {
            return new Border { Height = 0 };
        }

        var accent = new Border
        {
            Width = 3,
            CornerRadius = new CornerRadius(1.5),
            Background = AgentInfoUi.Brush(_palette.AccentHex),
            VerticalAlignment = VerticalAlignment.Stretch,
            Margin = new Thickness(0, 2, 10, 2)
        };
        var content = new StackPanel { Spacing = 2 };
        content.Children.Add(new TextBlock
        {
            Text = item.Name,
            FontSize = 13.5,
            FontWeight = FontWeight.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        content.Children.Add(new TextBlock
        {
            Text = item.FileName,
            FontSize = 10.5,
            Opacity = 0.6,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        content.Children.Add(new TextBlock
        {
            Text = $"{item.LineCount} 行 · {item.SizeText}",
            FontSize = 10.5,
            Opacity = 0.5
        });

        var row = new Grid
        {
            Width = 208,
            Margin = new Thickness(2, 6, 2, 6)
        };
        row.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        row.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        Grid.SetColumn(accent, 0);
        Grid.SetColumn(content, 1);
        row.Children.Add(accent);
        row.Children.Add(content);
        return row;
    }

    private async Task CopySelectedSkillAsync()
    {
        var text = _selected?.Content;
        if (string.IsNullOrWhiteSpace(text))
        {
            SetWarning("当前没有可复制的 skill 原文。");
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
            _copyButton.Content = "复制 Markdown";
        }
        catch (Exception ex)
        {
            SetWarning("复制 Markdown 失败：" + ex.Message);
        }
    }

    private sealed class SkillViewItem
    {
        public SkillViewItem(SkillDocument document)
        {
            ResourceName = document.ResourceName ?? string.Empty;
            FileName = string.IsNullOrWhiteSpace(document.FileName) ? "（未知文件名）" : document.FileName;
            var derivedName = Path.GetFileNameWithoutExtension(FileName);
            Name = string.IsNullOrWhiteSpace(document.Name)
                ? (string.IsNullOrWhiteSpace(derivedName) ? FileName : derivedName)
                : document.Name;
            Description = document.Description ?? string.Empty;
            Content = document.Content ?? string.Empty;
            ByteCount = Encoding.UTF8.GetByteCount(Content);
            LineCount = AgentInfoUi.CountLines(Content);
        }

        public string ResourceName { get; }

        public string FileName { get; }

        public string Name { get; }

        public string Description { get; }

        public string Content { get; }

        public int ByteCount { get; }

        public int LineCount { get; }

        public string SizeText => AgentInfoUi.FormatSize(ByteCount);
    }
}

/// <summary>
/// 「Agent 定时任务」只读查看窗口：展示 schedules.json 中的定时任务，
/// 不提供启用、停用、删除等写操作。
/// </summary>
public sealed class AgentSchedulesWindow : Window
{
    private readonly AgentInfoPalette _palette = new();

    private readonly TextBlock _subtitle;
    private readonly WrapPanel _summaryChips;
    private readonly Button _refreshButton;
    private readonly Border _warningHost;
    private readonly TextBlock _warning;
    private readonly ScrollViewer _scroll;
    private readonly StackPanel _cards;
    private readonly StackPanel _emptyState;
    private readonly TextBlock _emptyTitle;
    private readonly TextBlock _emptyHint;

    private readonly List<ScheduleViewItem> _items = new();
    private bool _loading;
    private bool _loaded;

    public AgentSchedulesWindow()
    {
        AgentInfoUi.ConfigureDialog(this, "Agent 定时任务");

        _subtitle = new TextBlock
        {
            Text = "正在读取 Agent 调度器的定时任务…",
            FontSize = 12,
            Opacity = 0.65,
            TextWrapping = TextWrapping.Wrap
        };
        _summaryChips = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };

        _refreshButton = new Button
        {
            Content = "刷新",
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Top
        };
        _refreshButton.Click += async (_, _) => await RefreshAsync();

        _warning = new TextBlock
        {
            Name = "AgentSchedulesWarning",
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

        _cards = new StackPanel { Spacing = 10, IsVisible = false };
        _scroll = new ScrollViewer
        {
            Content = _cards,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            IsVisible = false
        };

        _emptyTitle = new TextBlock
        {
            FontSize = 16,
            FontWeight = FontWeight.SemiBold,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        };
        _emptyHint = new TextBlock
        {
            FontSize = 12,
            Opacity = 0.6,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 430
        };
        _emptyState = new StackPanel
        {
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            IsVisible = true
        };
        _emptyState.Children.Add(_emptyTitle);
        _emptyState.Children.Add(_emptyHint);
        ShowEmptyState("正在读取…", "正在读取 schedules.json 中的 Agent 定时任务。");

        Opened += async (_, _) =>
        {
            ApplyTheme();
            await RefreshAsync();
        };
        ActualThemeVariantChanged += (_, _) =>
        {
            ApplyTheme();
            if (_loaded)
            {
                _ = RefreshAsync();
            }
        };
        KeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape)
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
            Text = "Agent 定时任务",
            FontSize = 22,
            FontWeight = FontWeight.SemiBold
        });
        titleStack.Children.Add(_subtitle);
        titleStack.Children.Add(_summaryChips);

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        header.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        titleStack.Margin = new Thickness(0, 0, 16, 0);
        Grid.SetColumn(titleStack, 0);
        Grid.SetColumn(_refreshButton, 1);
        header.Children.Add(titleStack);
        header.Children.Add(_refreshButton);

        var body = new Grid();
        body.RowDefinitions.Add(new RowDefinition(new GridLength(1, GridUnitType.Star)));
        body.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        Grid.SetRow(_scroll, 0);
        Grid.SetRow(_emptyState, 0);
        body.Children.Add(_emptyState);
        body.Children.Add(_scroll);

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
            Text = "任务由 AI 的定时任务工具创建，保存在插件配置目录的 schedules.json 中；这里只读展示，不会启用、停用或删除任务。",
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
        _palette.Update(ActualThemeVariant);
        Background = _palette.WindowBackground;
        _warningHost.Background = _palette.WarningBackground;
        _warningHost.BorderBrush = _palette.WarningBorder;
        _warning.Foreground = _palette.WarningForeground;
    }

    private async Task RefreshAsync()
    {
        if (_loading)
        {
            return;
        }

        _loading = true;
        _refreshButton.IsEnabled = false;
        _warningHost.IsVisible = false;
        try
        {
            await Task.Yield();
            LoadJobs();
        }
        catch (Exception ex)
        {
            ShowLoadError(ex.Message);
        }
        finally
        {
            _loading = false;
            _loaded = true;
            _refreshButton.IsEnabled = true;
        }
    }

    private void LoadJobs()
    {
        var store = ResolveScheduleStore();
        _items.Clear();
        if (store is null)
        {
            _subtitle.Text = "定时任务存储尚未就绪，暂时无法读取任务。";
            _summaryChips.Children.Clear();
            AddChip("未就绪", _palette.WarningHex);
            _cards.Children.Clear();
            _cards.IsVisible = false;
            _scroll.IsVisible = false;
            ShowEmptyState(
                "定时任务存储尚未就绪",
                "AIIsland Agent 的调度器还没有完成初始化。请确认插件已完整启动，然后点右上角「刷新」重试。");
            SetWarning("定时任务存储尚未就绪，无法读取 schedules.json。");
            return;
        }

        var now = DateTime.Now;
        foreach (var job in store.Items)
        {
            if (job is null)
            {
                continue;
            }

            try
            {
                _items.Add(new ScheduleViewItem(job, now));
            }
            catch
            {
                // 个别任务数据异常时跳过它，不影响其他任务的展示。
            }
        }

        _items.Sort(CompareJobs);
        RenderJobs();
    }

    private static int CompareJobs(ScheduleViewItem left, ScheduleViewItem right)
    {
        var byEnabled = right.Enabled.CompareTo(left.Enabled);
        if (byEnabled != 0)
        {
            return byEnabled;
        }

        var byNext = left.NextSortKey.CompareTo(right.NextSortKey);
        if (byNext != 0)
        {
            return byNext;
        }

        return string.Compare(left.Name, right.Name, StringComparison.CurrentCultureIgnoreCase);
    }

    private void RenderJobs()
    {
        _cards.Children.Clear();
        _summaryChips.Children.Clear();

        if (_items.Count == 0)
        {
            _subtitle.Text = "当前共 0 个定时任务；在聊天里让 AI 创建后，会保存在 schedules.json 并显示在这里。";
            AddChip("0 个任务", _palette.AccentHex);
            _cards.IsVisible = false;
            _scroll.IsVisible = false;
            ShowEmptyState(
                "还没有定时任务",
                "让 AI 在聊天里创建一个定时任务，例如“每天 7:20 提醒我交作业”；创建后会保存在插件配置目录的 schedules.json 中并显示在这里。当前窗口只读，不会修改任务。");
            return;
        }

        var enabled = _items.Count(item => item.Enabled);
        var disabled = _items.Count - enabled;
        var aiCount = _items.Count(item => item.Kind == "ai");
        var saiCount = _items.Count(item => item.Kind == "sai");
        var caslCount = _items.Count(item => item.Kind == "casl");

        _subtitle.Text = $"当前共 {_items.Count} 个定时任务，保存在 schedules.json 中；这里只读展示，不会启用、停用或删除任务。";
        AddChip($"全部 {_items.Count}", _palette.AccentHex);
        AddChip($"已启用 {enabled}", _palette.EnabledHex);
        if (disabled > 0)
        {
            AddChip($"已停用 {disabled}", _palette.DisabledHex);
        }

        if (aiCount > 0)
        {
            AddChip($"AI 指令 {aiCount}", _palette.AccentHex);
        }

        if (saiCount > 0)
        {
            AddChip($"SAI 项目 {saiCount}", _palette.PurpleHex);
        }

        if (caslCount > 0)
        {
            AddChip($"CASL 脚本 {caslCount}", _palette.TealHex);
        }

        _emptyState.IsVisible = false;
        _scroll.IsVisible = true;
        _cards.IsVisible = true;
        foreach (var item in _items)
        {
            _cards.Children.Add(BuildJobCard(item));
        }
    }

    private void ShowEmptyState(string title, string hint)
    {
        _emptyTitle.Text = title;
        _emptyHint.Text = hint;
        _emptyState.IsVisible = true;
    }

    private void ShowLoadError(string error)
    {
        _items.Clear();
        _cards.Children.Clear();
        _cards.IsVisible = false;
        _scroll.IsVisible = false;
        _summaryChips.Children.Clear();
        AddChip("读取失败", _palette.WarningHex);
        _subtitle.Text = "无法读取 Agent 调度器的定时任务。";
        ShowEmptyState("读取失败", "请点右上角「刷新」重试；如果仍然失败，请检查插件配置目录是否可读。");
        SetWarning("读取定时任务失败：" + error);
    }

    private static ScheduleStore ResolveScheduleStore()
    {
        var store = ScheduleStore.Current;
        if (store is not null)
        {
            return store;
        }

        try
        {
            return IAppHost.TryGetService<ScheduleStore>();
        }
        catch
        {
            return null;
        }
    }

    private void SetWarning(string message)
    {
        _warning.Text = message;
        _warningHost.IsVisible = !string.IsNullOrWhiteSpace(message);
    }

    private void AddChip(string text, string colorHex)
    {
        _summaryChips.Children.Add(new Border
        {
            Background = AgentInfoUi.Tint(colorHex, _palette.IsDark ? 42 : 26),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(9, 4),
            Margin = new Thickness(0, 0, 6, 6),
            Child = new TextBlock
            {
                Text = text,
                FontSize = 11,
                Foreground = AgentInfoUi.Brush(colorHex)
            }
        });
    }

    private string KindColorHex(string kind)
    {
        return kind switch
        {
            "sai" => _palette.PurpleHex,
            "casl" => _palette.TealHex,
            _ => _palette.AccentHex
        };
    }

    private Control BuildJobCard(ScheduleViewItem item)
    {
        var isDark = _palette.IsDark;
        var kindColor = KindColorHex(item.Kind);
        var statusColor = item.Enabled ? _palette.EnabledHex : _palette.DisabledHex;

        // 标题：任务名 + 类型/状态胶囊
        var pills = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Top
        };
        pills.Children.Add(AgentInfoUi.Pill(item.KindLabel, kindColor, isDark));
        pills.Children.Add(AgentInfoUi.Pill(item.Enabled ? "已启用" : "已停用", statusColor, isDark));

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        header.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        var nameText = new TextBlock
        {
            Text = item.Name,
            FontSize = 15.5,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        };
        Grid.SetColumn(nameText, 0);
        Grid.SetColumn(pills, 1);
        header.Children.Add(nameText);
        header.Children.Add(pills);

        var content = new StackPanel { Spacing = 0 };
        content.Children.Add(header);

        // 触发规则：中文描述 + when 原文
        var whenPanel = new StackPanel { Spacing = 2, Margin = new Thickness(0, 8, 0, 0) };
        whenPanel.Children.Add(new TextBlock
        {
            Text = item.WhenText,
            FontSize = 13,
            FontWeight = FontWeight.Medium,
            Foreground = AgentInfoUi.Brush(kindColor),
            TextWrapping = TextWrapping.Wrap
        });
        if (!string.IsNullOrWhiteSpace(item.WhenRaw))
        {
            whenPanel.Children.Add(new TextBlock
            {
                Text = "when 原文：" + item.WhenRaw,
                FontSize = 11,
                Opacity = 0.55,
                TextWrapping = TextWrapping.Wrap
            });
        }

        content.Children.Add(whenPanel);

        // 时间与状态信息（两列）
        var meta = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        meta.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(72)));
        meta.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        meta.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(18)));
        meta.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(72)));
        meta.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        for (var i = 0; i < 3; i++)
        {
            meta.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        }

        AddMetaCell(meta, 0, 0, "下次触发", item.NextText);
        AddMetaCell(meta, 0, 2, "上次执行", item.LastRunText);
        AddMetaCell(meta, 1, 0, "创建时间", item.CreatedText);
        AddMetaCell(meta, 1, 2, "语音朗读", item.SpeakText);
        AddMetaCell(meta, 2, 0, "任务 ID", item.Id, 4, mono: true);
        content.Children.Add(meta);

        // 执行内容（AI 指令 / SAI 项目 / CASL 源码）
        content.Children.Add(BuildPayload(item));

        // 左侧类型强调条
        var accentBar = new Border
        {
            Width = 3,
            CornerRadius = new CornerRadius(1.5),
            Background = AgentInfoUi.Brush(kindColor),
            VerticalAlignment = VerticalAlignment.Stretch,
            Margin = new Thickness(0, 2, 12, 2)
        };

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        root.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        Grid.SetColumn(accentBar, 0);
        Grid.SetColumn(content, 1);
        root.Children.Add(accentBar);
        root.Children.Add(content);

        return new Border
        {
            Background = _palette.CardBackground,
            BorderBrush = _palette.CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16),
            Child = root
        };
    }

    private void AddMetaCell(
        Grid grid,
        int row,
        int column,
        string label,
        string value,
        int valueSpan = 1,
        bool mono = false)
    {
        var labelBlock = new TextBlock
        {
            Text = label,
            FontSize = 11,
            Opacity = 0.55,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 0, 0, 6)
        };
        var valueBlock = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(value) ? "—" : value,
            FontSize = mono ? 11.5 : 12,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 0, 0, 6)
        };
        if (mono)
        {
            valueBlock.FontFamily = AgentInfoUi.MonoFont;
        }

        Grid.SetRow(labelBlock, row);
        Grid.SetColumn(labelBlock, column);
        Grid.SetRow(valueBlock, row);
        Grid.SetColumn(valueBlock, column + 1);
        if (valueSpan > 1)
        {
            Grid.SetColumnSpan(valueBlock, valueSpan);
        }

        grid.Children.Add(labelBlock);
        grid.Children.Add(valueBlock);
    }

    private Control BuildPayload(ScheduleViewItem item)
    {
        var payloadContent = new StackPanel();
        var header = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 8) };
        var title = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };

        string label;
        string info;
        string copyLabel = null;
        string copyText = null;
        switch (item.Kind)
        {
            case "sai":
                label = "SuperAutoIsland 项目";
                info = "到点直接运行，不再请求 AI";
                break;
            case "casl":
                label = "CASL 脚本";
                info = $"{AgentInfoUi.CountLines(item.CaslSource)} 行 · {item.CaslSource.Length} 字符";
                copyLabel = "复制源码";
                copyText = item.CaslSource;
                break;
            default:
                label = "AI 指令";
                info = $"{item.Instruction.Length} 字符";
                copyLabel = "复制指令";
                copyText = item.Instruction;
                break;
        }

        title.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 11.5,
            Opacity = 0.65,
            VerticalAlignment = VerticalAlignment.Center
        });
        title.Children.Add(new TextBlock
        {
            Text = info,
            FontSize = 11,
            Opacity = 0.45,
            VerticalAlignment = VerticalAlignment.Center
        });

        if (copyLabel is not null)
        {
            var copyButton = new Button
            {
                Content = copyLabel,
                FontSize = 11,
                Padding = new Thickness(9, 3),
                IsEnabled = !string.IsNullOrWhiteSpace(copyText)
            };
            copyButton.Click += async (_, _) => await CopyTextAsync(copyButton, copyText, copyLabel, "复制");
            DockPanel.SetDock(copyButton, Dock.Right);
            header.Children.Add(copyButton);
        }

        header.Children.Add(title);
        payloadContent.Children.Add(header);

        switch (item.Kind)
        {
            case "sai":
                payloadContent.Children.Add(BuildProjectDetails(item));
                break;
            case "casl":
                if (string.IsNullOrWhiteSpace(item.CaslSource))
                {
                    payloadContent.Children.Add(EmptyPayloadText("（这个任务没有保存 CASL 源码）"));
                }
                else
                {
                    payloadContent.Children.Add(BuildSourceBox(item.CaslSource));
                }

                AddPayloadNote(payloadContent, "到点后由 AIIsland Agent 调度器直接解释执行这段脚本，不再请求 AI。");
                if (!CaslFeatureState.IsEnabled)
                {
                    AddPayloadNote(
                        payloadContent,
                        "CASL 全局开关当前已关闭，到点后这个任务会被跳过；可在「设置 → AI 智能助理」的 CASL 卡片重新启用。",
                        warning: true);
                }

                break;
            default:
                if (string.IsNullOrWhiteSpace(item.Instruction))
                {
                    payloadContent.Children.Add(EmptyPayloadText("（这个任务没有填写 AI 指令）"));
                }
                else
                {
                    payloadContent.Children.Add(new SelectableTextBlock
                    {
                        Text = item.Instruction,
                        FontSize = 12.5,
                        LineHeight = 20,
                        TextWrapping = TextWrapping.Wrap
                    });
                }

                AddPayloadNote(payloadContent, "到点后把这段指令交给 AI 执行，结果会用 ClassIsland 提醒展示（开启语音朗读时会同时播报）。");
                break;
        }

        return new Border
        {
            Background = _palette.SubtleBackground,
            BorderBrush = _palette.SubtleBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 10, 12, 12),
            Margin = new Thickness(0, 8, 0, 0),
            Child = payloadContent
        };
    }

    private Control BuildProjectDetails(ScheduleViewItem item)
    {
        var panel = new StackPanel { Spacing = 0 };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(64)));
        grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

        AddProjectRow(grid, 0, "项目名称", item.ProjectName, mono: false);
        AddProjectRow(grid, 1, "项目类型", item.ProjectType, mono: false);
        AddProjectRow(grid, 2, "项目 ID", item.ProjectId, mono: true);
        panel.Children.Add(grid);

        if (!Guid.TryParse(item.ProjectId, out _))
        {
            AddPayloadNote(panel, "项目 ID 不是有效的 GUID，到点后可能无法运行该项目。", warning: true);
        }

        if (!string.IsNullOrWhiteSpace(item.Instruction))
        {
            AddPayloadNote(panel, "这个任务还填有 AI 指令，但因为指定了 SuperAutoIsland 项目，调度器会优先运行项目，指令不会执行。");
        }

        AddPayloadNote(panel, "到点后直接运行这个项目，不再请求 AI；失败时会用 ClassIsland 提醒提示。");
        return panel;
    }

    private void AddProjectRow(Grid grid, int row, string label, string value, bool mono)
    {
        var labelBlock = new TextBlock
        {
            Text = label,
            FontSize = 11,
            Opacity = 0.55,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 0, 0, 5)
        };
        var valueBlock = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(value) ? "—" : value,
            FontSize = mono ? 11.5 : 12,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 0, 0, 5)
        };
        if (mono)
        {
            valueBlock.FontFamily = AgentInfoUi.MonoFont;
        }

        Grid.SetRow(labelBlock, row);
        Grid.SetColumn(labelBlock, 0);
        Grid.SetRow(valueBlock, row);
        Grid.SetColumn(valueBlock, 1);
        grid.Children.Add(labelBlock);
        grid.Children.Add(valueBlock);
    }

    private Control BuildSourceBox(string source)
    {
        var lines = Math.Max(1, AgentInfoUi.CountLines(source));
        var height = Math.Clamp(lines * 18 + 22, 92, 240);
        var sourceBox = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = AgentInfoUi.MonoFont,
            FontSize = 12,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(10),
            Height = height,
            Text = source
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(sourceBox, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(sourceBox, ScrollBarVisibility.Auto);
        return new Border
        {
            Child = sourceBox,
            Background = _palette.CodeBackground,
            BorderBrush = _palette.SubtleBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(0)
        };
    }

    private static TextBlock EmptyPayloadText(string text)
    {
        return new TextBlock
        {
            Text = text,
            FontSize = 12,
            Opacity = 0.5,
            TextWrapping = TextWrapping.Wrap
        };
    }

    private void AddPayloadNote(StackPanel panel, string text, bool warning = false)
    {
        var note = new TextBlock
        {
            Text = text,
            FontSize = 11.5,
            Opacity = warning ? 0.95 : 0.6,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0)
        };
        if (warning)
        {
            note.Foreground = AgentInfoUi.Brush(_palette.WarningHex);
        }

        panel.Children.Add(note);
    }

    private async Task CopyTextAsync(Button button, string text, string defaultLabel, string subject)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            SetWarning($"没有可复制的{subject}。");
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
            button.Content = "已复制";
            await Task.Delay(1200);
            button.Content = defaultLabel;
        }
        catch (Exception ex)
        {
            SetWarning($"复制{subject}失败：" + ex.Message);
        }
    }

    private static string FormatTime(DateTime value) => value.ToString("yyyy-MM-dd HH:mm");

    private static string DescribeFuture(DateTime target, DateTime now)
    {
        var days = (target.Date - now.Date).Days;
        return days switch
        {
            0 => "（今天）",
            1 => "（明天）",
            2 => "（后天）",
            > 2 => $"（{days} 天后）",
            _ => string.Empty
        };
    }

    private static string DescribePast(DateTime target, DateTime now)
    {
        var days = (now.Date - target.Date).Days;
        return days switch
        {
            0 => "（今天）",
            1 => "（昨天）",
            > 1 => $"（{days} 天前）",
            _ => string.Empty
        };
    }

    private static string DescribeNext(ScheduleSpec spec, ScheduleJob job, DateTime? next, DateTime now)
    {
        if (!next.HasValue)
        {
            if (spec.Kind == ScheduleKind.Once)
            {
                return job.LastRunAt.HasValue ? "已执行（一次性任务）" : "已过期（一次性任务）";
            }

            return "—";
        }

        var text = FormatTime(next.Value) + DescribeFuture(next.Value, now);
        if (!job.Enabled)
        {
            text += "（已停用，不会触发）";
        }

        return text;
    }

    /// <summary>把一条 ScheduleJob 的快照转成展示用文本，避免后台调度器更新时读到半新半旧的数据。</summary>
    private sealed class ScheduleViewItem
    {
        public ScheduleViewItem(ScheduleJob job, DateTime now)
        {
            Id = job.Id ?? string.Empty;
            Name = string.IsNullOrWhiteSpace(job.Name) ? "（未命名任务）" : job.Name.Trim();
            Enabled = job.Enabled;
            Kind = job.RunsSaiProject ? "sai" : job.RunsCaslScript ? "casl" : "ai";
            KindLabel = Kind switch
            {
                "sai" => "SAI 项目",
                "casl" => "CASL 脚本",
                _ => "AI 指令"
            };
            WhenRaw = (job.When ?? string.Empty).Trim();
            Instruction = job.Instruction ?? string.Empty;
            ProjectId = (job.ProjectId ?? string.Empty).Trim();
            ProjectName = string.IsNullOrWhiteSpace(job.ProjectName) ? "（未命名项目）" : job.ProjectName.Trim();
            ProjectType = string.IsNullOrWhiteSpace(job.ProjectType) ? "—" : job.ProjectType.Trim();
            CaslSource = job.CaslSource ?? string.Empty;

            var spec = job.Spec;
            if (spec is not null)
            {
                WhenText = spec.Describe();
                DateTime? next = null;
                try
                {
                    next = spec.NextOccurrence(now, job.LastRunAt);
                }
                catch
                {
                    next = null;
                }

                NextSortKey = next?.Ticks ?? long.MaxValue;
                NextText = DescribeNext(spec, job, next, now);
            }
            else
            {
                WhenText = string.IsNullOrWhiteSpace(WhenRaw) ? "未设置触发规则" : "when 无法解析";
                NextSortKey = long.MaxValue;
                NextText = "无法计算（when 无效）";
            }

            LastRunText = job.LastRunAt.HasValue
                ? FormatTime(job.LastRunAt.Value) + DescribePast(job.LastRunAt.Value, now)
                : "从未执行";
            CreatedText = job.CreatedAt == default ? "—" : FormatTime(job.CreatedAt);
            SpeakText = Kind == "ai" ? (job.Speak ? "是" : "否") : "不适用";
        }

        public string Id { get; }

        public string Name { get; }

        public bool Enabled { get; }

        public string Kind { get; }

        public string KindLabel { get; }

        public string WhenRaw { get; }

        public string WhenText { get; }

        public string NextText { get; }

        public long NextSortKey { get; }

        public string LastRunText { get; }

        public string CreatedText { get; }

        public string SpeakText { get; }

        public string Instruction { get; }

        public string ProjectId { get; }

        public string ProjectName { get; }

        public string ProjectType { get; }

        public string CaslSource { get; }
    }
}
