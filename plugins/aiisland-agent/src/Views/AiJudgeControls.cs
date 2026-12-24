using AIIsland.Agent.Automation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ClassIsland.Core.Abstractions.Controls;

namespace AIIsland.Agent.Views;

/// <summary>AI 判断结果触发器的设置界面：输入主题，选择期望的是或否。</summary>
public sealed class AiDecisionTriggerSettingsControl : TriggerSettingsControlBase<AiDecisionTriggerSettings>
{
    private readonly TextBox _topicBox;
    private readonly CheckBox _expectYesBox;

    public AiDecisionTriggerSettingsControl()
    {
        var panel = new StackPanel { Spacing = 8, Margin = new Thickness(10) };
        panel.Children.Add(new TextBlock
        {
            Text = "主题（Topic）",
            FontWeight = FontWeight.SemiBold
        });
        _topicBox = new TextBox
        {
            Watermark = "例如 homework-check（与 ai_judge 第三个参数或 AI 判断行动的主题一致）"
        };
        panel.Children.Add(_topicBox);
        _expectYesBox = new CheckBox
        {
            Content = "AI 明确回答「是」（yes）时触发；取消勾选则只在回答「否」（no）时触发"
        };
        panel.Children.Add(_expectYesBox);
        panel.Children.Add(new TextBlock
        {
            Text = "只有明确解析出的 yes/no 才会发布判断事件。可在 CASL 中用 await ai_judge(问题, 图片, 主题) 或 action(\"aiisland.automation.aiJudge\", { Question, ImagePaths, Topic }) 发起判断。主题不区分大小写。",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Opacity = 0.7
        });
        Content = panel;
    }

    protected override void OnInitialized()
    {
        base.OnInitialized();
        var settings = Settings;
        if (settings is null)
        {
            return;
        }

        _topicBox.Text = string.IsNullOrWhiteSpace(settings.Topic)
            ? AiJudgeService.DefaultTopic
            : settings.Topic;
        _expectYesBox.IsChecked = settings.ExpectYes;
        _topicBox.TextChanged += (_, _) =>
        {
            var topic = string.IsNullOrWhiteSpace(_topicBox.Text) ? AiJudgeService.DefaultTopic : _topicBox.Text;
            if (topic.Length > AiJudgeService.MaxTopicChars)
            {
                topic = topic[..AiJudgeService.MaxTopicChars];
            }

            settings.Topic = topic;
        };
        _expectYesBox.IsCheckedChanged += (_, _) => settings.ExpectYes = _expectYesBox.IsChecked == true;
    }
}

/// <summary>独立 AI 判断行动在 ClassIsland 自动化编辑器中使用的设置界面。</summary>
public sealed class AiJudgeActionSettingsControl : ActionSettingsControlBase<AiJudgeActionSettings>
{
    private readonly TextBox _questionBox;
    private readonly TextBox _imagesBox;
    private readonly TextBox _topicBox;

    public AiJudgeActionSettingsControl()
    {
        var panel = new StackPanel { Spacing = 8, Margin = new Thickness(10) };
        panel.Children.Add(new TextBlock { Text = "要 AI 回答是 / 否的问题", FontWeight = FontWeight.SemiBold });
        _questionBox = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 64,
            Watermark = "例如：图片里是数学作业吗？"
        };
        panel.Children.Add(_questionBox);
        panel.Children.Add(new TextBlock { Text = "图片路径（每行一个；可填目录，自动取其中最新的一张）", FontWeight = FontWeight.SemiBold });
        _imagesBox = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 64,
            Watermark = "C:\\Users\\你的用户名\\Pictures\\example.png\n或 C:\\Screenshots"
        };
        panel.Children.Add(_imagesBox);
        panel.Children.Add(new TextBlock { Text = "触发主题（Topic）", FontWeight = FontWeight.SemiBold });
        _topicBox = new TextBox { Watermark = "与「AIIsland · AI 判断结果」触发器中的主题一致" };
        panel.Children.Add(_topicBox);
        panel.Children.Add(new TextBlock
        {
            Text = "最多 4 张图、单张 10MB，原图会发送到当前配置的 AI 接口；看不清或不确定时 AI 应回答 no。判断失败会中止，不会当作 no 或 yes。填写的主题会用于触发「AIIsland · AI 判断结果」工作流。",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Opacity = 0.7
        });
        Content = panel;
    }

    protected override void OnInitialized()
    {
        base.OnInitialized();
        var settings = Settings;
        if (settings is null)
        {
            return;
        }

        _questionBox.Text = settings.Question ?? string.Empty;
        _imagesBox.Text = settings.ImagePaths ?? string.Empty;
        _topicBox.Text = AiJudgeService.NormalizeTopic(settings.Topic);
        _questionBox.TextChanged += (_, _) => settings.Question = _questionBox.Text ?? string.Empty;
        _imagesBox.TextChanged += (_, _) => settings.ImagePaths = _imagesBox.Text ?? string.Empty;
        _topicBox.TextChanged += (_, _) => settings.Topic = _topicBox.Text ?? string.Empty;
    }
}
