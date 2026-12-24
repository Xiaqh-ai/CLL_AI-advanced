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

public class FaceExpressionMonitorSettingsControl : ActionSettingsControlBase<FaceExpressionMonitorSettings>
{
    private TextBox _deviceNameBox;
    private TextBox _outputFolderBox;
    private TextBox _imagePathBox;
    private NumericUpDown _fpsInput;
    private NumericUpDown _faceConfidenceInput;
    private NumericUpDown _maxFacesInput;

    public FaceExpressionMonitorSettingsControl()
    {
        var panel = new StackPanel { Spacing = 10, Margin = new(10) };

        panel.Children.Add(Header("摄像头设备名:"));
        _deviceNameBox = new TextBox { Watermark = "例如 F2 CAM" };
        panel.Children.Add(_deviceNameBox);

        panel.Children.Add(Header("人脸整帧输出文件夹（CASL 读取）:"));
        _outputFolderBox = new TextBox
        {
            Watermark = "例如 C:\\AIIsland-Shots\\FaceFrames；整帧 PNG 会平铺输出到这里",
            IsReadOnly = true
        };
        panel.Children.Add(_outputFolderBox);
        var browseButton = new Button
        {
            Content = "浏览...",
            Width = 100,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left
        };
        browseButton.Click += async (_, _) => await BrowseFolder_Click();
        panel.Children.Add(browseButton);
        panel.Children.Add(Hint("每次捕捉到新脸，自动把整帧 PNG 直接写到这个文件夹下（不再创建 event 子目录）；CASL 可用 ai_judge(问题, 该文件夹) 读取最新整帧。监控本身不调用任何线上大模型。"));

        panel.Children.Add(Header("本地图片路径（可选，仅用于测试/联调）:"));
        _imagePathBox = new TextBox
        {
            Watermark = "留空则打开摄像头持续监控；填写图片则循环读取该图片"
        };
        panel.Children.Add(_imagePathBox);
        panel.Children.Add(Hint("监控模式下本地只运行 YOLO 人脸检测 + Dlib 去重；无人脸帧不输出图片。同一张脸只捕捉一次。"));

        panel.Children.Add(Header("后台检测帧率（1–5 fps）:"));
        _fpsInput = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 5,
            Increment = 1,
            FormatString = "0",
            Watermark = "默认 1 fps（低帧率省 CPU）"
        };
        panel.Children.Add(_fpsInput);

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

        panel.Children.Add(Header("每帧最多检测人脸数（1–20）:"));
        _maxFacesInput = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 20,
            Increment = 1,
            FormatString = "0",
            Watermark = "默认 12"
        };
        panel.Children.Add(_maxFacesInput);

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
        BindText(_outputFolderBox, nameof(Settings.FaceOutputFolder));
        BindText(_imagePathBox, nameof(Settings.ImagePath));

        _fpsInput[!NumericUpDown.ValueProperty] = new Binding(nameof(Settings.Fps))
        {
            Source = Settings,
            Mode = BindingMode.TwoWay
        };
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
                IAppHost.TryGetService<ILogger<FaceExpressionMonitorSettingsControl>>()?.LogWarning("无法获取 TopLevel");
                return;
            }

            var options = new FolderPickerOpenOptions
            {
                Title = "选择人脸整帧输出文件夹（CASL 读取）",
                AllowMultiple = false
            };
            var result = await topLevel.StorageProvider.OpenFolderPickerAsync(options);
            if (result != null && result.Count > 0)
            {
                Settings.FaceOutputFolder = result[0].Path.LocalPath;
                _outputFolderBox.Text = Settings.FaceOutputFolder;
            }
        }
        catch (Exception ex)
        {
            IAppHost.TryGetService<ILogger<FaceExpressionMonitorSettingsControl>>()
                ?.LogError(ex, "选择输出文件夹失败");
        }
    }
}
