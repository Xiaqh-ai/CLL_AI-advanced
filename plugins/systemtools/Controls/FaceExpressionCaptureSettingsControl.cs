using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Platform.Storage;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Shared;
using Microsoft.Extensions.Logging;
using SystemTools.Settings;

namespace SystemTools.Controls;

public class FaceExpressionCaptureSettingsControl : ActionSettingsControlBase<FaceExpressionCaptureSettings>
{
    private TextBox _deviceNameBox;
    private TextBox _folderPathBox;
    private TextBox _imagePathBox;
    private NumericUpDown _autoFocusFramesInput;
    private NumericUpDown _faceConfidenceInput;
    private NumericUpDown _maxFacesInput;
    private CheckBox _enableAiCheckBox;
    private TextBox _aiPromptBox;
    private TextBox _aiSettingsPathBox;

    public FaceExpressionCaptureSettingsControl()
    {
        var panel = new StackPanel { Spacing = 10, Margin = new(10) };

        panel.Children.Add(Header("摄像头设备名:"));
        _deviceNameBox = new TextBox
        {
            Watermark = "例如 F2 CAM（与「摄像头抓拍」一致）"
        };
        panel.Children.Add(_deviceNameBox);

        panel.Children.Add(Header("保存文件夹:"));
        _folderPathBox = new TextBox
        {
            Watermark = "每次抓拍会在其中新建一个时间戳子目录",
            IsReadOnly = true
        };
        panel.Children.Add(_folderPathBox);
        var browseButton = new Button
        {
            Content = "浏览...",
            Width = 100,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left
        };
        browseButton.Click += async (_, _) => await BrowseFolder_Click();
        panel.Children.Add(browseButton);

        panel.Children.Add(Header("本地图片路径（可选）:"));
        _imagePathBox = new TextBox
        {
            Watermark = "留空则调用摄像头；填写图片路径可直接测试多脸识别"
        };
        panel.Children.Add(_imagePathBox);
        panel.Children.Add(Hint("指定本地图片时会跳过摄像头抓拍，但仍会保存裁剪结果、标注图和 AI 识别结果。"));

        panel.Children.Add(Header("自动对焦等待（采样帧数，1–10）:"));
        _autoFocusFramesInput = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 10,
            Increment = 1,
            FormatString = "0",
            Watermark = "默认 4（约 4 秒）"
        };
        panel.Children.Add(_autoFocusFramesInput);
        panel.Children.Add(Hint("摄像头约每秒取一帧，等待自动对焦后再抓拍；抓拍人脸时同样会先选择最清晰的一帧。"));

        panel.Children.Add(Header("人脸检测置信度（0.01–0.99）:"));
        _faceConfidenceInput = new NumericUpDown
        {
            Minimum = 0.01m,
            Maximum = 0.99m,
            Increment = 0.01m,
            FormatString = "0.00",
            Watermark = "默认 0.50（课堂远景建议 0.4–0.6）"
        };
        panel.Children.Add(_faceConfidenceInput);

        panel.Children.Add(Header("一次最多分析人脸数（1–20）:"));
        _maxFacesInput = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 20,
            Increment = 1,
            FormatString = "0",
            Watermark = "默认 12"
        };
        panel.Children.Add(_maxFacesInput);

        _enableAiCheckBox = new CheckBox
        {
            Content = "把每一张单独裁剪的人脸发送给 AI 识别",
            Margin = new(0, 8, 0, 0)
        };
        panel.Children.Add(_enableAiCheckBox);
        panel.Children.Add(Hint("使用 AIIsland Agent 已配置的 API 与视觉模型；每张人脸单独请求一次，可能产生 API 费用。关闭后只使用本地表情模型。"));

        panel.Children.Add(Header("AI 识别提示词:"));
        _aiPromptBox = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            Height = 96,
            Watermark = "例如：请识别这张人脸的表情，并简要说明判断依据"
        };
        panel.Children.Add(_aiPromptBox);

        panel.Children.Add(Header("AI 配置文件路径（可选）:"));
        _aiSettingsPathBox = new TextBox
        {
            Watermark = "留空自动读取 AIIsland Agent 的 agent-settings.json"
        };
        panel.Children.Add(_aiSettingsPathBox);

        Content = panel;
    }

    private static TextBlock Header(string text) => new()
    {
        Text = text,
        FontWeight = Avalonia.Media.FontWeight.Bold
    };

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        Foreground = Avalonia.Media.Brushes.Gray,
        FontSize = 12,
        TextWrapping = Avalonia.Media.TextWrapping.Wrap
    };

    protected override void OnInitialized()
    {
        base.OnInitialized();

        BindText(_deviceNameBox, nameof(Settings.DeviceName));
        BindText(_folderPathBox, nameof(Settings.SaveFolder));
        BindText(_imagePathBox, nameof(Settings.ImagePath));
        BindText(_aiPromptBox, nameof(Settings.AiPrompt));
        BindText(_aiSettingsPathBox, nameof(Settings.AiSettingsPath));

        _autoFocusFramesInput[!NumericUpDown.ValueProperty] = new Binding(nameof(Settings.AutoFocusFrames))
        {
            Source = Settings,
            Mode = BindingMode.TwoWay
        };
        // NumericUpDown.Value 是 decimal?，而设置项是 double；手动同步比依赖绑定转换稳妥。
        _faceConfidenceInput.Value = (decimal)Settings.FaceConfidence;
        _faceConfidenceInput.ValueChanged += (_, _) =>
        {
            if (_faceConfidenceInput.Value is { } value)
            {
                Settings.FaceConfidence = (double)value;
            }
        };
        _maxFacesInput[!NumericUpDown.ValueProperty] = new Binding(nameof(Settings.MaxFaces))
        {
            Source = Settings,
            Mode = BindingMode.TwoWay
        };
        _enableAiCheckBox[!CheckBox.IsCheckedProperty] = new Binding(nameof(Settings.EnableAiRecognition))
        {
            Source = Settings,
            Mode = BindingMode.TwoWay
        };
    }

    private void BindText(TextBox box, string propertyName)
    {
        box.Bind(
            TextBox.TextProperty,
            new Binding(propertyName)
            {
                Source = Settings,
                Mode = BindingMode.TwoWay
            });
    }

    private async Task BrowseFolder_Click()
    {
        try
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel == null)
            {
                var logger = IAppHost.TryGetService<ILogger<FaceExpressionCaptureSettingsControl>>();
                logger?.LogWarning("无法获取 TopLevel");
                return;
            }

            var options = new FolderPickerOpenOptions
            {
                Title = "选择人脸抓拍保存文件夹",
                AllowMultiple = false
            };
            var result = await topLevel.StorageProvider.OpenFolderPickerAsync(options);
            if (result != null && result.Count > 0)
            {
                Settings.SaveFolder = result[0].Path.LocalPath;
                _folderPathBox.Text = Settings.SaveFolder;
            }
        }
        catch (Exception ex)
        {
            var logger = IAppHost.TryGetService<ILogger<FaceExpressionCaptureSettingsControl>>();
            logger?.LogError(ex, "选择保存文件夹失败");
        }
    }
}
