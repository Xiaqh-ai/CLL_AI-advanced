using System.Text.Json;
using System.Text;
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
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Enums.SettingsWindow;
using ClassIsland.Shared;

namespace AIIsland.Agent.Views;

/// <summary>
/// 设置窗口中的「AI 组件设置」页面（API、CASL、记忆等）；聊天页面见 <see cref="AgentChatPage"/>。
/// 界面完全用代码构建，插件不需要额外的 XAML 编译流程。
/// </summary>
[SettingsPageInfo(
    "aiagent.settings",
    "AI 组件设置",
    "\uE713",
    "\uE713",
    SettingsPageCategory.External)]
public sealed class AgentSettingsPage : SettingsPageBase
{
    private readonly AgentSettingsStore _settingsStore;
    private readonly AgentSettings _settings;
    private readonly AgentService _service;

    private readonly TextBlock _status;
    private TextBox _customToneBox;
    private TextBlock _dataInfo;
    private TextBox _memoryText;
    private ToggleSwitch _caslToggle;
    private TextBlock _caslStatus;
    private bool _syncingCaslToggle;
    private readonly SolidColorBrush _cardBrush = new(Color.Parse("#2A2A2A"));
    private readonly SolidColorBrush _borderBrush = new(Color.Parse("#3C3C3C"));
    private readonly SolidColorBrush _subtleBrush = new(Color.Parse("#202020"));
    private readonly SolidColorBrush _accentBrush = new(Color.Parse("#60CDFF"));
    private ScrollViewer _pageScroll;

    public AgentSettingsPage()
    {
        _settingsStore = Plugin.Instance?.SettingsStore;
        _settings = _settingsStore?.Current ?? new AgentSettings();
        _service = TryResolveService();

        _status = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Opacity = 0.85,
            VerticalAlignment = VerticalAlignment.Center
        };

        // ---- 顶部：标题、说明与运行状态 ----
        var hero = new StackPanel { Spacing = 5, Margin = new Thickness(0, 0, 0, 4) };
        var heroBadges = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6
        };
        heroBadges.Children.Add(CreateBadge("AIIsland Agent"));
        heroBadges.Children.Add(CreateBadge("组件设置"));
        hero.Children.Add(heroBadges);
        hero.Children.Add(new TextBlock
        {
            Text = "配置 API 与模型、CASL 自动化、长期记忆等组件；聊天请前往「AI 对话」页面。",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Opacity = 0.65
        });

        var statusDot = new Border
        {
            Width = 8,
            Height = 8,
            CornerRadius = new CornerRadius(4),
            Background = _accentBrush,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 4, 8, 0)
        };
        var statusRow = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 2, 0, 0) };
        DockPanel.SetDock(statusDot, Dock.Left);
        statusRow.Children.Add(statusDot);
        statusRow.Children.Add(_status);
        hero.Children.Add(new Border
        {
            Child = statusRow,
            Background = _cardBrush,
            BorderBrush = _borderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 8),
            Margin = new Thickness(0, 7, 0, 0)
        });

        // ---- 组件卡片 ----
        var page = new StackPanel { Margin = new Thickness(0, 0, 4, 16) };
        page.Children.Add(hero);
        page.Children.Add(BuildCaslCard());
        page.Children.Add(BuildCard(
            "API 与模型",
            "填写 OpenAI 兼容接口；模型列表可直接从接口刷新。",
            "OpenAI 兼容",
            BuildApiPanel()));
        page.Children.Add(BuildMemoryCard());

        _pageScroll = new ScrollViewer
        {
            Content = page,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = true
        };
        Content = _pageScroll;

        AttachedToVisualTree += (_, _) => ApplyTheme();
        Loaded += async (_, _) =>
        {
            ApplyTheme();
            // 设置窗口会自动把键盘焦点交给第一个输入框，导致页面打开时跳过顶部内容。
            await Task.Delay(150);
            _pageScroll.Offset = new Vector(0, 0);
            _pageScroll.Focus();
        };

        UpdateAvailabilityStatus();
    }
    private Border BuildCard(string title, string subtitle, string badge, Control content)
    {
        var stack = new StackPanel { Spacing = 10 };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        titleRow.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 15,
            FontWeight = FontWeight.SemiBold
        });
        if (!string.IsNullOrWhiteSpace(badge))
        {
            titleRow.Children.Add(CreateBadge(badge));
        }

        stack.Children.Add(titleRow);
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            stack.Children.Add(new TextBlock
            {
                Text = subtitle,
                FontSize = 12,
                Opacity = 0.65,
                TextWrapping = TextWrapping.Wrap
            });
        }

        stack.Children.Add(content);
        return new Border
        {
            Child = stack,
            Background = _cardBrush,
            BorderBrush = _borderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16),
            Margin = new Thickness(0, 0, 0, 12)
        };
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
    }

    private Border BuildMemoryCard()
    {
        _dataInfo = new TextBlock
        {
            Text = "记忆服务就绪后，可在这里查看、导入或导出长期记忆。",
            FontSize = 12,
            Opacity = 0.65,
            TextWrapping = TextWrapping.Wrap
        };
        _memoryText = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            MinHeight = 140,
            MaxHeight = 260,
            IsVisible = false,
            Background = _subtleBrush,
            BorderBrush = _borderBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10)
        };
        var actions = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        actions.Children.Add(CreateViewMemoryButton());
        actions.Children.Add(CreateExportMemoryButton());
        actions.Children.Add(CreateImportMemoryButton());
        actions.Children.Add(CreateClearMemoryButton());
        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(_dataInfo);
        content.Children.Add(actions);
        content.Children.Add(_memoryText);
        return BuildCard(
            "记忆与对话数据",
            "查看或迁移长期记忆；聊天记录请在「AI 对话」中上翻查看。",
            "记忆",
            content);
    }

    private void SetDataMessage(string message)
    {
        if (_dataInfo is not null)
        {
            _dataInfo.Text = message;
        }
    }

    private static string BuildMemoryText(MemoryStore store)
    {
        var items = store.Items;
        var builder = new StringBuilder();
        builder.AppendLine($"共 {items.Count} 条记忆");
        foreach (var item in items)
        {
            builder.AppendLine($"[{item.Kind}] {item.Text}（{item.CreatedAt:yyyy-MM-dd HH:mm}）");
        }

        return builder.ToString();
    }

    private StackPanel BuildApiPanel()
    {
        var endpointBox = new TextBox
        {
            Text = _settings.ApiEndpoint,
            Watermark = "https://api.deepseek.com/chat/completions",
            FontSize = 12
        };
        endpointBox.TextChanged += (_, _) =>
        {
            _settings.ApiEndpoint = endpointBox.Text ?? string.Empty;
            _settingsStore?.Save();
            UpdateAvailabilityStatus();
        };

        var modelBox = new TextBox
        {
            Text = _settings.ApiModel,
            Watermark = "deepseek-flash",
            FontSize = 12
        };
        modelBox.TextChanged += (_, _) =>
        {
            _settings.ApiModel = modelBox.Text ?? string.Empty;
            _settingsStore?.Save();
            UpdateAvailabilityStatus();
        };

        var modelPreset = new ComboBox
        {
            FontSize = 12,
            PlaceholderText = "点击「刷新模型」从接口获取",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var modelListHint = new TextBlock
        {
            Text = "模型列表来自接口的 /models（需先填好接口地址与 API Key）",
            FontSize = 10,
            Opacity = 0.6,
            TextWrapping = TextWrapping.Wrap
        };

        modelPreset.SelectionChanged += (_, _) =>
        {
            if (modelPreset.SelectedItem is string selected && !string.IsNullOrWhiteSpace(selected))
            {
                _settings.ApiModel = selected;
                _settingsStore?.Save();
                if (!string.Equals(modelBox.Text, selected, StringComparison.Ordinal))
                {
                    modelBox.Text = selected;
                }

                UpdateAvailabilityStatus();
                modelListHint.Text = $"已切换到模型：{selected}";
            }
        };

        var refreshModelsButton = new Button
        {
            Content = "刷新模型",
            FontSize = 11,
            Margin = new Thickness(4, 0, 0, 0)
        };
        refreshModelsButton.Click += async (_, _) =>
        {
            if (_service is null)
            {
                modelListHint.Text = "插件服务尚未就绪。";
                return;
            }

            refreshModelsButton.IsEnabled = false;
            modelListHint.Text = "正在获取模型列表…";
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                var result = await _service.ListModelsAsync(cts.Token);
                if (result.Success)
                {
                    modelPreset.Items.Clear();
                    foreach (var id in result.Models)
                    {
                        modelPreset.Items.Add(id);
                    }

                    var current = (modelBox.Text ?? string.Empty).Trim();
                    string target = null;
                    foreach (var item in modelPreset.Items)
                    {
                        if (item is string id && string.Equals(id, current, StringComparison.OrdinalIgnoreCase))
                        {
                            target = id;
                            break;
                        }
                    }

                    var autoSwitched = false;
                    if (target is null)
                    {
                        // 当前模型不在接口返回的列表里（例如接口已下线该模型）：自动切到可用模型。
                        foreach (var item in modelPreset.Items)
                        {
                            if (item is string id && string.Equals(id, "deepseek-chat", StringComparison.OrdinalIgnoreCase))
                            {
                                target = id;
                                break;
                            }
                        }

                        if (target is null)
                        {
                            foreach (var item in modelPreset.Items)
                            {
                                if (item is string id)
                                {
                                    target = id;
                                    break;
                                }
                            }
                        }

                        autoSwitched = target is not null;
                    }

                    if (target is not null)
                    {
                        modelPreset.SelectedItem = target;
                        if (!string.Equals(modelBox.Text, target, StringComparison.Ordinal))
                        {
                            modelBox.Text = target;
                        }
                    }

                    modelListHint.Text = autoSwitched
                        ? $"已获取 {result.Models.Count} 个模型，并自动切换到 {target}（原模型 {current} 不在列表中）"
                        : $"已从 {result.Source} 获取 {result.Models.Count} 个模型，当前模型：{target}";
                }
                else
                {
                    modelListHint.Text = "获取失败：" + result.Error;
                }
            }
            catch (OperationCanceledException)
            {
                modelListHint.Text = "获取模型列表超时。";
            }
            catch (Exception ex)
            {
                modelListHint.Text = "获取失败：" + ex.Message;
            }
            finally
            {
                refreshModelsButton.IsEnabled = true;
            }
        };

        var modelPresetRow = new DockPanel
        {
            LastChildFill = true,
            Margin = new Thickness(0, 4, 0, 0)
        };
        DockPanel.SetDock(refreshModelsButton, Dock.Right);
        modelPresetRow.Children.Add(refreshModelsButton);
        modelPresetRow.Children.Add(modelPreset);

        var keyBox = new TextBox
        {
            Text = _settings.ApiKey,
            Watermark = "填写 API Key",
            PasswordChar = '●',
            FontSize = 12
        };
        keyBox.TextChanged += (_, _) =>
        {
            _settings.ApiKey = keyBox.Text ?? string.Empty;
            _settingsStore?.Save();
            UpdateAvailabilityStatus();
        };

        var endpointStack = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 6, 0) };
        endpointStack.Children.Add(new TextBlock { Text = "接口地址（OpenAI 兼容 /chat/completions）", FontSize = 11, Opacity = 0.7 });
        endpointStack.Children.Add(endpointBox);

        var modelStack = new StackPanel { Spacing = 2, Margin = new Thickness(6, 0, 0, 0) };
        modelStack.Children.Add(new TextBlock { Text = "模型名称（图片输入需视觉模型）", FontSize = 11, Opacity = 0.7 });
        modelStack.Children.Add(modelBox);
        modelStack.Children.Add(modelPresetRow);
        modelStack.Children.Add(modelListHint);

        var visionBox = new TextBox
        {
            Text = _settings.VisionModel,
            Watermark = VisionModelSupport.DefaultDeepSeekVisionModel,
            FontSize = 12,
            Margin = new Thickness(0, 6, 0, 0)
        };
        visionBox.TextChanged += (_, _) =>
        {
            _settings.VisionModel = visionBox.Text ?? string.Empty;
            _settingsStore?.Save();
        };
        modelStack.Children.Add(new TextBlock
        {
            Text = "视觉模型（DeepSeek 官方主模型不支持图片时，带图提问自动改用）",
            FontSize = 11,
            Opacity = 0.7,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0)
        });
        modelStack.Children.Add(visionBox);

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        row.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        Grid.SetColumn(modelStack, 1);
        row.Children.Add(endpointStack);
        row.Children.Add(modelStack);

        var keyStack = new StackPanel { Spacing = 2, Margin = new Thickness(0, 4, 0, 0) };
        keyStack.Children.Add(new TextBlock { Text = "API Key（只保存在本机插件配置目录的 agent-settings.json）", FontSize = 11, Opacity = 0.7 });
        keyStack.Children.Add(keyBox);

        var thinkingCombo = new ComboBox { FontSize = 12, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0) };
        foreach (var item in new[] { "自动", "低", "中", "高" })
        {
            thinkingCombo.Items.Add(item);
        }

        thinkingCombo.SelectedItem = ThinkingEffortLabel(_settings.ThinkingEffort);
        thinkingCombo.SelectionChanged += (_, _) =>
        {
            _settings.ThinkingEffort = ThinkingEffortValue(thinkingCombo.SelectedItem as string);
            _settingsStore?.Save();
        };

        var deepThinking = new CheckBox
        {
            Content = "深度思考",
            FontSize = 12,
            IsChecked = _settings.EnableDeepThinking,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        deepThinking.IsCheckedChanged += (_, _) =>
        {
            _settings.EnableDeepThinking = deepThinking.IsChecked == true;
            _settingsStore?.Save();
        };

        var toneCombo = new ComboBox { FontSize = 12, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0) };
        foreach (var tone in TonePresets)
        {
            toneCombo.Items.Add(tone);
        }

        toneCombo.SelectedItem = string.IsNullOrWhiteSpace(_settings.Tone) ? "默认" : _settings.Tone;
        toneCombo.SelectionChanged += (_, _) =>
        {
            _settings.Tone = toneCombo.SelectedItem as string ?? "默认";
            if (_customToneBox is not null)
            {
                _customToneBox.IsVisible = _settings.Tone == "自定义";
            }

            _settingsStore?.Save();
        };

        _customToneBox = new TextBox
        {
            Text = _settings.CustomTone,
            Watermark = "自定义语气，例如：像班主任一样亲切",
            FontSize = 12,
            IsVisible = _settings.Tone == "自定义",
            MinWidth = 220,
            VerticalAlignment = VerticalAlignment.Center
        };
        _customToneBox.TextChanged += (_, _) =>
        {
            _settings.CustomTone = _customToneBox.Text ?? string.Empty;
            _settingsStore?.Save();
        };

        var tuneRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Margin = new Thickness(0, 6, 0, 0)
        };
        tuneRow.Children.Add(Labeled("思考强度", thinkingCombo));
        tuneRow.Children.Add(deepThinking);
        tuneRow.Children.Add(Labeled("语气", toneCombo));
        tuneRow.Children.Add(_customToneBox);

        var panel = new StackPanel { Spacing = 0, Margin = new Thickness(0, 0, 0, 6) };
        panel.Children.Add(row);
        panel.Children.Add(keyStack);
        panel.Children.Add(tuneRow);
        return panel;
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

    private static readonly string[] TonePresets = { "默认", "简洁", "活泼", "严肃", "温柔", "幽默", "自定义" };

    private static string ThinkingEffortLabel(string value)
    {
        return value?.ToLowerInvariant() switch
        {
            "low" => "低",
            "medium" => "中",
            "high" => "高",
            _ => "自动"
        };
    }

    private static string ThinkingEffortValue(string label)
    {
        return label switch
        {
            "低" => "Low",
            "中" => "Medium",
            "高" => "High",
            _ => "Auto"
        };
    }

    private static StackPanel Labeled(string title, Control control)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center
        };
        panel.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 11,
            Opacity = 0.7,
            VerticalAlignment = VerticalAlignment.Center
        });
        panel.Children.Add(control);
        return panel;
    }

    private Button CreateViewMemoryButton()
    {
        var button = new Button { Content = "查看记忆", Margin = new Thickness(0, 0, 8, 8), FontSize = 12, Padding = new Thickness(12, 5) };
        button.Click += (_, _) => ShowMemory();
        return button;
    }

    private Button CreateClearMemoryButton()
    {
        var button = new Button { Content = "清空记忆", Margin = new Thickness(0, 0, 8, 8), FontSize = 12, Padding = new Thickness(12, 5) };
        button.Click += (_, _) => ClearMemory();
        return button;
    }

    private Button CreateExportMemoryButton()
    {
        var button = new Button { Content = "导出记忆（JSON）", Margin = new Thickness(0, 0, 8, 8), FontSize = 12, Padding = new Thickness(12, 5) };
        button.Click += async (_, _) => await ExportMemoryAsync();
        return button;
    }

    private Button CreateImportMemoryButton()
    {
        var button = new Button { Content = "导入记忆（JSON）", Margin = new Thickness(0, 0, 8, 8), FontSize = 12, Padding = new Thickness(12, 5) };
        button.Click += async (_, _) => await ImportMemoryFromFileAsync();
        return button;
    }

    private async void OnViewCaslTasksClick(object sender, RoutedEventArgs e)
    {
        try
        {
            await CaslTaskDialog.ShowAsync(this);
        }
        catch (Exception ex)
        {
            SetDataMessage("打开 CASL 自动化任务对话框失败：" + ex.Message);
        }
        finally
        {
            SyncCaslControls();
        }
    }

    private Control BuildCaslCard()
    {
        _caslStatus = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 0)
        };
        _caslToggle = new ToggleSwitch
        {
            Name = "CaslSettingsToggle",
            IsChecked = _settings.EnableCasl,
            OnContent = "已启用",
            OffContent = "已禁用",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0)
        };
        ToolTip.SetTip(_caslToggle, "关闭后所有 CASL 时间任务和事件触发任务都不会执行，已有任务会保留");
        _caslToggle.IsCheckedChanged += (_, _) =>
        {
            if (_syncingCaslToggle)
            {
                return;
            }

            _settings.EnableCasl = _caslToggle.IsChecked == true;
            _settingsStore?.Save();
            UpdateCaslCardStatus();
        };

        var viewButton = new Button
        {
            Content = "查看任务",
            FontSize = 12,
            Padding = new Thickness(12, 5),
            VerticalAlignment = VerticalAlignment.Center
        };
        viewButton.Classes.Add("accent");
        viewButton.Click += OnViewCaslTasksClick;
        ToolTip.SetTip(viewButton, "展示所有 CASL 时间任务与 ClassIsland 自动化任务");

        var controls = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        controls.Children.Add(_caslToggle);
        controls.Children.Add(viewButton);

        var titleRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8
        };
        titleRow.Children.Add(new TextBlock
        {
            Text = "CASL 自动化",
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        var badge = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#260078D4")),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(7, 1, 7, 1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = "脚本语言",
                FontSize = 10,
                Foreground = new SolidColorBrush(Color.Parse("#0078D4"))
            }
        };
        titleRow.Children.Add(badge);

        var textStack = new StackPanel { Spacing = 2 };
        textStack.Children.Add(titleRow);
        textStack.Children.Add(new TextBlock
        {
            Text = "用脚本编排 ClassIsland 自动化的条件、行动与触发器；关闭全局开关后，时间与事件任务暂停执行，已有任务保留。",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75
        });
        textStack.Children.Add(_caslStatus);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        Grid.SetColumn(textStack, 0);
        Grid.SetColumn(controls, 1);
        textStack.Margin = new Thickness(0, 0, 14, 0);
        grid.Children.Add(textStack);
        grid.Children.Add(controls);

        var card = new Border
        {
            Child = grid,
            Background = new SolidColorBrush(Color.Parse("#140078D4")),
            BorderBrush = new SolidColorBrush(Color.Parse("#330078D4")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 12),
            Margin = new Thickness(0, 0, 0, 12)
        };
        UpdateCaslCardStatus();
        return card;
    }

    private void SyncCaslControls()
    {
        if (_caslToggle is null)
        {
            return;
        }

        _syncingCaslToggle = true;
        _caslToggle.IsChecked = _settings.EnableCasl;
        _syncingCaslToggle = false;
        UpdateCaslCardStatus();
    }

    private void UpdateCaslCardStatus()
    {
        if (_caslStatus is null)
        {
            return;
        }

        _caslStatus.Text = _settings.EnableCasl
            ? "已启用：CASL 时间与事件任务会按计划执行。"
            : "已禁用：所有 CASL 任务暂停执行，已有任务、脚本和触发绑定都会保留。";
        _caslStatus.Foreground = _settings.EnableCasl
            ? new SolidColorBrush(Color.Parse("#2E7D32"))
            : new SolidColorBrush(Color.Parse("#B26A00"));
    }

    private void ShowMemory()
    {
        var store = MemoryStore.Current;
        if (store is null)
        {
            SetDataMessage("记忆服务尚未就绪。");
            return;
        }

        _memoryText.Text = BuildMemoryText(store);
        _memoryText.IsVisible = true;
        SetDataMessage($"共 {store.Items.Count} 条记忆。");
    }

    private void RefreshMemoryViewIfVisible()
    {
        if (_memoryText is null || !_memoryText.IsVisible)
        {
            return;
        }

        var store = MemoryStore.Current;
        _memoryText.Text = store is null ? "记忆服务尚未就绪。" : BuildMemoryText(store);
    }

    private async Task ExportMemoryAsync()
    {
        var store = MemoryStore.Current;
        if (store is null)
        {
            SetDataMessage("记忆服务尚未就绪。");
            return;
        }

        try
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel?.StorageProvider is null)
            {
                SetDataMessage("当前环境无法打开文件选择器。");
                return;
            }

            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "导出可迁移的记忆 JSON",
                SuggestedFileName = $"aiisland-memory-{DateTime.Now:yyyyMMdd-HHmm}.json",
                DefaultExtension = "json",
                FileTypeChoices = new[]
                {
                    new FilePickerFileType("AIIsland Agent 记忆 JSON")
                    {
                        Patterns = new[] { "*.json" }
                    }
                }
            });
            if (file is null)
            {
                return;
            }

            var json = store.ExportPortableJson();
            await using var stream = await file.OpenWriteAsync();
            await using var writer = new StreamWriter(stream, new UTF8Encoding(false));
            await writer.WriteAsync(json);
            await writer.FlushAsync();

            SetDataMessage($"已导出 {store.Items.Count} 条记忆为可迁移 JSON。可在另一台机器的本页面用「导入记忆（JSON）」合并导入。");
        }
        catch (Exception ex)
        {
            SetDataMessage("导出记忆失败：" + ex.Message);
        }
    }

    private async Task ImportMemoryFromFileAsync()
    {
        var store = MemoryStore.Current;
        if (store is null)
        {
            SetDataMessage("记忆服务尚未就绪。");
            return;
        }

        try
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel?.StorageProvider is null)
            {
                SetDataMessage("当前环境无法打开文件选择器。");
                return;
            }

            var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "导入可迁移的记忆 JSON",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("AIIsland Agent 记忆 JSON")
                    {
                        Patterns = new[] { "*.json" }
                    }
                }
            });
            var file = files.FirstOrDefault();
            if (file is null)
            {
                return;
            }

            await using var stream = await file.OpenReadAsync();
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var json = await reader.ReadToEndAsync();
            if (json.Length > 2_000_000)
            {
                SetDataMessage("记忆 JSON 过大（最多 2MB），已取消导入。");
                return;
            }

            var result = store.ImportPortableJson(json);
            if (!result.Success)
            {
                SetDataMessage("导入记忆失败：" + (result.Error ?? "未知错误"));
                return;
            }

            var summary = $"已导入：新增 {result.Added} 条，跳过重复 {result.Duplicate} 条";
            if (result.Invalid > 0)
            {
                summary += $"，格式无效 {result.Invalid} 条";
            }

            if (result.SkippedFull > 0)
            {
                summary += $"，记忆库已满跳过 {result.SkippedFull} 条";
            }

            summary += $"；当前共 {result.Count} 条。";
            SetDataMessage(summary + "导入采用合并方式，不会删除原有记忆。");
            RefreshMemoryViewIfVisible();
            UpdateAvailabilityStatus();
        }
        catch (Exception ex)
        {
            SetDataMessage("导入记忆失败：" + ex.Message);
        }
    }

    private void ClearMemory()
    {
        var store = MemoryStore.Current;
        if (store is null)
        {
            SetDataMessage("记忆服务尚未就绪。");
            return;
        }

        var items = store.Items.ToList();
        foreach (var item in items)
        {
            try
            {
                store.Remove(item.Id);
            }
            catch
            {
                // 忽略单条删除失败。
            }
        }

        if (_memoryText is not null && _memoryText.IsVisible)
        {
            _memoryText.Text = "（暂无记忆）";
        }

        SetDataMessage($"已清空 {items.Count} 条记忆。");
        UpdateAvailabilityStatus();
    }

    private void UpdateAvailabilityStatus()
    {
        if (_service is null)
        {
            _status.Text = "插件服务尚未就绪，请重启 ClassIsland。";
            return;
        }

        if (!_service.IsApiConfigured)
        {
            _status.Text = "尚未配置 API：" + _service.ApiConfigError + BuildStoreSummary();
            return;
        }

        _status.Text =
            $"API 已配置：{_service.ModelName} @ {_service.Endpoint}；{_service.ToolCount} 个工具；历史记录 {_service.ContextMessageCount} 条。{BuildStoreSummary()}";
    }

    private static string BuildStoreSummary()
    {
        var parts = new List<string>();

        try
        {
            var memory = IAppHost.TryGetService<MemoryStore>();
            if (memory is not null)
            {
                parts.Add($"记忆 {memory.Items.Count} 条");
            }
        }
        catch
        {
            // 服务尚未就绪时忽略。
        }

        try
        {
            var schedules = IAppHost.TryGetService<ScheduleStore>();
            if (schedules is not null)
            {
                var enabled = schedules.Items.Count(job => job.Enabled);
                parts.Add($"定时任务 {enabled} 个启用");
            }
        }
        catch
        {
            // 服务尚未就绪时忽略。
        }

        return parts.Count == 0 ? string.Empty : Environment.NewLine + string.Join(" · ", parts);
    }

}
