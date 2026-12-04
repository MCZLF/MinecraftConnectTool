using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Material.Icons;
using MinecraftConnectTool.Services;
using MinecraftConnectTool.Views;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace MinecraftConnectTool.ViewModels;

/// <summary>
/// 初次启动引导向导ViewModel
/// </summary>
public partial class FirstLaunchWizardViewModel : ViewModelBase
{
    #region 页面导航

    [ObservableProperty]
    private int _currentPage = 1;

    public int TotalPages => 5;

    partial void OnCurrentPageChanged(int oldValue, int newValue)
    {
        OnPropertyChanged(nameof(IsPage1Visible));
        OnPropertyChanged(nameof(IsPage2Visible));
        OnPropertyChanged(nameof(IsPage3Visible));
        OnPropertyChanged(nameof(IsPage4Visible));
        OnPropertyChanged(nameof(IsModCheckConsentPageVisible));
        OnPropertyChanged(nameof(ProgressValue));

        if (newValue is 3 or 4)
        {
            if (oldValue is not (3 or 4))
                _ = DownloadPresetImagesAsync();
        }
        else
        {
            ReleasePresetPreviews();
        }
    }

    public bool IsPage1Visible => CurrentPage == 1;
    public bool IsPage2Visible => CurrentPage == 2;
    public bool IsPage3Visible => CurrentPage == 3;
    public bool IsPage4Visible => CurrentPage == 4;
    public bool IsModCheckConsentPageVisible => CurrentPage == TotalPages;
    public string ModCheckConsentTitle => ModCheckConsent.Title;
    public string ModCheckConsentPurpose => ModCheckConsent.Purpose;
    public string ModCheckConsentDisclosure => ModCheckConsent.GetDisclosure();

    public double ProgressValue => (double)CurrentPage / TotalPages * 100;

    #endregion

    #region 第一页：欢迎

    [ObservableProperty]
    private string _welcomeTitle = "Hi，初次见面";

    [ObservableProperty]
    private string _welcomeSubtitle = "欢迎使用 MinecraftConnectTool";

    [ObservableProperty]
    private string _welcomeDescription = "接下来我们需要准备一下";

    #endregion

    #region 第二页：用户名/游戏ID

    [ObservableProperty]
    private string _username = "";

    [ObservableProperty]
    private string _usernamePlaceholder = "请输入您的游戏ID/昵称";

    [ObservableProperty]
    private bool _enablePerformanceMode;

    [ObservableProperty]
    private string _memoryInfoText = "💡 若低于4G运行内存推荐开启性能模式";

    [ObservableProperty]
    private LocalStorageOption? _selectedStorageOption;

    partial void OnSelectedStorageOptionChanged(LocalStorageOption? value)
    {
        OnPropertyChanged(nameof(IsCustomStorageSelected));
    }

    [ObservableProperty]
    private string _customStorageDirectory = "";

    partial void OnCustomStorageDirectoryChanged(string value)
    {
    }

    public IReadOnlyList<LocalStorageOption> StorageOptions => LocalStorageService.PresetOptions;

    public bool IsAppImageEnvironment => LocalStorageService.IsAppImageEnvironment;

    public bool IsCustomStorageSelected => SelectedStorageOption?.Mode == LocalStorageMode.Custom;

    #endregion

    #region 第三页：主题设置

    [ObservableProperty]
    private bool _isDarkMode = true;

    partial void OnIsDarkModeChanged(bool value)
    {
        ApplyThemeSettings();
    }

    [ObservableProperty]
    private bool _enableColorMode = false;

    partial void OnEnableColorModeChanged(bool value)
    {
        ApplyThemeSettings();
    }

    [ObservableProperty]
    private bool _simulateFluentDesign = true;

    partial void OnSimulateFluentDesignChanged(bool value)
    {
        ApplyThemeSettings();
    }

    [ObservableProperty]
    private Color _accentColor = Color.Parse("#6750A4");

    partial void OnAccentColorChanged(Color value)
    {
        ApplyThemeSettings();
    }

    [ObservableProperty]
    private double _mixIntensity = 0.12;

    partial void OnMixIntensityChanged(double value)
    {
        ApplyThemeSettings();
    }

    [ObservableProperty]
    private bool _enablePhotoBackground = false;

    partial void OnEnablePhotoBackgroundChanged(bool value)
    {
        ApplyThemeSettings();
    }

    [ObservableProperty]
    private string? _photoBackgroundPath = null;

    partial void OnPhotoBackgroundPathChanged(string? value)
    {
        ApplyThemeSettings();
    }

    [ObservableProperty]
    private double _backgroundOpacity = 0.10;

    partial void OnBackgroundOpacityChanged(double value)
    {
        ApplyThemeSettings();
    }

    [ObservableProperty]
    private double _controlOpacity = 0.40;

    partial void OnControlOpacityChanged(double value)
    {
        ApplyThemeSettings();
    }

    // 预设主题
    [ObservableProperty]
    private bool _isPreset1Selected = false;

    [ObservableProperty]
    private bool _isPreset2Selected = false;

    [ObservableProperty]
    private bool _isPreset3Selected = false;

    [ObservableProperty]
    private bool _isPreset4Selected = false;

    [ObservableProperty]
    private bool _isCustomSelected = true;

    // 预设图片本地路径（缩略图）
    [ObservableProperty]
    private string _preset1ImagePath = "";

    [ObservableProperty]
    private string _preset2ImagePath = "";

    [ObservableProperty]
    private string _preset3ImagePath = "";

    [ObservableProperty]
    private string _preset4ImagePath = "";

    // 预设图片Bitmap（用于显示缩略图）
    [ObservableProperty]
    private Bitmap? _preset1Image;

    [ObservableProperty]
    private Bitmap? _preset2Image;

    [ObservableProperty]
    private Bitmap? _preset3Image;

    [ObservableProperty]
    private Bitmap? _preset4Image;

    private CancellationTokenSource? _presetPreviewLoad;

    // 预设图片原图URL
    private const string Preset1OriginalUrl = "https://api.mct.mczlf.loft.games/WebResource/shouanren.png";
    private const string Preset2OriginalUrl = "https://api.mct.mczlf.loft.games/WebResource/lucia.jpg";
    private const string Preset3OriginalUrl = "https://api.mct.mczlf.loft.games/WebResource/mcback.jpg";
    private const string Preset4OriginalUrl = "https://api.mct.mczlf.loft.games/WebResource/YouShouBack.jpg";

    #endregion

    #region 第四页：用户须知

    [ObservableProperty]
    private string _userNoticeTitle = "用户须知";

    [ObservableProperty]
    private string _userNoticeContent = "";

    #endregion

    #region 命令

    [RelayCommand]
    private void NextPage()
    {
        if (CurrentPage >= TotalPages)
            return;

        SaveCurrentPageData();
        CurrentPage++;
    }

    [RelayCommand]
    private void DeclineModCheckUpload() => FinishWithModCheckDecision(false);

    [RelayCommand]
    private void AcceptModCheckUpload() => FinishWithModCheckDecision(true);

    private void FinishWithModCheckDecision(bool allowed)
    {
        if (!IsModCheckConsentPageVisible)
            return;

        ModCheckConsent.SetDecision(allowed);
        CompleteWizard();
    }

    [RelayCommand]
    private void PreviousPage()
    {
        if (CurrentPage > 1)
        {
            CurrentPage--;
        }
    }

    [RelayCommand]
    private async Task ApplyPreset1()
    {
        // 预设1：鸣潮_守岸人 - 深色模式，紫色偏深主题，背景模糊10%，控件不模糊5%，混色浓度1.0
        IsPreset1Selected = true;
        IsPreset2Selected = false;
        IsPreset3Selected = false;
        IsPreset4Selected = false;
        IsCustomSelected = false;

        IsDarkMode = true;
        EnableColorMode = true;
        AccentColor = Color.Parse("#7B1FA2"); // 紫色偏深
        MixIntensity = 1.00;
        EnablePhotoBackground = true;
        // 下载并应用完整图片
        PhotoBackgroundPath = await DownloadFullImageAsync(Preset1OriginalUrl, "shouanren_full.png");
        BackgroundOpacity = 0.10;
        ControlOpacity = 0.05;

        ApplyThemeSettings();
    }

    [RelayCommand]
    private async Task ApplyPreset2()
    {
        // 预设2：战双帕弥什_祝你幸福露西亚 - 亮色模式，橙色主题，照片背景lucia.jpg，透明度10%，控件不透明度20%，混色浓度1.0
        IsPreset1Selected = false;
        IsPreset2Selected = true;
        IsPreset3Selected = false;
        IsPreset4Selected = false;
        IsCustomSelected = false;

        IsDarkMode = false;
        EnableColorMode = true;
        AccentColor = Color.Parse("#FF9800"); // 橙色
        MixIntensity = 1.00;
        EnablePhotoBackground = true;
        // 下载并应用完整图片
        PhotoBackgroundPath = await DownloadFullImageAsync(Preset2OriginalUrl, "lucia_full.jpg");
        BackgroundOpacity = 0.10;
        ControlOpacity = 0.20;

        ApplyThemeSettings();
    }

    [RelayCommand]
    private async Task ApplyPreset3()
    {
        // 预设3：Minecraft_清晨 - 深色模式，绿色主题，照片背景mcback.jpg，透明度10%，控件不透明度15%，混色浓度1.0
        IsPreset1Selected = false;
        IsPreset2Selected = false;
        IsPreset3Selected = true;
        IsPreset4Selected = false;
        IsCustomSelected = false;

        IsDarkMode = true;
        EnableColorMode = true;
        AccentColor = Color.Parse("#8BC34A"); // 绿色
        MixIntensity = 1.00;
        EnablePhotoBackground = true;
        // 下载并应用完整图片
        PhotoBackgroundPath = await DownloadFullImageAsync(Preset3OriginalUrl, "mcback_full.jpg");
        BackgroundOpacity = 0.10;
        ControlOpacity = 0.15;

        ApplyThemeSettings();
    }

    [RelayCommand]
    private async Task ApplyPreset4()
    {
        // 预设4：有兽焉_合照 - 深色模式，黄绿主题，照片背景YouShouBack.jpg，透明度10%，控件不透明度10%，混色浓度1.0
        IsPreset1Selected = false;
        IsPreset2Selected = false;
        IsPreset3Selected = false;
        IsPreset4Selected = true;
        IsCustomSelected = false;

        IsDarkMode = true;
        EnableColorMode = true;
        AccentColor = Color.Parse("#CDDC39"); // 黄绿
        MixIntensity = 0.12;
        EnablePhotoBackground = true;
        // 下载并应用完整图片
        PhotoBackgroundPath = await DownloadFullImageAsync(Preset4OriginalUrl, "YouShouBack_full.jpg");
        BackgroundOpacity = 0.10;
        ControlOpacity = 0.10;

        ApplyThemeSettings();
    }

    [RelayCommand]
    private void ApplyCustomTheme()
    {
        IsPreset1Selected = false;
        IsPreset2Selected = false;
        IsPreset3Selected = false;
        IsPreset4Selected = false;
        IsCustomSelected = true;
    }

    [RelayCommand]
    private void ToggleDarkMode()
    {
        IsDarkMode = !IsDarkMode;
        ApplyThemeSettings();
    }

    [RelayCommand]
    private void CloseWindow()
    {
        // 仅关闭窗口，不保存任何设置
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            foreach (var window in desktop.Windows)
            {
                if (window is FirstLaunchWizardWindow wizardWindow)
                {
                    wizardWindow.Close();
                    break;
                }
            }
        }
    }

    [RelayCommand]
    private async Task SkipWizard()
    {
        // 显示二次确认对话框
        var result = await ShowSkipConfirmationDialogAsync();
        if (result)
        {
            // 使用默认设置完成向导
            ApplyDefaultSettings();
            CompleteWizard();
        }
    }

    [RelayCommand]
    private void SkipThemeSetup()
    {
        if (IsPage4Visible)
            NextPage();
    }

    [RelayCommand]
    private void OpenWiki()
    {
        // 打开官方知识库
        try
        {
            var url = "https://mct.mczlf.loft.games";
            if (OperatingSystem.IsWindows())
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
            }
            else if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            {
                System.Diagnostics.Process.Start("xdg-open", url);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"打开知识库失败: {ex.Message}");
        }
    }

    [RelayCommand]
    private void OpenBilibili()
    {
        // 打开哔哩哔哩教程视频
        try
        {
            var url = "https://www.bilibili.com/video/BV1sBXyYgE1j";
            if (OperatingSystem.IsWindows())
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
            }
            else if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            {
                System.Diagnostics.Process.Start("xdg-open", url);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"打开哔哩哔哩失败: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task SelectCustomStorageDirectoryAsync()
    {
        try
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && desktop.MainWindow != null)
            {
                var result = await desktop.MainWindow.StorageProvider.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions
                {
                    Title = "选择配置文件存放目录",
                    AllowMultiple = false
                });

                if (result.Count > 0)
                {
                    SelectedStorageOption = StorageOptions.First(option => option.Mode == LocalStorageMode.Custom);
                    CustomStorageDirectory = result[0].Path.LocalPath;
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"选择配置存放目录失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 显示跳过确认对话框
    /// </summary>
    private async Task<bool> ShowSkipConfirmationDialogAsync()
    {
        try
        {
            // 获取当前窗口作为对话框的父窗口
            Window? parentWindow = null;
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                parentWindow = desktop.MainWindow;
            }

            if (parentWindow == null) return false;

            // 使用现有的MD3MessageDialog.ShowAsync方法显示确认对话框
            // 由于ShowAsync是void返回，我们需要创建自定义对话框
            var tcs = new TaskCompletionSource<bool>();

            // 创建对话框窗口
            var dialogWindow = new Window
            {
                Width = 380,
                Height = double.NaN,
                MinHeight = 180,
                MaxHeight = 250,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                CanResize = false,
                SystemDecorations = SystemDecorations.None,
                Background = Avalonia.Media.Brushes.Transparent,
                ShowInTaskbar = false
            };

            // 创建对话框内容
            var dialogContent = new ExtensionUI.MD3MessageDialog
            {
                Title = "确认跳过",
                Message = "一键跳过将使用默认设置完成初始化。\n\n您可以在「设置」中随时修改这些选项~",
                IconKind = Material.Icons.MaterialIconKind.HelpCircle
            };

            dialogWindow.Content = dialogContent;

            // 获取按钮并设置事件
            var confirmButton = dialogContent.FindControl<Avalonia.Controls.Button>("ConfirmButton");
            var closeButton = dialogContent.FindControl<Avalonia.Controls.Button>("CloseButton");

            if (confirmButton != null)
            {
                confirmButton.Content = "确认跳过";
                confirmButton.Click += (s, e) =>
                {
                    tcs.TrySetResult(true);
                    dialogWindow.Close();
                };
            }

            if (closeButton != null)
            {
                closeButton.Click += (s, e) =>
                {
                    tcs.TrySetResult(false);
                    dialogWindow.Close();
                };
            }

            // 窗口关闭时如果没有设置结果，设为false
            dialogWindow.Closed += (s, e) =>
            {
                tcs.TrySetResult(false);
            };

            // 显示对话框
            await dialogWindow.ShowDialog(parentWindow);

            return await tcs.Task;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"显示确认对话框失败: {ex.Message}");
            // 如果对话框显示失败，直接返回true允许跳过
            return true;
        }
    }

    /// <summary>
    /// 应用默认设置
    /// </summary>
    private void ApplyDefaultSettings()
    {
        SelectedStorageOption = StorageOptions.First(option => option.Mode == LocalStorageMode.AppDirectory);
        CustomStorageDirectory = string.Empty;
        ApplyStorageAndDefaultConfigSettings();

        IsDarkMode = true;
        EnableColorMode = false;
        EnablePhotoBackground = false;
        ApplyThemeSettings();
    }

    #endregion

    // 所有预设图片文件名列表（缩略图）
    private static readonly string[] AllPresetImageFiles = new[]
    {
        "shouanren.png",
        "lucia.jpg",
        "mcback.jpg",
        "YouShouBack.jpg"
    };

    // 所有完整图片文件名列表
    private static readonly string[] AllFullImageFiles = new[]
    {
        "shouanren_full.png",
        "lucia_full.jpg",
        "mcback_full.jpg",
        "YouShouBack_full.jpg"
    };

    public FirstLaunchWizardViewModel()
    {
        WelcomeTitle = File.Exists(LocalStorageService.BootstrapFilePath) ? "Hi，再次见面" : "Hi，初次见面";
        SelectedStorageOption = LocalStorageService.GetStorageOption(LocalStorageService.StorageMode);
        CustomStorageDirectory = LocalStorageService.CustomDirectory;

        RefreshPresetImagePaths();
    }

    /// <summary>
    /// 下载预设主题图片到本地
    /// </summary>
    private async Task DownloadPresetImagesAsync()
    {
        using var load = new CancellationTokenSource();
        _presetPreviewLoad = load;
        var cancellationToken = load.Token;
        var configDir = LocalStorageService.TempDirectory;

        try
        {
            await DownloadSinglePresetAsync(configDir, "shouanren.png", Preset1OriginalUrl,
                bmp => Preset1Image = bmp, cancellationToken);
            await DownloadSinglePresetAsync(configDir, "lucia.jpg", Preset2OriginalUrl,
                bmp => Preset2Image = bmp, cancellationToken);
            await DownloadSinglePresetAsync(configDir, "mcback.jpg", Preset3OriginalUrl,
                bmp => Preset3Image = bmp, cancellationToken);
            await DownloadSinglePresetAsync(configDir, "YouShouBack.jpg", Preset4OriginalUrl,
                bmp => Preset4Image = bmp, cancellationToken);
        }
        finally
        {
            if (ReferenceEquals(_presetPreviewLoad, load))
                _presetPreviewLoad = null;
        }
    }

    /// <summary>
    /// 下载单个预设图片，异常不影响其他预设
    /// </summary>
    private async Task DownloadSinglePresetAsync(string configDir, string fileName, string url,
        Action<Bitmap> setImage, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return;

        try
        {
            var filePath = Path.Combine(configDir, fileName);
            if (!File.Exists(filePath))
                await DownloadPresetFileAsync(url, filePath, TimeSpan.FromSeconds(30), cancellationToken);

            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            setImage(new Bitmap(filePath));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Console.WriteLine($"下载预设图片失败 {fileName}: {ex.Message}");
        }
    }

    internal void ReleasePresetPreviews()
    {
        var load = _presetPreviewLoad;
        _presetPreviewLoad = null;
        load?.Cancel();

        var preset1 = Preset1Image;
        var preset2 = Preset2Image;
        var preset3 = Preset3Image;
        var preset4 = Preset4Image;
        Preset1Image = Preset2Image = Preset3Image = Preset4Image = null;
        preset1?.Dispose();
        preset2?.Dispose();
        preset3?.Dispose();
        preset4?.Dispose();
    }

    /// <summary>
    /// 下载完整图片用于应用背景
    /// </summary>
    private async Task<string> DownloadFullImageAsync(string imageUrl, string fileName)
    {
        try
        {
            var configDir = LocalStorageService.TempDirectory;
            Directory.CreateDirectory(configDir);

            var fullImagePath = Path.Combine(configDir, fileName);

            // 如果完整图片已存在，直接返回
            if (File.Exists(fullImagePath))
            {
                return fullImagePath;
            }

            // 下载完整图片
            await DownloadPresetFileAsync(imageUrl, fullImagePath, TimeSpan.FromSeconds(60));
            Console.WriteLine($"已下载完整图片: {fileName}");

            return fullImagePath;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"下载完整图片失败: {ex.Message}");
            // 失败时返回缩略图路径作为备用
            var configDir = LocalStorageService.TempDirectory;
            return Path.Combine(configDir, fileName.Replace("_full", ""));
        }
    }

    private static async Task DownloadPresetFileAsync(string url, string path, TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        var token = deadline.Token;
        var partialPath = path + "." + Guid.NewGuid().ToString("N") + ".download";
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        try
        {
            using var client = new HttpClient();
            using var input = await client.GetStreamAsync(url, token);
            await using (var output = new FileStream(partialPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                await input.CopyToAsync(output, token);

            token.ThrowIfCancellationRequested();
            File.Move(partialPath, path, overwrite: true);
        }
        finally
        {
            File.Delete(partialPath);
        }
    }

    private void LoadCurrentThemeSettings()
    {
        var themeService = ThemeService.Instance;
        IsDarkMode = themeService.IsDarkMode;
        EnableColorMode = themeService.EnableColorMode;
        SimulateFluentDesign = themeService.SimulateFluentDesign;
        AccentColor = themeService.AccentColor;
        MixIntensity = themeService.MixIntensity;
        EnablePhotoBackground = themeService.EnablePhotoBackground;
        PhotoBackgroundPath = themeService.PhotoBackgroundPath;
        BackgroundOpacity = themeService.BackgroundOpacity;
        ControlOpacity = themeService.ControlOpacity;
    }

    private void ApplyThemeSettings()
    {
        var themeService = ThemeService.Instance;
        themeService.IsDarkMode = IsDarkMode;
        themeService.EnableColorMode = EnableColorMode;
        themeService.SimulateFluentDesign = SimulateFluentDesign;
        themeService.AccentColor = AccentColor;
        themeService.MixIntensity = MixIntensity;
        themeService.EnablePhotoBackground = EnablePhotoBackground;
        themeService.PhotoBackgroundPath = PhotoBackgroundPath;
        themeService.BackgroundOpacity = BackgroundOpacity;
        themeService.ControlOpacity = ControlOpacity;

        // 主题改变后触发预设选中状态的属性变更通知，使UI更新背景色
        if (IsPreset1Selected)
        {
            OnPropertyChanged(nameof(IsPreset1Selected));
        }
        if (IsPreset2Selected)
        {
            OnPropertyChanged(nameof(IsPreset2Selected));
        }
        if (IsPreset3Selected)
        {
            OnPropertyChanged(nameof(IsPreset3Selected));
        }
        if (IsPreset4Selected)
        {
            OnPropertyChanged(nameof(IsPreset4Selected));
        }
        if (IsCustomSelected)
        {
            OnPropertyChanged(nameof(IsCustomSelected));
        }
    }

    private void ApplyStorageSettings()
    {
        var option = SelectedStorageOption ?? LocalStorageService.GetDefaultStorageOption();
        if (!option.IsEnabled)
            option = LocalStorageService.GetDefaultStorageOption();

        var customDirectory = option.Mode == LocalStorageMode.Custom ? CustomStorageDirectory : null;
        LocalStorageService.Configure(option.Mode, customDirectory);
        SelectedStorageOption = LocalStorageService.GetStorageOption(LocalStorageService.StorageMode);
        ConfigService.ReloadFromStorage();
        RefreshPresetImagePaths();
    }

    private void ApplyStorageAndDefaultConfigSettings()
    {
        ApplyStorageSettings();
        ConfigService.Write("IsDarkMode", IsDarkMode);
        ConfigService.Write("MixIntensity", MixIntensity);
        ConfigService.Write("BackgroundOpacity", BackgroundOpacity);
        ConfigService.Write("ControlOpacity", ControlOpacity);
        ConfigService.Write("EnablePerformanceMode", EnablePerformanceMode);
    }

    private void RefreshPresetImagePaths()
    {
        var configDir = LocalStorageService.TempDirectory;
        Preset1ImagePath = Path.Combine(configDir, "shouanren.png");
        Preset2ImagePath = Path.Combine(configDir, "lucia.jpg");
        Preset3ImagePath = Path.Combine(configDir, "mcback.jpg");
        Preset4ImagePath = Path.Combine(configDir, "YouShouBack.jpg");
    }

    private void SaveCurrentPageData()
    {
        switch (CurrentPage)
        {
            case 2:
                ApplyStorageAndDefaultConfigSettings();
                break;

            case 3:
                if (!string.IsNullOrWhiteSpace(Username))
                {
                    ConfigService.Write("Username", Username.Trim());
                }
                ConfigService.Write("EnablePerformanceMode", EnablePerformanceMode);
                break;

            case 4:
                ApplyThemeSettings();
                break;
        }
    }

    private void CompleteWizard()
    {
        // 标记已完成首次引导
        ConfigService.Write("AlreadyFirstGuild", true);

        ReleasePresetPreviews();

        // 清理未使用的临时图片
        CleanupUnusedImages();

        // 关闭向导窗口并重启应用
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // 获取当前窗口并关闭
            foreach (var window in desktop.Windows)
            {
                if (window is FirstLaunchWizardWindow wizardWindow)
                {
                    wizardWindow.Close();
                    break;
                }
            }

            // 重启应用
            RestartApplication();
        }
    }

    /// <summary>
    /// 清理未使用的临时图片
    /// </summary>
    private void CleanupUnusedImages()
    {
        try
        {
            var configDir = LocalStorageService.TempDirectory;

            // 获取当前选中的图片文件名
            var selectedImageFile = Path.GetFileName(PhotoBackgroundPath ?? "");

            // 删除未使用的缩略图
            foreach (var fileName in AllPresetImageFiles)
            {
                if (!string.Equals(fileName, selectedImageFile, StringComparison.OrdinalIgnoreCase))
                {
                    var filePath = Path.Combine(configDir, fileName);
                    if (File.Exists(filePath))
                    {
                        try
                        {
                            File.Delete(filePath);
                            Console.WriteLine($"已删除未使用的缩略图: {fileName}");
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"删除缩略图失败 {fileName}: {ex.Message}");
                        }
                    }
                }
            }

            // 删除未使用的完整图片
            foreach (var fileName in AllFullImageFiles)
            {
                if (!string.Equals(fileName, selectedImageFile, StringComparison.OrdinalIgnoreCase))
                {
                    var filePath = Path.Combine(configDir, fileName);
                    if (File.Exists(filePath))
                    {
                        try
                        {
                            File.Delete(filePath);
                            Console.WriteLine($"已删除未使用的完整图片: {fileName}");
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"删除完整图片失败 {fileName}: {ex.Message}");
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"清理临时图片失败: {ex.Message}");
        }
    }

    private void RestartApplication()
    {
        try
        {
            // 启动新进程
            var processPath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(processPath))
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = processPath,
                    UseShellExecute = true
                });
            }

            // 退出当前应用
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.Shutdown();
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"重启应用失败: {ex.Message}");
        }
    }
}
