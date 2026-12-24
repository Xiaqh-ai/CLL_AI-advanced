using AIIsland.Agent.Infrastructure;
using ClassIsland.Core.Abstractions.Automation;
using ClassIsland.Core.Attributes;

namespace AIIsland.Agent.Automation;

/// <summary>
/// 真正的 ClassIsland 自动化触发器：监听 ai_judge / AI 判断行动发布的明确结果。
/// 只有主题相同且期望回答一致的工作流才会触发；订阅在 Loaded/UnLoaded 成对管理。
/// </summary>
[TriggerInfo(TriggerId, "AIIsland · AI 判断结果", "\uE8BD")]
public sealed class AiDecisionTrigger : TriggerBase<AiDecisionTriggerSettings>
{
    public const string TriggerId = "aiisland.trigger.aiDecision";

    public override void Loaded()
    {
        // 防御性退订：同一个实例再次 Loaded 时不会重复订阅。
        AiJudgmentHub.JudgmentCompleted -= OnJudgmentCompleted;
        AiJudgmentHub.JudgmentCompleted += OnJudgmentCompleted;
    }

    public override void UnLoaded()
    {
        AiJudgmentHub.JudgmentCompleted -= OnJudgmentCompleted;
    }

    private void OnJudgmentCompleted(object sender, AiJudgmentCompletedEventArgs e)
    {
        if (e is null)
        {
            return;
        }

        var settings = Settings ?? new AiDecisionTriggerSettings();
        var wantedTopic = AiJudgeService.NormalizeTopic(settings.Topic);
        var actualTopic = (e.Topic ?? string.Empty).Trim();
        if (actualTopic.Length == 0 ||
            !string.Equals(wantedTopic, actualTopic, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (e.IsYes != settings.ExpectYes)
        {
            return;
        }

        Trigger();
    }
}

/// <summary>AIIsland AI 判断触发器的设置：主题 + 期望回答（是/否）。</summary>
public sealed class AiDecisionTriggerSettings
{
    public string Topic { get; set; } = AiJudgeService.DefaultTopic;

    public bool ExpectYes { get; set; } = true;
}

/// <summary>
/// 可独立在 ClassIsland 自动化里使用的 AI 判断行动：发送问题与图片给 AI，
/// 计算 yes/no 并按主题发布触发事件。后续“AI 判断结果”触发器或带条件的工作流据此执行。
/// </summary>
[ActionInfo(
    ActionId,
    "AIIsland：用 AI 判断（是 / 否）",
    "\uE8BD",
    true,
    "AIIsland")]
public sealed class AiJudgeAction : ActionBase<AiJudgeActionSettings>
{
    public const string ActionId = "aiisland.automation.aiJudge";

    protected override async Task OnInvoke()
    {
        await base.OnInvoke();

        var settings = Settings ?? new AiJudgeActionSettings();
        if (string.IsNullOrWhiteSpace(settings.Question))
        {
            throw new InvalidOperationException("AI 判断行动缺少问题（Question）。");
        }

        var service = ClassIslandBridge.TryGet<AiJudgeService>();
        if (service is null)
        {
            throw new InvalidOperationException("AIIsland AI 判断服务尚未就绪。");
        }

        var topic = AiJudgeService.NormalizeTopic(settings.Topic);
        if (topic.Length > AiJudgeService.MaxTopicChars)
        {
            throw new InvalidOperationException($"AI 判断的主题过长（最多 {AiJudgeService.MaxTopicChars} 个字符）。");
        }

        var images = (settings.ImagePaths ?? string.Empty)
            .Split(new[] { '\r', '\n', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .ToList();
        var result = await service.JudgeAsync(new AiJudgmentRequest
        {
            Question = settings.Question.Trim(),
            ImagePaths = images,
            Topic = topic,
            Source = "action"
        }, InterruptCancellationToken);

        if (!result.Success)
        {
            throw new InvalidOperationException("AIIsland AI 判断失败：" + result.Error);
        }
    }
}

/// <summary>AI 判断行动的设置。ImagePaths 每行一个文件或目录（目录取最新图片）。</summary>
public sealed class AiJudgeActionSettings
{
    public string Question { get; set; } = string.Empty;

    public string ImagePaths { get; set; } = string.Empty;

    public string Topic { get; set; } = AiJudgeService.DefaultTopic;
}
