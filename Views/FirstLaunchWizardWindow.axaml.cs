using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using MinecraftConnectTool.ViewModels;

namespace MinecraftConnectTool.Views;

public partial class FirstLaunchWizardWindow : Window
{
    public FirstLaunchWizardWindow()
    {
        InitializeComponent();

        if (OperatingSystem.IsWindows())
        {
            // Avoid Win32 frame-size conversion when the wizard first opens.
            ExtendClientAreaChromeHints = ExtendClientAreaChromeHints.SystemChrome;
            ExtendClientAreaToDecorationsHint = true;
        }

        var viewModel = new FirstLaunchWizardViewModel();
        DataContext = viewModel;
        Closed += (_, _) => viewModel.ReleasePresetPreviews();
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>
    /// 标题栏鼠标按下时开始拖拽窗口
    /// </summary>
    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Pointer.Type == PointerType.Mouse)
        {
            var properties = e.GetCurrentPoint(this).Properties;
            if (properties.IsLeftButtonPressed)
            {
                BeginMoveDrag(e);
            }
        }
    }

    /// <summary>
    /// 点击跳过主题设置文字
    /// </summary>
    private void OnSkipThemeTextPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Pointer.Type == PointerType.Mouse)
        {
            var properties = e.GetCurrentPoint(this).Properties;
            if (properties.IsLeftButtonPressed)
            {
                if (DataContext is FirstLaunchWizardViewModel viewModel)
                {
                    viewModel.SkipThemeSetupCommand.Execute(null);
                }
            }
        }
    }
}
