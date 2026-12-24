using System.Text.Json;
using AIIsland.Agent.Agent;
using AIIsland.Agent.Ai;
using AIIsland.Agent.Infrastructure;
using AIIsland.Agent.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Enums.SettingsWindow;
using ClassIsland.Shared;

namespace AIIsland.Agent.Views;

/// <summary>
/// 独立的「AI 对话」页面：可滚动历史、上下文长度、Skills / 定时任务 / CASL 快捷入口。
/// </summary>
[SettingsPageInfo(
    "aiagent.chat",
    "AI 对话",
    "\uE8BD",
    "\uE8BD",
    SettingsPageCategory.External)]
public sealed class AgentChatPage : SettingsPageBase
{
    private const int MaxImages = 4;
    private const long MaxImageBytes = 10 * 1024 * 1024;
    private static readonly int[] ContextLengthChoices = { 0, 5, 10, 20, 30, 40, 60 };

    private readonly AgentSettingsStore _settingsStore;
    private readonly AgentSettings _settings;
    private readonly AgentService _service;

    private readonly StackPanel _logPanel;
    private readonly ScrollViewer _logScroll;
    private readonly TextBox _input;
    private readonly TextBlock _status;
    private readonly TextBlock _historyLabel;
    private readonly TextBlock _imageInfo;
    private readonly Button _sendButton;
    private readonly Button _stopButton;
    private readonly Button _clearButton;
    private readonly Button _scrollToBottomButton;
    private readonly ComboBox _contextLengthBox;
    private readonly TextBlock _contextHint;
    private readonly List<ChatImage> _pendingImages = new();
    private readonly bool _compact;

    private readonly SolidColorBrush _cardBrush = new(Color.Parse("#2A2A2A"));
    private readonly SolidColorBrush _borderBrush = new(Color.Parse("#3C3C3C"));
    private readonly SolidColorBrush _subtleBrush = new(Color.Parse("#202020"));
    private readonly SolidColorBrush _accentBrush = new(Color.Parse("#60CDFF"));
    private readonly SolidColorBrush _userBubbleBrush = new(Color.Parse("#1E3A5F"));
    private readonly SolidColorBrush _userBubbleBorderBrush = new(Color.Parse("#2D5484"));

    private Border _emptyState;
    private CancellationTokenSource _cts;
    private bool _busy;
    private bool _historyLoaded;
    private int _historyVersion = -1;

    public AgentChatPage() : this(false)
    {
    }

    /// <summary>
    /// <paramref name="compact"/> 为 true 时只构建精简聊天窗口的内容：
    /// 对话记录、输入与发送/停止、图片附件、上下文开关与长度；不包含 Skills / 定时任务 / CASL 入口、
    /// 语音播报、回答后提醒等其它功能区。共用同一个 ConversationStore 与 AgentService。
    /// </summary>
    internal AgentChatPage(bool compact)
    {
        _compact = compact;
        _settingsStore = Plugin.Instance?.SettingsStore;
        _settings = _settingsStore?.Current ?? new AgentSettings();
        _service = TryResolveService();

        _status = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Opacity = 0.82,
            VerticalAlignment = VerticalAlignment.Center
        };
        _historyLabel = new TextBlock
        {
            FontSize = 11,
            Opacity = 0.55,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0)
        };

        // ---- 顶部状态条 ----
        var statusDot = new Border
        {
            Width = 8,
            Height = 8,
            CornerRadius = new CornerRadius(4),
            Background = _accentBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 0, 0)
        };
        _clearButton = new Button
        {
            Content = "清空对话",
            FontSize = 11,
            Padding = new Thickness(10, 4),
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(_clearButton, "清空全部本地聊天记录（不会删除长期记忆）");
        _clearButton.Click += (_, _) => ClearConversation();

        var topGrid = new Grid();
        topGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        topGrid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        topGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        var brand = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (_compact)
        {
            brand.Children.Add(new TextBlock
            {
                Text = "AIIsland 对话",
                FontSize = 15,
                FontWeight = FontWeight.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        else
        {
            brand.Children.Add(CreateBadge("长期助教"));
        }

        brand.Children.Add(statusDot);
        topGrid.Children.Add(brand);
        Grid.SetColumn(_status, 1);
        _status.Margin = new Thickness(10, 0, 10, 0);
        topGrid.Children.Add(_status);
        Grid.SetColumn(_clearButton, 2);
        topGrid.Children.Add(_clearButton);

        var topBar = new Border
        {
            Child = topGrid,
            Background = _cardBrush,
            BorderBrush = _borderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = _compact ? new Thickness(10, 6) : new Thickness(12, 8),
            Margin = _compact ? new Thickness(0, 0, 0, 6) : new Thickness(0, 0, 0, 10)
        };

        // ---- 聊天记录 ----
        _logPanel = new StackPanel { Spacing = 8 };
        _logScroll = new ScrollViewer
        {
            Content = _logPanel,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        _scrollToBottomButton = new Button
        {
            Content = "回到底部",
            FontSize = 11,
            Padding = new Thickness(10, 4),
            VerticalAlignment = VerticalAlignment.Center
        };
        _scrollToBottomButton.Click += (_, _) => _logScroll.ScrollToEnd();
        var logTitle = new TextBlock
        {
            Text = "聊天记录",
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        var logHeader = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        logHeader.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        logHeader.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        logHeader.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        logHeader.Children.Add(logTitle);
        Grid.SetColumn(_historyLabel, 1);
        logHeader.Children.Add(_historyLabel);
        Grid.SetColumn(_scrollToBottomButton, 2);
        logHeader.Children.Add(_scrollToBottomButton);

        var logGrid = new Grid();
        logGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        logGrid.RowDefinitions.Add(new RowDefinition(new GridLength(1, GridUnitType.Star)));
        logGrid.Children.Add(logHeader);
        Grid.SetRow(_logScroll, 1);
        logGrid.Children.Add(_logScroll);
        var logCard = new Border
        {
            Child = logGrid,
            Background = _subtleBrush,
            BorderBrush = _borderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = _compact ? new Thickness(10) : new Thickness(12)
        };

        // ---- 输入与选项 ----
        _input = new TextBox
        {
            Watermark = "例如：看看这张照片，帮我提醒大家带伞",
            AcceptsReturn = false,
            VerticalAlignment = VerticalAlignment.Center,
            MinHeight = 38,
            FontSize = 13
        };
        _input.KeyDown += OnInputKeyDown;

        _sendButton = new Button
        {
            Content = "发送",
            Margin = new Thickness(8, 0, 0, 0),
            Padding = new Thickness(16, 6),
            MinWidth = 76
        };
        _sendButton.Classes.Add("accent");
        _sendButton.Click += OnSendClick;

        _stopButton = new Button
        {
            Content = "停止",
            Margin = new Thickness(8, 0, 0, 0),
            Padding = new Thickness(14, 6),
            IsEnabled = false
        };
        _stopButton.Click += OnStopClick;

        var inputRow = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_sendButton, Dock.Right);
        DockPanel.SetDock(_stopButton, Dock.Right);
        inputRow.Children.Add(_sendButton);
        inputRow.Children.Add(_stopButton);
        inputRow.Children.Add(_input);

        var attachButton = new Button
        {
            Content = "添加图片",
            FontSize = 11,
            Padding = new Thickness(10, 4),
            Margin = new Thickness(0, 0, 8, 0)
        };
        attachButton.Click += OnAttachClick;
        var clearImagesButton = new Button
        {
            Content = "清除图片",
            FontSize = 11,
            Padding = new Thickness(10, 4),
            Margin = new Thickness(0, 0, 8, 0)
        };
        clearImagesButton.Click += (_, _) =>
        {
            _pendingImages.Clear();
            UpdateImageInfo();
        };
        _imageInfo = new TextBlock
        {
            Text = "未选择图片",
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.7,
            FontSize = 11
        };
        Panel imageRow = _compact
            ? new WrapPanel { Margin = new Thickness(0, 0, 0, 0) }
            : new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 0,
                Margin = new Thickness(0, 0, 0, 0)
            };
        if (_compact)
        {
            _imageInfo.MaxWidth = 300;
        }

        imageRow.Children.Add(attachButton);
        imageRow.Children.Add(clearImagesButton);
        imageRow.Children.Add(_imageInfo);

        var useContext = new ToggleSwitch
        {
            IsChecked = _settings.EnableContext,
            VerticalAlignment = VerticalAlignment.Center
        };
        var speakToggle = new ToggleSwitch
        {
            IsChecked = _settings.SpeakAnswers,
            VerticalAlignment = VerticalAlignment.Center
        };
        var notifyToggle = new ToggleSwitch
        {
            IsChecked = _settings.ShowNotificationOnAnswer,
            VerticalAlignment = VerticalAlignment.Center
        };
        var options = new WrapPanel { Margin = _compact ? new Thickness(0, 4, 0, 0) : new Thickness(0, 8, 0, 0) };
        options.Children.Add(CreateLabeledToggle("携带上下文", useContext));
        if (!_compact)
        {
            options.Children.Add(CreateLabeledToggle("回答后语音播报", speakToggle));
            options.Children.Add(CreateLabeledToggle("回答后弹出提醒", notifyToggle));
        }

        var contextChoices = ContextLengthChoices.ToList();
        var currentContext = Math.Clamp(_settings.ContextMaxTurns, 0, 60);
        if (!contextChoices.Contains(currentContext))
        {
            contextChoices.Add(currentContext);
            contextChoices.Sort();
        }

        _contextLengthBox = new ComboBox
        {
            FontSize = 12,
            MinWidth = 124,
            VerticalAlignment = VerticalAlignment.Center,
            IsEnabled = _settings.EnableContext
        };
        foreach (var count in contextChoices)
        {
            _contextLengthBox.Items.Add(count == 0 ? "0 条（仅当前消息）" : $"最近 {count} 条");
        }

        _contextLengthBox.SelectedIndex = contextChoices.IndexOf(currentContext);
        _contextLengthBox.SelectionChanged += (_, _) =>
        {
            var index = _contextLengthBox.SelectedIndex;
            if (index < 0 || index >= contextChoices.Count)
            {
                return;
            }

            var selected = contextChoices[index];
            if (selected == _settings.ContextMaxTurns)
            {
                return;
            }

            _settings.ContextMaxTurns = selected;
            _settingsStore?.Save();
            UpdateContextHint();
            UpdateStatus();
        };

        _contextHint = new TextBlock
        {
            FontSize = 11,
            Opacity = 0.55,
            TextWrapping = TextWrapping.Wrap
        };
        if (_compact)
        {
            // 精简窗口只保留功能控件：隐藏整段说明文字，让 500×740 的小窗口也能完整显示底部边框。
            _contextHint.IsVisible = false;
        }

        useContext.IsCheckedChanged += (_, _) =>
        {
            _settings.EnableContext = useContext.IsChecked == true;
            _settingsStore?.Save();
            _contextLengthBox.IsEnabled = _settings.EnableContext;
            UpdateContextHint();
            UpdateStatus();
        };
        speakToggle.IsCheckedChanged += (_, _) =>
        {
            _settings.SpeakAnswers = speakToggle.IsChecked == true;
            _settingsStore?.Save();
        };
        notifyToggle.IsCheckedChanged += (_, _) =>
        {
            _settings.ShowNotificationOnAnswer = notifyToggle.IsChecked == true;
            _settingsStore?.Save();
        };

        var contextStack = new StackPanel
        {
            Spacing = 4,
            Margin = _compact ? new Thickness(0, 4, 0, 0) : new Thickness(0, 8, 0, 0)
        };
        var contextRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };
        contextRow.Children.Add(new TextBlock
        {
            Text = "上下文长度",
            FontSize = 12,
            Opacity = 0.8,
            VerticalAlignment = VerticalAlignment.Center
        });
        contextRow.Children.Add(_contextLengthBox);
        contextStack.Children.Add(contextRow);
        contextStack.Children.Add(_contextHint);

        var composerContent = new StackPanel { Spacing = _compact ? 6 : 8 };
        composerContent.Children.Add(inputRow);
        composerContent.Children.Add(imageRow);
        composerContent.Children.Add(options);
        composerContent.Children.Add(contextStack);
        var composerCard = new Border
        {
            Child = composerContent,
            Background = _cardBrush,
            BorderBrush = _borderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = _compact ? new Thickness(10) : new Thickness(12),
            Margin = _compact ? new Thickness(0, 6, 0, 0) : new Thickness(0, 10, 0, 0)
        };

        // ---- 主体：左侧聊天，右侧三个快捷入口 ----
        var leftColumn = new Grid();
        leftColumn.RowDefinitions.Add(new RowDefinition(new GridLength(1, GridUnitType.Star)));
        leftColumn.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        leftColumn.Children.Add(logCard);
        Grid.SetRow(composerCard, 1);
        leftColumn.Children.Add(composerCard);

        var main = new Grid();
        main.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        main.Children.Add(leftColumn);
        if (!_compact)
        {
            main.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(238)));
            var rail = BuildRightRail();
            rail.Margin = new Thickness(12, 0, 0, 0);
            Grid.SetColumn(rail, 1);
            main.Children.Add(rail);
        }

        var root = new Grid { Margin = _compact ? new Thickness(0) : new Thickness(0, 0, 4, 8) };
        root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        root.RowDefinitions.Add(new RowDefinition(new GridLength(1, GridUnitType.Star)));
        root.Children.Add(topBar);
        Grid.SetRow(main, 1);
        root.Children.Add(main);
        Content = root;

        AttachedToVisualTree += (_, _) => ApplyTheme();
        Loaded += (_, _) =>
        {
            ApplyTheme();
            if (_busy)
            {
                return;
            }

            UpdateStatus();
            if (!_historyLoaded || (ConversationStore.Current?.Version ?? -1) != _historyVersion)
            {
                LoadHistory();
            }

            Dispatcher.UIThread.Post(() => _logScroll.ScrollToEnd());
            _input.Focus();
        };

        UpdateContextHint();
        LoadHistory();
        UpdateStatus();
    }

    private Border BuildRightRail()
    {
        var stack = new StackPanel { Spacing = 10 };
        stack.Children.Add(new TextBlock
        {
            Text = "快捷入口",
            FontSize = 15,
            FontWeight = FontWeight.SemiBold
        });
        stack.Children.Add(new TextBlock
        {
            Text = "查看模型技能、Agent 定时任务，或打开 CASL 自动化控制窗口。",
            FontSize = 12,
            Opacity = 0.65,
            TextWrapping = TextWrapping.Wrap
        });
        stack.Children.Add(CreateRailButton(
            "大模型 Skills",
            "查看当前注入系统提示词的技能内容",
            () => AgentInfoDialogs.ShowSkillsAsync(this)));
        stack.Children.Add(CreateRailButton(
            "定时任务",
            "查看 Agent 调度器中保存的定时任务",
            () => AgentInfoDialogs.ShowSchedulesAsync(this)));
        stack.Children.Add(CreateRailButton(
            "CASL 自动化",
            "打开 CASL 任务控制窗口，查看或启停任务",
            () => CaslTaskDialog.ShowAsync(this)));
        stack.Children.Add(new TextBlock
        {
            Text = "API、模型、记忆等设置请前往「AI 组件设置」。",
            FontSize = 11,
            Opacity = 0.55,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0)
        });

        return new Border
        {
            Child = stack,
            Background = _cardBrush,
            BorderBrush = _borderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14),
            VerticalAlignment = VerticalAlignment.Top
        };
    }

    private Button CreateRailButton(string title, string subtitle, Func<Task> onClick)
    {
        var content = new StackPanel { Spacing = 2 };
        content.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 13,
            FontWeight = FontWeight.SemiBold
        });
        content.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = 11,
            Opacity = 0.6,
            TextWrapping = TextWrapping.Wrap
        });
        var button = new Button
        {
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(12, 9),
            Margin = new Thickness(0, 0, 0, 2)
        };
        button.Click += async (_, _) =>
        {
            try
            {
                await onClick();
            }
            catch (Exception ex)
            {
                SetStatusMessage("打开窗口失败：" + ex.Message);
            }
        };
        return button;
    }

    private static Control CreateLabeledToggle(string label, ToggleSwitch toggle)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Margin = new Thickness(0, 0, 16, 8),
            VerticalAlignment = VerticalAlignment.Center
        };
        panel.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 12,
            Opacity = 0.8,
            VerticalAlignment = VerticalAlignment.Center
        });
        panel.Children.Add(toggle);
        return panel;
    }

    private Border CreateBadge(string text)
    {
        return new Border
        {
            Background = new SolidColorBrush(Color.Parse("#260078D4")),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8, 2),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = text,
                FontSize = 10,
                FontWeight = FontWeight.SemiBold,
                Foreground = _accentBrush
            }
        };
    }

    private void ApplyTheme()
    {
        var dark = (TopLevel.GetTopLevel(this)?.ActualThemeVariant ?? ThemeVariant.Dark) == ThemeVariant.Dark;
        _cardBrush.Color = Color.Parse(dark ? "#2A2A2A" : "#FFFFFF");
        _borderBrush.Color = Color.Parse(dark ? "#3C3C3C" : "#E5E5E5");
        _subtleBrush.Color = Color.Parse(dark ? "#202020" : "#F6F6F6");
        _accentBrush.Color = Color.Parse(dark ? "#60CDFF" : "#0078D4");
        _userBubbleBrush.Color = Color.Parse(dark ? "#1E3A5F" : "#E7F2FF");
        _userBubbleBorderBrush.Color = Color.Parse(dark ? "#2D5484" : "#B8D8FF");
    }

    private void LoadHistory()
    {
        var store = ConversationStore.Current;
        _logPanel.Children.Clear();
        _emptyState = null;

        if (store is null)
        {
            _historyLoaded = false;
            _historyVersion = -1;
            AppendEmptyState("聊天记录服务尚未就绪。");
            UpdateHistoryLabel(0);
            return;
        }

        var turns = store.Turns;
        if (turns.Count == 0)
        {
            AppendEmptyState("还没有历史聊天记录，输入指令开始对话。");
        }
        else
        {
            foreach (var turn in turns)
            {
                var isAssistant = string.Equals(turn.Role, "assistant", StringComparison.OrdinalIgnoreCase);
                var role = isAssistant ? "助手" : (string.Equals(turn.Role, "user", StringComparison.OrdinalIgnoreCase) ? "你" : turn.Role);
                var text = DescribeHistoryContent(turn.Role, turn.Content);
                var footer = isAssistant
                    ? FormatReplyFooter(turn.PromptCacheHitTokens, turn.PromptCacheMissTokens, turn.CostCny)
                    : null;
                AppendLine(
                    role,
                    text,
                    false,
                    null,
                    string.IsNullOrWhiteSpace(turn.CreatedAt) ? null : turn.CreatedAt,
                    false,
                    footer);
            }

            Dispatcher.UIThread.Post(() => _logScroll.ScrollToEnd());
        }

        _historyLoaded = true;
        _historyVersion = store.Version;
        UpdateHistoryLabel(turns.Count);
        UpdateStatus();
    }

    private void AppendEmptyState(string message)
    {
        var stack = new StackPanel { Spacing = 10 };
        stack.Children.Add(new TextBlock
        {
            Text = message,
            FontSize = 13.5,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap
        });
        stack.Children.Add(new TextBlock
        {
            Text = "可以点下面的示例直接提问，或者自己输入。",
            FontSize = 12,
            Opacity = 0.65,
            TextWrapping = TextWrapping.Wrap
        });

        var examples = new WrapPanel();
        examples.Children.Add(CreateExampleButton("下节课是什么？要准备什么？"));
        examples.Children.Add(CreateExampleButton("每天 7:20 提醒值日生擦黑板"));
        examples.Children.Add(CreateExampleButton("周四第 3 节临时改成数学"));
        examples.Children.Add(CreateExampleButton("把下课提醒改成“记得喝水”"));
        stack.Children.Add(examples);

        _emptyState = new Border
        {
            Child = stack,
            Background = _cardBrush,
            BorderBrush = _borderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16),
            Margin = new Thickness(0, 4, 0, 4)
        };
        _logPanel.Children.Add(_emptyState);
    }

    private Button CreateExampleButton(string text)
    {
        var button = new Button
        {
            Content = text,
            Margin = new Thickness(0, 0, 8, 8),
            FontSize = 12,
            Padding = new Thickness(12, 5)
        };
        button.Click += async (_, _) => await SendAsync(text);
        return button;
    }

    private async Task SendAsync(string text)
    {
        if (_busy || _service is null)
        {
            return;
        }

        var instruction = (text ?? string.Empty).Trim();
        if (instruction.Length == 0)
        {
            return;
        }

        var images = _pendingImages.ToList();
        _input.Text = string.Empty;
        _settings.LastPrompt = instruction;
        _settingsStore?.Save();

        AppendLine("你", images.Count > 0 ? $"{instruction}（附 {images.Count} 张图片）" : instruction, false, images, DateTime.Now.ToString("HH:mm"));
        SetBusy(true);

        _cts = new CancellationTokenSource();
        var progress = new Progress<AgentTrace>(OnTrace);
        try
        {
            var result = await _service.RunAsync(instruction, images, progress, _cts.Token);
            if (result.Success)
            {
                var cacheTotal = result.PromptCacheHitTokens + result.PromptCacheMissTokens;
                var cacheText = cacheTotal > 0
                    ? $"，缓存命中 {result.PromptCacheHitTokens}/{cacheTotal}（{result.CacheHitRate * 100:0.0}%）"
                    : string.Empty;
                var costText = result.CostCny.HasValue
                    ? $"，本次消耗 ¥{result.CostCny.Value:0.0000}"
                    : string.Empty;
                _status.Text = $"完成：用时 {result.DurationMs / 1000.0:0.0} 秒，{result.Rounds} 轮对话，执行动作 {result.ToolCalls} 次{cacheText}{costText}。";
                AppendLine(
                    result.IsQuestion ? "助手（询问）" : "助手",
                    result.Answer,
                    false,
                    null,
                    DateTime.Now.ToString("HH:mm"),
                    footer: FormatReplyFooter(result.PromptCacheHitTokens, result.PromptCacheMissTokens, result.CostCny));
                if (images.Count > 0)
                {
                    _pendingImages.Clear();
                    UpdateImageInfo();
                }

                var store = ConversationStore.Current;
                if (store is not null)
                {
                    _historyVersion = store.Version;
                    UpdateHistoryLabel(store.Count);
                }
            }
            else
            {
                _status.Text = "执行失败。";
                AppendLine("助手", result.Error ?? "未知错误", false, null, DateTime.Now.ToString("HH:mm"));
            }
        }
        catch (OperationCanceledException)
        {
            _status.Text = "已停止。";
            AppendLine("助手", "本次执行已停止。", false, null, DateTime.Now.ToString("HH:mm"));
        }
        catch (Exception ex)
        {
            _status.Text = "执行异常。";
            AppendLine("助手", ex.Message, false, null, DateTime.Now.ToString("HH:mm"));
        }
        finally
        {
            SetBusy(false);
            _cts?.Dispose();
            _cts = null;
            Dispatcher.UIThread.Post(() => _input.Focus());
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _sendButton.IsEnabled = !busy;
        _stopButton.IsEnabled = busy;
        _input.IsEnabled = !busy;
        _clearButton.IsEnabled = !busy;
    }

    private void OnTrace(AgentTrace trace)
    {
        if (trace is null)
        {
            return;
        }

        switch (trace.Kind)
        {
            case "status":
                _status.Text = trace.Text;
                break;
            case "notice":
                AppendLine("提示", trace.Text, true);
                break;
            case "tool":
                AppendLine("调用", $"{trace.Text} {Truncate(trace.Detail, 220)}", true);
                break;
            case "tool-ok":
                AppendLine("结果", $"{trace.Text}：{Truncate(trace.Detail, 320)}", true);
                break;
            case "tool-fail":
                AppendLine("失败", $"{trace.Text}：{Truncate(trace.Detail, 320)}", true);
                break;
        }
    }

    private void AppendLine(
        string role,
        string text,
        bool isMeta = false,
        IReadOnlyList<ChatImage> images = null,
        string time = null,
        bool scrollToEnd = true,
        string footer = null)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => AppendLine(role, text, isMeta, images, time, scrollToEnd, footer));
            return;
        }

        if (!isMeta && _emptyState is not null)
        {
            _logPanel.Children.Remove(_emptyState);
            _emptyState = null;
        }

        if (_logPanel.Children.Count > 600)
        {
            _logPanel.Children.RemoveAt(0);
        }

        if (isMeta)
        {
            var label = string.IsNullOrWhiteSpace(role) ? string.Empty : role + "：";
            _logPanel.Children.Add(new TextBlock
            {
                Text = label + (text ?? string.Empty),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11.5,
                Opacity = 0.65,
                Margin = new Thickness(4, 0, 0, 0)
            });
        }
        else
        {
            var isUser = string.Equals(role, "你", StringComparison.Ordinal);
            var roleLabel = string.IsNullOrWhiteSpace(time) ? role : $"{role} · {time}";
            var bubbleContent = new StackPanel { Spacing = 4 };
            bubbleContent.Children.Add(new TextBlock
            {
                Text = roleLabel,
                FontSize = 10.5,
                Opacity = 0.6,
                Foreground = isUser ? _accentBrush : null
            });
            bubbleContent.Children.Add(new TextBlock
            {
                Text = text ?? string.Empty,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13.5
            });

            if (images is { Count: > 0 })
            {
                try
                {
                    var strip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                    foreach (var image in images)
                    {
                        using var ms = new MemoryStream(image.Data);
                        var bitmap = new Bitmap(ms);
                        strip.Children.Add(new Image
                        {
                            Source = bitmap,
                            Height = 96,
                            Stretch = Stretch.Uniform
                        });
                    }

                    bubbleContent.Children.Add(strip);
                }
                catch
                {
                    // 预览失败不影响发送。
                }
            }

            if (!string.IsNullOrWhiteSpace(footer))
            {
                bubbleContent.Children.Add(new TextBlock
                {
                    Text = footer,
                    FontSize = 10.5,
                    Opacity = 0.7,
                    Foreground = _accentBrush,
                    Margin = new Thickness(0, 2, 0, 0),
                    TextWrapping = TextWrapping.Wrap
                });
            }

            _logPanel.Children.Add(new Border
            {
                Child = bubbleContent,
                Background = isUser ? _userBubbleBrush : _cardBrush,
                BorderBrush = isUser ? _userBubbleBorderBrush : _borderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, 8),
                MaxWidth = 620,
                HorizontalAlignment = isUser ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Margin = isUser ? new Thickness(48, 0, 0, 0) : new Thickness(0, 0, 48, 0)
            });
        }

        if (scrollToEnd)
        {
            Dispatcher.UIThread.Post(() => _logScroll.ScrollToEnd());
        }
    }

    private void ClearConversation()
    {
        if (_busy)
        {
            return;
        }

        var store = ConversationStore.Current;
        try
        {
            store?.Clear();
        }
        catch
        {
            // 清理失败不影响界面继续使用。
        }

        _logPanel.Children.Clear();
        _emptyState = null;
        _historyLoaded = true;
        _historyVersion = store?.Version ?? -1;
        AppendEmptyState("已清空对话记录。输入指令开始新的对话。");
        UpdateHistoryLabel(0);
        UpdateStatus();
    }

    private void UpdateHistoryLabel(int count)
    {
        _historyLabel.Text = count <= 0
            ? "暂无历史记录"
            : $"共 {count} 条 · 可向上滚动查看";
    }

    private void UpdateContextHint()
    {
        if (_settings.EnableContext)
        {
            var count = Math.Clamp(_settings.ContextMaxTurns, 0, 60);
            _contextHint.Text = count == 0
                ? "当前只发送本轮消息；历史聊天记录仍会保存在本地。"
                : $"最多把最近 {count} 条历史消息发给模型；0 表示只发送本轮消息。";
        }
        else
        {
            _contextHint.Text = "已关闭上下文携带；历史聊天记录仍会保留在本地，但不会发给模型。";
        }
    }

    private void UpdateStatus()
    {
        if (_service is null)
        {
            _status.Text = "插件服务尚未就绪，请重启 ClassIsland。";
            return;
        }

        if (!_service.IsApiConfigured)
        {
            _status.Text = "尚未配置 API：" + _service.ApiConfigError + "。请前往「AI 组件设置」填写。";
            return;
        }

        var carry = _settings.EnableContext ? Math.Clamp(_settings.ContextMaxTurns, 0, 60) : 0;
        if (_compact)
        {
            _status.Text = _settings.EnableContext
                ? $"已就绪 · {_service.ModelName} · 上下文 {carry} 条"
                : $"已就绪 · {_service.ModelName} · 上下文已关闭";
            return;
        }

        _status.Text = $"API 已配置：{_service.ModelName} · {_service.ToolCount} 个工具 · 上下文携带 {carry} 条历史消息";
    }

    private void SetStatusMessage(string message)
    {
        _status.Text = message;
    }

    private void OnInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        e.Handled = true;
        _ = SendAsync(_input.Text);
    }

    private async void OnSendClick(object sender, RoutedEventArgs e)
    {
        await SendAsync(_input.Text);
    }

    private void OnStopClick(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
    }

    private async void OnAttachClick(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var remaining = MaxImages - _pendingImages.Count;
        if (remaining <= 0)
        {
            AppendLine("提示", $"一次最多附加 {MaxImages} 张图片。", true);
            return;
        }

        try
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel?.StorageProvider is null)
            {
                AppendLine("提示", "当前环境无法打开文件选择器。", true);
                return;
            }

            var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "选择图片",
                AllowMultiple = remaining > 1,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("图片")
                    {
                        Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.gif", "*.webp", "*.bmp" }
                    }
                }
            });

            foreach (var file in files.Take(remaining))
            {
                await using var stream = await file.OpenReadAsync();
                using var buffer = new MemoryStream();
                await stream.CopyToAsync(buffer);
                if (buffer.Length <= 0)
                {
                    continue;
                }

                if (buffer.Length > MaxImageBytes)
                {
                    AppendLine("提示", $"图片 {file.Name} 超过 10MB，已跳过。", true);
                    continue;
                }

                // 附件保存原始文件的完整字节；对话区里高度 96 的预览只是界面缩略显示，不参与发送。
                _pendingImages.Add(new ChatImage
                {
                    FileName = file.Name,
                    MediaType = MediaTypeFromExtension(Path.GetExtension(file.Name ?? string.Empty)),
                    Data = buffer.ToArray()
                });
            }

            UpdateImageInfo();
        }
        catch (Exception ex)
        {
            AppendLine("提示", "选择图片失败：" + ex.Message, true);
        }
    }

    private static string MediaTypeFromExtension(string extension)
    {
        return extension?.ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            ".bmp" => "image/bmp",
            _ => "image/png"
        };
    }

    private void UpdateImageInfo()
    {
        if (_pendingImages.Count == 0)
        {
            _imageInfo.Text = "未选择图片";
            return;
        }

        var names = string.Join("、", _pendingImages.Select(image => image.FileName));
        var route = VisionModelSupport.Resolve(_settings.ApiEndpoint, _settings.ApiModel, _settings.VisionModel, hasImages: true);
        var routeNote = !string.IsNullOrWhiteSpace(route.Error)
            ? $"（{route.Error}）"
            : route.SwitchedFromPrimary
                ? $"（当前主模型 {_settings.ApiModel} 不支持图片，发送时自动改用视觉模型 {route.Model}）"
                : string.Empty;
        _imageInfo.Text = $"已选择 {_pendingImages.Count} 张：{names}（原图完整大小，随下一条消息发送）{routeNote}";
    }

    private static string DescribeHistoryContent(string role, string content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return content ?? string.Empty;
        }

        var trimmed = content.Trim();
        if (!string.Equals(role, "assistant", StringComparison.OrdinalIgnoreCase) || !trimmed.StartsWith('{'))
        {
            return trimmed;
        }

        try
        {
            using var document = JsonDocument.Parse(trimmed);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("reply", out var reply) && reply.ValueKind == JsonValueKind.String)
                {
                    return reply.GetString() ?? trimmed;
                }

                if (root.TryGetProperty("ask", out var ask) && ask.ValueKind == JsonValueKind.String)
                {
                    return "（提问）" + (ask.GetString() ?? string.Empty);
                }
            }
        }
        catch (JsonException)
        {
            // 不是协议 JSON，原样显示。
        }

        return trimmed;
    }

    /// <summary>生成每条 assistant 回复末尾的缓存命中率与费用说明；缺数据时显示占位符。</summary>
    private static string FormatReplyFooter(long hitTokens, long missTokens, decimal? costCny)
    {
        var total = Math.Max(0, hitTokens) + Math.Max(0, missTokens);
        var cacheText = total > 0
            ? $"缓存命中率 {(double)Math.Max(0, hitTokens) / total * 100d:0.0}%（{hitTokens}/{total}）"
            : "缓存命中率 —";
        var costText = costCny.HasValue
            ? $"本次消耗 ¥{costCny.Value:0.0000}"
            : "本次消耗 —";
        return $"{cacheText} · {costText}";
    }

    private static string Truncate(string text, int maxLength)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= maxLength)
        {
            return text ?? string.Empty;
        }

        return text.Substring(0, maxLength) + "…";
    }

    private static AgentService TryResolveService()
    {
        try
        {
            return IAppHost.TryGetService<AgentService>();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>窗口关闭时取消仍在进行的请求，避免后台继续消耗 API。</summary>
    internal void CancelActiveRequest()
    {
        try
        {
            _cts?.Cancel();
        }
        catch
        {
            // 已经结束或释放时忽略。
        }
    }
}
