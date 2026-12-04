using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Path = System.IO.Path;
using Material.Icons.Avalonia;
using MinecraftConnectTool.Models;
using MinecraftConnectTool.Services;
using MinecraftConnectTool.ViewModels;
using Material.Icons;

namespace MinecraftConnectTool.Views;

public partial class MainWindow : Window
{
    // 版本号
    public static readonly string version = "0.0.7.071";

    // 版本标语或者一言
    public static readonly string designation = "我真的,很高兴,我的作品,真的有人在用,谢谢你  -开发者linfon18/Ad1va,26年11月21日深夜失眠留";

    // 全局水印配置
    public static readonly bool EnableWatermark = false;
    public static readonly string WatermarkText = "070先行测试版本1";

    // 初次启动向导配置
    public static readonly bool EnableFirstLaunchWizard = true;
    
    // ET是否显示公共节点列表
    public static readonly bool EnableETNodeList = false;

    private sealed record ConflictProgramDefinition(string DisplayName, string[] ExecutableNames, string Message);

    private static readonly ConflictProgramDefinition[] ConflictPrograms =
    [
        new(
            "RadminLan",
            ["RvRvpnGui.exe"],
            "检测到已启用RadminLan,强烈建议关闭RadminLan后再继续使用MCT")
    ];
    
    // 复用的JsonSerializerOptions
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };
    private const long MaxMclogsUploadLogBytes = 32_000_000;
    private const long MaxAiAnalyzeLogBytes = 4_000_000;
    private const int MaxAiAnalyzeLogLines = 5_000;
    //==============================================================
    private readonly PlatformService _platformService;
    private readonly P2PModeService _p2pService;
    private readonly MemoryMonitorService? _memoryMonitorService;
    private MainWindowViewModel? _viewModel;
    private bool _isClosing;
    private Task<bool>? _announcementDrawerTask;
    private bool _isPerformanceModeEnabled;
    private string _aiServerUrl = string.Empty;
    private int _aiTimeoutSeconds = 120;
    private IImage? _backgroundPhoto;
    private string? _currentBackgroundPath;
    private System.Threading.CancellationTokenSource? _conflictProgramToastCancellationTokenSource;

    // 缓存 InitializePhotoBackground 用到的控件引用，避免重复遍历视觉树
    private Image? _cachedBackgroundImage;
    private Avalonia.Controls.Shapes.Rectangle? _cachedBackgroundOverlay;
    private Border? _cachedTitleBarBackground;
    private Border? _cachedLeftNavBackground;
    private Border? _cachedLeftNavControlGlass;
    private Border? _cachedRightContentBackground;
    private Border? _cachedRightContentControlGlass;

    public MainWindow()
    {
        paintLogo();
        _platformService = new PlatformService();
        _p2pService = new P2PModeService();
        TempRunLogService.Initialize();

        // 检查性能模式是否开启
        _isPerformanceModeEnabled = ConfigService.Read<bool>("EnablePerformanceMode", false);

        // 性能模式下初始化内存监控服务
        if (_isPerformanceModeEnabled)
        {
            _memoryMonitorService = new MemoryMonitorService(TimeSpan.FromSeconds(2));
            _memoryMonitorService.MemoryInfoUpdated += OnMemoryInfoUpdated;
        }

        // 订阅P2P服务事件
        _p2pService.CoreStopped += OnP2PCoreStopped;

        // 订阅照片背景变更事件
        ThemeService.Instance.PhotoBackgroundChanged += OnPhotoBackgroundChanged;

        // 订阅动画速度变更事件
        ThemeService.Instance.AnimationSpeedChanged += OnAnimationSpeedChanged;

        InitializeComponent();
        Closing += OnWindowClosing;
        
        // 根据平台设置窗口属性
        SetupWindowForPlatform();
        
        DataContextChanged += OnDataContextChanged;
        
        // 窗口加载完成后更新导航状态
        Loaded += OnWindowLoaded;
        SizeChanged += (_, _) =>
        {
            if (_backgroundPhoto is Controls.ViewportPhoto photo && _cachedBackgroundImage is { } image)
                photo.OnResize(image);
        };
        
        // 监听窗口状态变化，更新最大化按钮图标
        PropertyChanged += OnWindowPropertyChanged;
    }
    
    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == WindowStateProperty)
        {
            UpdateMaximizeIcon();
        }
    }
    
    private void UpdateMaximizeIcon()
    {
        var maximizeIcon = this.FindControl<MaterialIcon>("MaximizeIcon");
        if (maximizeIcon != null)
        {
            maximizeIcon.Kind = WindowState == WindowState.Maximized 
                ? Material.Icons.MaterialIconKind.WindowRestore 
                : Material.Icons.MaterialIconKind.WindowMaximize;
        }
    }

    private void OnWindowLoaded(object? sender, System.EventArgs e)
    {
        // 激活窗口并置于前台
        Activate();
        Topmost = true;
        Topmost = false;
        
        // 初始化剪贴板帮助类
        ClipboardHelper.Initialize(this);
        
        if (_viewModel != null)
        {
            UpdateNavigationButtonState(_viewModel);
        }
        UpdateMaximizeIcon();

        if (_windowInitialized)
            return;
        _windowInitialized = true;
        
        // 设置标题栏版本号
        var versionTextBlock = this.FindControl<TextBlock>("VersionTextBlock");
        if (versionTextBlock != null)
        {
            versionTextBlock.Text = version;
        }
        
        // 设置水印显示
        SetupWatermark();
        
        // 设置悬浮停止按钮事件
        SetupFloatingStopButton();
        
        // 显示问候语（如果未启用静默启动）
        bool nonotifywhenstart = ConfigService.Read<bool>("nonotifywhenstart", false);
        if (!nonotifywhenstart)
        {
            ShowGreeting();
        }
        
        // 检查核心是否已在运行 - 参考P2P页面逻辑
        CheckCoreRunningStatus();

        // 初始化内存监控UI（仅在性能模式开启时）
        InitializeMemoryMonitorUI();

        // 初始化照片背景
        InitializePhotoBackground();

        // 初始化页面切换动画时长
        UpdatePageTransitionDuration();
        
        // 检查 AI 功能远程配置
        _ = CheckAiConfigAsync();
        _ = CheckConflictProgramOnStartupAsync();
    }

    /// <summary>
    /// 检查 AI 功能远程配置，控制 AI 按钮显示/隐藏
    /// </summary>
    private async Task CheckAiConfigAsync()
    {
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            var json = await client.GetStringAsync("https://api.mct.mczlf.loft.games/007/analyze.json");
            var config = JsonSerializer.Deserialize<AiRemoteConfig>(json, JsonOptions);

            if (config == null)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    var btn = this.FindControl<Button>("buttonAI");
                    if (btn != null) btn.IsVisible = false;
                });
                return;
            }

            if (!config.Enable)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    var btn = this.FindControl<Button>("buttonAI");
                    if (btn != null) btn.IsVisible = false;
                });
                return;
            }

            _aiServerUrl = string.IsNullOrWhiteSpace(config.ServerIP)
                ? "http://127.0.0.1:11451"
                : config.ServerIP.TrimEnd('/');
            _aiTimeoutSeconds = config.TimeoutSeconds > 0 ? config.TimeoutSeconds : 120;

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                var btn = this.FindControl<Button>("buttonAI");
                if (btn != null) btn.IsVisible = true;
            });
        }
        catch (Exception ex)
        {
            // 请求失败时默认隐藏 AI 按钮，并输出调试信息
            System.Diagnostics.Debug.WriteLine($"[AI Config] 获取远程配置失败: {ex.Message}");
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                var btn = this.FindControl<Button>("buttonAI");
                if (btn != null) btn.IsVisible = false;
            });
        }
    }

    /// <summary>
    /// 初始化照片背景
    /// </summary>
    private void InitializePhotoBackground()
    {
        // 仅首次查找控件，后续使用缓存引用
        _cachedBackgroundImage ??= this.FindControl<Image>("BackgroundImage");
        _cachedBackgroundOverlay ??= this.FindControl<Avalonia.Controls.Shapes.Rectangle>("BackgroundOverlay");
        _cachedTitleBarBackground ??= this.FindControl<Border>("TitleBarBackground");
        _cachedLeftNavBackground ??= this.FindControl<Border>("LeftNavBackground");
        _cachedLeftNavControlGlass ??= this.FindControl<Border>("LeftNavControlGlass");
        _cachedRightContentBackground ??= this.FindControl<Border>("RightContentBackground");
        _cachedRightContentControlGlass ??= this.FindControl<Border>("RightContentControlGlass");

        var backgroundImage = _cachedBackgroundImage;
        var backgroundOverlay = _cachedBackgroundOverlay;
        var titleBarBackground = _cachedTitleBarBackground;
        var leftNavBackground = _cachedLeftNavBackground;
        var leftNavControlGlass = _cachedLeftNavControlGlass;
        var rightContentBackground = _cachedRightContentBackground;
        var rightContentControlGlass = _cachedRightContentControlGlass;

        if (backgroundImage == null || backgroundOverlay == null) return;

        // 检查是否启用了照片背景
        bool enablePhotoBackground = ThemeService.Instance.EnablePhotoBackground;
        string? photoPath = ThemeService.Instance.PhotoBackgroundPath;
        double opacity = ThemeService.Instance.BackgroundOpacity;
        double controlOpacity = ThemeService.Instance.ControlOpacity;

        bool isDarkMode = ThemeService.Instance.IsDarkMode;
        double surfaceOpacity = GetEffectiveSurfaceOpacity(controlOpacity);
        double backgroundSurfaceOpacity = GetEffectiveBackgroundOpacity(opacity);
        double titleBarBackgroundOpacity = Math.Clamp(surfaceOpacity + (isDarkMode ? 0.06 : 0.10), 0.45, 0.96);
        double navBgOpacity = backgroundSurfaceOpacity;
        double navControlOpacity = surfaceOpacity;
        double contentBgOpacity = backgroundSurfaceOpacity;
        double contentControlOpacity = surfaceOpacity;

        if (enablePhotoBackground && !string.IsNullOrEmpty(photoPath) && File.Exists(photoPath))
        {
            // 路径未变化时复用已有背景，避免重复解码
            if (!string.Equals(_currentBackgroundPath, photoPath, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    backgroundImage.Source = null;
                    (_backgroundPhoto as IDisposable)?.Dispose();
                    _backgroundPhoto = null;

                    if (OperatingSystem.IsWindows() && !_isPerformanceModeEnabled
                        && !string.Equals(ConfigService.Read("RenderingMode", "SystemDefault"), "Cpu", StringComparison.OrdinalIgnoreCase))
                        _backgroundPhoto = Controls.ViewportPhoto.TryLoad(photoPath);
                    _backgroundPhoto ??= new Bitmap(photoPath);
                    _currentBackgroundPath = photoPath;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"加载背景图片失败: {ex.Message}");
                    _currentBackgroundPath = null;
                    _backgroundPhoto = null;
                    ResetToOpaqueBackground(backgroundImage, backgroundOverlay, titleBarBackground, leftNavBackground, leftNavControlGlass, rightContentBackground, rightContentControlGlass);
                    return;
                }
            }

            try
            {
                backgroundImage.Source = _backgroundPhoto;
                backgroundImage.IsVisible = true;
                backgroundImage.Opacity = 1;
                
                // 禁用图片的高质量渲染选项，使用低质量快速渲染
                // 这样图片在动画期间不会触发昂贵的重采样
                RenderOptions.SetBitmapInterpolationMode(backgroundImage, BitmapInterpolationMode.LowQuality);
                RenderOptions.SetBitmapBlendingMode(backgroundImage, BitmapBlendingMode.Unspecified);

                // 应用透明度设置
                backgroundOverlay.Opacity = opacity;
                SetPanelBackground(titleBarBackground, "MaterialCardBrush", titleBarBackgroundOpacity);
                SetPanelBackground(leftNavBackground, "MaterialCardBackgroundBrush", navBgOpacity);
                SetPanelBackground(leftNavControlGlass, "MaterialCardBrush", navControlOpacity);
                SetPanelBackground(rightContentBackground, "MaterialCardBackgroundBrush", contentBgOpacity);
                SetPanelBackground(rightContentControlGlass, "MaterialCardBrush", contentControlOpacity);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"加载背景图片失败: {ex.Message}");
                ResetToOpaqueBackground(backgroundImage, backgroundOverlay, titleBarBackground, leftNavBackground, leftNavControlGlass, rightContentBackground, rightContentControlGlass);
            }
        }
        else
        {
            backgroundImage.Source = null;
            backgroundImage.IsVisible = false;
            (_backgroundPhoto as IDisposable)?.Dispose();
            _backgroundPhoto = null;
            _currentBackgroundPath = null;
            ResetToOpaqueBackground(backgroundImage, backgroundOverlay, titleBarBackground, leftNavBackground, leftNavControlGlass, rightContentBackground, rightContentControlGlass);
        }
    }

    /// <summary>
    /// 重置为不透明背景
    /// </summary>
    private void ResetToOpaqueBackground(Image backgroundImage, Avalonia.Controls.Shapes.Rectangle backgroundOverlay, Border? titleBarBackground, Border? leftNavBackground, Border? leftNavControlGlass, Border? rightContentBackground, Border? rightContentControlGlass)
    {
        backgroundImage.Source = null;
        backgroundImage.IsVisible = false;
        backgroundOverlay.Opacity = 1;
        ResetPanelBackground(titleBarBackground, "MaterialCardBrush", 0.8);
        ResetPanelBackground(leftNavBackground, "MaterialCardBackgroundBrush");
        ResetPanelBackground(leftNavControlGlass, "MaterialCardBrush", 0);
        ResetPanelBackground(rightContentBackground, "MaterialCardBackgroundBrush");
        ResetPanelBackground(rightContentControlGlass, "MaterialCardBrush", 0);
    }

    private void SetPanelBackground(Border? panel, string resourceKey, double opacity)
    {
        if (panel == null) return;

        panel.Opacity = 1;
        panel.Background = CreateBrushWithOpacity(resourceKey, opacity);
    }

    private void ResetPanelBackground(Border? panel, string resourceKey, double? fallbackOpacity = null)
    {
        if (panel == null) return;

        panel.Opacity = fallbackOpacity ?? 1;
        panel.Background = this.FindResource(resourceKey) as IBrush;
    }

    private IBrush? CreateBrushWithOpacity(string resourceKey, double opacity)
    {
        if (this.FindResource(resourceKey) is not SolidColorBrush sourceBrush)
        {
            if (resourceKey == "MaterialCardBrush" && this.FindResource("MaterialSurfaceBrush") is SolidColorBrush surfaceBrush)
            {
                sourceBrush = surfaceBrush;
            }
            else if (resourceKey == "MaterialCardBackgroundBrush" && this.FindResource("MaterialBackgroundBrush") is SolidColorBrush backgroundBrush)
            {
                sourceBrush = backgroundBrush;
            }
            else
            {
                return this.FindResource(resourceKey) as IBrush;
            }
        }

        var color = sourceBrush.Color;
        return new SolidColorBrush(Color.FromArgb((byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255), color.R, color.G, color.B));
    }

    private static double GetEffectiveSurfaceOpacity(double controlOpacity)
    {
        return Math.Clamp(0.38 + controlOpacity * 0.70, 0.38, 0.94);
    }

    private static double GetEffectiveBackgroundOpacity(double backgroundOpacity)
    {
        return Math.Clamp(0.22 + backgroundOpacity * 0.75, 0.25, 0.92);
    }

    /// <summary>
    /// 照片背景设置变更事件处理
    /// </summary>
    private void OnPhotoBackgroundChanged(object? sender, EventArgs e)
    {
        // 在UI线程上更新背景
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            InitializePhotoBackground();
        });
    }

    /// <summary>
    /// 动画速度变更处理 - 更新页面切换动画时长
    /// </summary>
    private void OnAnimationSpeedChanged(object? sender, EventArgs e)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            UpdatePageTransitionDuration();
        });
    }

    /// <summary>
    /// 更新页面切换动画时长
    /// </summary>
    private void UpdatePageTransitionDuration()
    {
        var durationMs = ThemeService.Instance.AnimationDurationMs;
        
        // 查找 TransitioningContentControl 并更新页面切换动画
        var transitioningControl = this.FindControl<TransitioningContentControl>("ContentControl");
        if (transitioningControl != null)
        {
            // 如果时长为0，禁用页面切换动画
            if (durationMs <= 0)
            {
                transitioningControl.PageTransition = null;
            }
            else
            {
                // 更新 PageTransition 动画时长
                transitioningControl.PageTransition = new CrossFade(TimeSpan.FromMilliseconds(durationMs));
            }
        }
    }

    /// <summary>
    /// 初始化内存监控UI - 仅在性能模式开启时显示
    /// </summary>
    private void InitializeMemoryMonitorUI()
    {
        if (!_isPerformanceModeEnabled)
            return;

        // 显示内存监控面板
        var memoryMonitorCanvas = this.FindControl<Canvas>("MemoryMonitorCanvas");
        if (memoryMonitorCanvas != null)
        {
            memoryMonitorCanvas.IsVisible = true;
        }

        // 设置拖动功能
        SetupMemoryMonitorDrag();
    }

    private bool _isDraggingMemoryMonitor;
    private Point _dragStartPoint;
    private double _memoryMonitorLeft = 24;
    private double _memoryMonitorBottom = 24;

    /// <summary>
    /// 设置内存监控器拖动功能
    /// </summary>
    private void SetupMemoryMonitorDrag()
    {
        var memoryBorder = this.FindControl<Border>("MemoryMonitorBorder");
        if (memoryBorder == null) return;

        memoryBorder.PointerPressed += (s, e) =>
        {
            _isDraggingMemoryMonitor = true;
            _dragStartPoint = e.GetPosition(this);
            memoryBorder.Cursor = new Cursor(StandardCursorType.DragMove);
        };

        memoryBorder.PointerMoved += (s, e) =>
        {
            if (!_isDraggingMemoryMonitor) return;

            var currentPoint = e.GetPosition(this);
            var deltaX = currentPoint.X - _dragStartPoint.X;
            var deltaY = currentPoint.Y - _dragStartPoint.Y;

            _memoryMonitorLeft += deltaX;
            _memoryMonitorBottom -= deltaY;

            // 边界限制
            var canvas = this.FindControl<Canvas>("MemoryMonitorCanvas");
            if (canvas != null)
            {
                var maxLeft = canvas.Bounds.Width - memoryBorder.Bounds.Width - 10;
                var maxBottom = canvas.Bounds.Height - memoryBorder.Bounds.Height - 10;

                _memoryMonitorLeft = Math.Clamp(_memoryMonitorLeft, 10, maxLeft);
                _memoryMonitorBottom = Math.Clamp(_memoryMonitorBottom, 10, maxBottom);
            }

            Canvas.SetLeft(memoryBorder, _memoryMonitorLeft);
            Canvas.SetBottom(memoryBorder, _memoryMonitorBottom);

            _dragStartPoint = currentPoint;
        };

        memoryBorder.PointerReleased += (s, e) =>
        {
            _isDraggingMemoryMonitor = false;
            memoryBorder.Cursor = new Cursor(StandardCursorType.Hand);
        };
    }

    /// <summary>
    /// 内存信息更新回调
    /// </summary>
    private void OnMemoryInfoUpdated(MemoryInfo info)
    {
        Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
        {
            UpdateMemoryDisplay(info);
        });
    }

    /// <summary>
    /// 更新内存显示（使用跨平台内存监控服务的数据）
    /// </summary>
    private void UpdateMemoryDisplay(MemoryInfo info)
    {
        try
        {
            var memoryText = this.FindControl<TextBlock>("MemoryText");
            var memoryIcon = this.FindControl<MaterialIcon>("MemoryIcon");
            var memoryBorder = this.FindControl<Border>("MemoryMonitorBorder");

            if (memoryText != null)
            {
                // 显示专用工作集内存（与任务管理器默认显示一致）
                memoryText.Text = $"{info.PrivateWorkingSetMB} MB";
            }

            // 超过100MB显示红色警告
            if (memoryIcon != null && memoryText != null)
            {
                if (info.PrivateWorkingSetMB > 100)
                {
                    memoryIcon.Foreground = new SolidColorBrush(Colors.Red);
                    memoryText.Foreground = new SolidColorBrush(Colors.Red);
                }
                else if (info.PrivateWorkingSetMB > 70)
                {
                    memoryIcon.Foreground = new SolidColorBrush(Colors.Orange);
                    memoryText.Foreground = new SolidColorBrush(Colors.Orange);
                }
                else
                {
                    memoryIcon.Foreground = this.FindResource("MaterialOnSurfaceBrush") as IBrush
                        ?? new SolidColorBrush(Colors.Gray);
                    memoryText.Foreground = this.FindResource("MaterialOnSurfaceBrush") as IBrush
                        ?? new SolidColorBrush(Colors.Gray);
                }
            }
        }
        catch { }
    }
    
    /// <summary>
    /// 检查核心运行状态 - 同时检查P2P(main)和Link核心
    /// </summary>
    private void CheckCoreRunningStatus()
    {
        bool isMainRunning = System.Diagnostics.Process.GetProcessesByName("main").Length > 0;
        bool isLinkRunning = System.Diagnostics.Process.GetProcessesByName("link").Length > 0;
        
        if (_viewModel != null)
        {
            if (isMainRunning || isLinkRunning)
            {
                // 有核心正在运行，设置状态以显示FloatButton
                _viewModel.IsP2PRunning = true;
                
                // 根据运行的核心类型设置模式
                if (isLinkRunning)
                {
                    P2PStateService.SetRunning(true, CoreMode.Link);
                }
                else
                {
                    P2PStateService.SetRunning(true, CoreMode.P2P);
                }
            }
        }
    }
    
    /// <summary>
    /// 显示问候语
    /// </summary>
    private async void ShowGreeting()
    {
        var greeting = GetGreetingMessage();
        
        var greetingBorder = this.FindControl<Border>("GreetingBorder");
        var greetingText = this.FindControl<TextBlock>("GreetingText");
        
        if (greetingBorder == null || greetingText == null) return;
        
        // 设置问候语文本
        greetingText.Text = greeting;
        
        // 显示问候语（带动画）
        greetingBorder.IsVisible = true;
        
        // 淡入动画
        for (double i = 0; i <= 1; i += 0.1)
        {
            greetingBorder.Opacity = i;
            await Task.Delay(30);
        }
        
        // 显示3秒
        await Task.Delay(3000);
        
        // 淡出动画
        for (double i = 1; i >= 0; i -= 0.1)
        {
            greetingBorder.Opacity = i;
            await Task.Delay(30);
        }
        
        greetingBorder.IsVisible = false;

        // 如果冲突程序通知正在显示，将其滑动到底部
        var conflictToast = this.FindControl<Border>("ConflictProgramToastBorder");
        if (conflictToast is { IsVisible: true })
        {
            await SlideConflictToastBottomMargin(conflictToast, 84, 24);
        }
    }
    
    /// <summary>
    /// 根据时间获取问候语
    /// </summary>
    private static string GetGreetingMessage()
    {
        var hour = DateTime.Now.Hour;
        var userName = Environment.UserName;
        
        return hour switch
        {
            >= 6 and < 12 => $"上午好, {userName}",
            >= 12 and < 14 => $"中午好, {userName}",
            >= 14 and < 18 => $"下午好, {userName}",
            _ => $"晚上好, {userName}"
        };
    }

    private async Task CheckConflictProgramOnStartupAsync()
    {
        if (!ConfigService.Read<bool>("AutoDetectConflictProgram", true))
            return;

        for (var attempt = 0; attempt < 3; attempt++)
        {
            var detectedProgram = FindDetectedConflictProgram();
            if (detectedProgram != null)
            {
                ShowConflictProgramToast(detectedProgram.Message);
                return;
            }

            await Task.Delay(attempt == 0 ? 1500 : 3000);
        }
    }

    private static ConflictProgramDefinition? FindDetectedConflictProgram()
    {
        foreach (var conflictProgram in ConflictPrograms)
        {
            foreach (var executableName in conflictProgram.ExecutableNames)
            {
                var processName = Path.GetFileNameWithoutExtension(executableName);
                var processes = Process.GetProcessesByName(processName);
                try
                {
                    if (processes.Length > 0)
                        return conflictProgram;
                }
                finally
                {
                    foreach (var p in processes) p.Dispose();
                }
            }
        }

        return null;
    }

    private async void ShowConflictProgramToast(string message)
    {
        _conflictProgramToastCancellationTokenSource?.Cancel();
        var cancellationTokenSource = new System.Threading.CancellationTokenSource();
        _conflictProgramToastCancellationTokenSource = cancellationTokenSource;
        var token = cancellationTokenSource.Token;

        try
        {
            var toastBorder = this.FindControl<Border>("ConflictProgramToastBorder");
            var toastText = this.FindControl<TextBlock>("ConflictProgramToastText");
            if (toastBorder == null || toastText == null) return;

            toastText.Text = message;
            toastBorder.IsVisible = true;

            // 根据问候语是否可见，决定通知位置
            var greetingBorder = this.FindControl<Border>("GreetingBorder");
            var isGreetingVisible = greetingBorder is { IsVisible: true };
            toastBorder.Margin = new Thickness(32, 0, 32, isGreetingVisible ? 84 : 24);

            for (double i = 0; i <= 1; i += 0.1)
            {
                token.ThrowIfCancellationRequested();
                toastBorder.Opacity = i;
                await Task.Delay(30, token);
            }
            toastBorder.Opacity = 1;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(_conflictProgramToastCancellationTokenSource, cancellationTokenSource))
            {
                _conflictProgramToastCancellationTokenSource = null;
            }
            cancellationTokenSource.Dispose();
        }
    }

    private async void ConflictProgramToastBorder_PointerPressed(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        _conflictProgramToastCancellationTokenSource?.Cancel();
        var cancellationTokenSource = new System.Threading.CancellationTokenSource();
        _conflictProgramToastCancellationTokenSource = cancellationTokenSource;
        var token = cancellationTokenSource.Token;

        try
        {
            var toastBorder = this.FindControl<Border>("ConflictProgramToastBorder");
            if (toastBorder == null) return;

            for (double i = 1; i >= 0; i -= 0.1)
            {
                token.ThrowIfCancellationRequested();
                toastBorder.Opacity = i;
                await Task.Delay(30, token);
            }
            toastBorder.Opacity = 0;
            toastBorder.IsVisible = false;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        finally
        {
            _conflictProgramToastCancellationTokenSource = null;
            cancellationTokenSource.Dispose();
        }
    }

    private static async Task SlideConflictToastBottomMargin(Border toastBorder, double from, double to)
    {
        const int steps = 10;
        const int delayMs = 30;
        var step = (to - from) / steps;
        for (var i = 0; i <= steps; i++)
        {
            toastBorder.Margin = new Thickness(32, 0, 32, from + step * i);
            await Task.Delay(delayMs);
        }
    }
    
    /// <summary>
    /// 检查公告
    /// </summary>
    internal async Task CheckAnnouncementAsync()
    {
        const string CloudConfigUrl = "https://api.mct.mczlf.loft.games/PanelAlert";
        if (_isClosing || !IsVisible)
            return;

        try
        {
            using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            string jsonContent = await httpClient.GetStringAsync(CloudConfigUrl);
            var cloudConfig = JsonNode.Parse(jsonContent);
            bool show = cloudConfig?["Show"]?.GetValue<bool>() ?? false;
            string tagId = cloudConfig?["TagID"]?.ToString() ?? "";

            // 如果Show为false，直接返回（不显示任何内容）
            if (!show || _isClosing || !IsVisible)
            {
                return;
            }

            // 验证TagID格式
            if (string.IsNullOrEmpty(tagId) || tagId.Length != 6)
            {
                Console.WriteLine("云端TagID格式错误");
                return;
            }

            // 读取本地存储的历史TagID
            string localTagId = ConfigService.Read("PanelAlertID", "");

            // 获取button2控件
            var button2 = this.FindControl<Button>("button2");
            if (button2 == null) return;

            button2.IsVisible = true;
            if (localTagId != tagId && await ShowPanelAlertAsync())
                ConfigService.Write("PanelAlertID", tagId);
        }
        catch (HttpRequestException ex)
        {
            Console.WriteLine($"获取云端配置失败: {ex.Message}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"公告检查异常: {ex.Message}");
        }
        finally
        {
            if (_announcementDrawerTask is { IsCompleted: false } openDrawer)
                await openDrawer;
        }
    }
    
    /// <summary>
    /// 检查版本更新和支持状态
    /// </summary>
    internal async Task CheckVersionAsync()
    {
        bool enableCheck = ConfigService.Read("EnableVersionCheck", true);
        if (!enableCheck || _isClosing || !IsVisible) return;
        
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            await CheckVersionSupportAsync(client);
            Debug.WriteLine("版本检查完成");
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"版本检查失败: {ex.Message}");
        }
    }
    
    /// <summary>
    /// 检查版本是否在支持列表中
    /// </summary>
    private async Task CheckVersionSupportAsync(HttpClient client)
    {
        try
        {
            var supportList = await client.GetStringAsync("https://api.mct.mczlf.loft.games/007/SupportVer");
            if (_isClosing || !IsVisible)
                return;

            var versions = supportList.Split('\n');
            
            foreach (var v in versions)
            {
                if (v.Trim() == version)
                {
                    // 版本在支持列表中
                    LogSupportStatus("SupportVersion");
                    return;
                }
            }
            
            // 版本不在支持列表中
            await ShowNotSupportWarningAsync(client);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"检查版本支持状态失败: {ex.Message}");
        }
    }
    
    /// <summary>
    /// 显示版本不支持警告
    /// </summary>
    private async Task ShowNotSupportWarningAsync(HttpClient client)
    {
        try
        {
            string versionUrl = $"https://api.mct.mczlf.loft.games/007/{GetPlatformName()}_{GetArchitectureName()}/version";
            var cloudVersion = (await client.GetStringAsync(versionUrl)).Trim();
            if (_isClosing || !IsVisible)
                return;

            LogSupportStatus("NotSupportNow");

            // 显示警告对话框
            string message = $"当前版本不在支持列表内，请检查更新是否可用\n若发现有Bug，请勿反馈\n\n当前版本: {version}\n云版本: {cloudVersion}";
            await ExtensionUI.MD3MessageDialog.ShowAsync(this, message, "版本不支持", Material.Icons.MaterialIconKind.AlertCircle);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"显示不支持警告失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 获取平台名称
    /// </summary>
    private static string GetPlatformName()
    {
        if (OperatingSystem.IsWindows()) return "Win";
        if (OperatingSystem.IsLinux()) return "Linux";
        if (OperatingSystem.IsMacOS()) return "MacOS";
        return "Win";
    }

    /// <summary>
    /// 获取架构名称
    /// </summary>
    private static string GetArchitectureName()
    {
        return RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X86 => "X86",
            Architecture.X64 => "X64",
            Architecture.Arm => "Arm",
            Architecture.Arm64 => "Arm64",
            _ => "X64"
        };
    }
    
    /// <summary>
    /// 记录支持状态到日志
    /// </summary>
    private void LogSupportStatus(string status)
    {
        LocalStorageService.AppendAppLog(status + Environment.NewLine);
    }
    
    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (!_allowClose)
        {
            if (_closeRequestPending)
            {
                e.Cancel = true;
                return;
            }

            if (HasActiveCore())
            {
                e.Cancel = true;
                _ = HandleCloseRequestAsync();
                return;
            }
        }

        _isClosing = true;
        _trayIcon?.Dispose();
        _trayIcon = null;
        try
        {
            ConfigService.Delete("Server");
            ConfigService.Write("EnableRelay", false);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"清理关闭配置异常: {ex.Message}");
            LocalStorageService.AppendAppLog($"清理关闭配置异常：{ex}{Environment.NewLine}");
        }

        // 停止多播服务
        try
        {
            Server_Post.Stop_Post();
            Debug.WriteLine("多播服务已停止");
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"停止多播服务异常: {ex.Message}");
        }

        // 停止ET核心
        try
        {
            _ = ETModeService.Instance.StopETAsync();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"停止ET核心异常: {ex.Message}");
        }

        // 释放内存监控服务
        _memoryMonitorService?.Dispose();

        // 释放照片背景资源
        _cachedBackgroundImage ??= this.FindControl<Image>("BackgroundImage");
        if (_cachedBackgroundImage != null)
        {
            _cachedBackgroundImage.Source = null;
        }
        (_backgroundPhoto as IDisposable)?.Dispose();
        _backgroundPhoto = null;

        TempRunLogService.Cleanup();
    }
    
    /// <summary>
    /// 设置悬浮停止按钮
    /// </summary>
    private void SetupFloatingStopButton()
    {
        var floatingBtn = this.FindControl<Controls.FloatingStopButton>("FloatingStopBtn");
        if (floatingBtn == null) return;
        
        // 监听停止请求事件
        floatingBtn.StopRequested += OnFloatingStopRequested;
        floatingBtn.PointerEntered += (_, _) => _viewModel?.UpdateStopButtonToolTip();
        
    }
    
    /// <summary>
    /// 处理悬浮按钮停止请求 - 关闭P2P或Link核心
    /// </summary>
    private void OnFloatingStopRequested(object? sender, EventArgs e)
    {
        if (_viewModel?.StopCoreCommand.CanExecute(null) == true)
            _viewModel.StopCoreCommand.Execute(null);
    }

    /// <summary>
    /// P2P核心停止事件处理 - 更新状态隐藏FloatButton
    /// </summary>
    private void OnP2PCoreStopped(object? sender, EventArgs e)
    {
        // 核心已停止，更新状态以隐藏FloatButton
        if (_viewModel != null)
        {
            _viewModel.IsP2PRunning = false;
        }
        // 通知全局状态服务，让P2P页面也能更新状态
        P2PStateService.SetRunning(false);
    }
    
    private void SetupWatermark()
    {
        var watermarkBorder = this.FindControl<Border>("WatermarkBorder");
        if (watermarkBorder == null) return;
        
        // 根据配置显示/隐藏水印
        watermarkBorder.IsVisible = EnableWatermark;
        
        if (!EnableWatermark) return;
        
        // 更新水印文本
        var line1 = this.FindControl<TextBlock>("WatermarkLine1");
        var line2 = this.FindControl<TextBlock>("WatermarkLine2");
        
        if (line1 != null) line1.Text = WatermarkText;
        if (line2 != null) line2.Text = "若遇到问题请及时反馈Issue或Q群内";

        // 双击水印区域打开链接
        watermarkBorder.DoubleTapped += (s, e) =>
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://www.bilibili.com/video/BV1GJ411x7h7") { UseShellExecute = true });
            }
            catch { }
        };
    }

    private void SetupWindowForPlatform()
    {
        // macOS需要特殊处理：禁用扩展客户端区域以显示原生标题栏按钮
        if (_platformService.IsMacOS)
        {
            // macOS：禁用扩展客户端区域，使用系统原生标题栏（包含红黄绿按钮）
            ExtendClientAreaToDecorationsHint = false;

            // 隐藏自定义标题栏
            var titleBar = this.FindControl<Grid>("TitleBar");
            if (titleBar != null)
            {
                titleBar.IsVisible = false;
            }

            // 调整主内容区域边距
            var mainContentGrid = this.FindControl<Grid>("MainContentGrid");
            if (mainContentGrid != null)
            {
                mainContentGrid.Margin = new Thickness(0);
            }
        }
        else if (_platformService.IsLinux)
        {
            // Linux：禁用系统标题栏，只使用自定义标题栏
            SystemDecorations = SystemDecorations.None;
        }
        // Windows平台保持默认设置（自定义标题栏+Mica效果）
    }

    private void OnDataContextChanged(object? sender, System.EventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            _viewModel = vm;
            vm.StopAllCoresHandler = StopAllCoresFromButtonAsync;
            vm.ActiveCoreNamesProvider = GetActiveCoreNames;
            vm.UpdateStopButtonToolTip();
            vm.PropertyChanged += (s, args) =>
            {
                if (args.PropertyName == nameof(MainWindowViewModel.CurrentPageKey))
                {
                    UpdateNavigationButtonState(vm);
                }
            };
            UpdateNavigationButtonState(vm);
        }
    }

    private void OnNavigationButtonClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.Tag is string pageKey)
        {
            if (DataContext is MainWindowViewModel vm)
            {
                vm.NavigateToCommand.Execute(pageKey);
            }
        }
    }

    private void UpdateNavigationButtonState(MainWindowViewModel vm)
    {
        if (!IsLoaded)
            return;

        var nameScope = NameScope.GetNameScope(this);
        if (nameScope == null)
            return;

        var pageKey = vm.CurrentPageKey;

        // 获取所有导航控件
        var homeIndicator = nameScope.Find<Border>("HomeIndicator");
        var homeIcon = nameScope.Find<MaterialIcon>("HomeIcon");
        var homeText = nameScope.Find<TextBlock>("HomeText");
        var p2pIndicator = nameScope.Find<Border>("P2PIndicator");
        var p2pIcon = nameScope.Find<MaterialIcon>("P2PIcon");
        var p2pText = nameScope.Find<TextBlock>("P2PText");
        var linkIndicator = nameScope.Find<Border>("LinkIndicator");
        var linkIcon = nameScope.Find<MaterialIcon>("LinkIcon");
        var linkText = nameScope.Find<TextBlock>("LinkText");
        var etIndicator = nameScope.Find<Border>("ETIndicator");
        var etIcon = nameScope.Find<MaterialIcon>("ETIcon");
        var etText = nameScope.Find<TextBlock>("ETText");
        var optimizeIndicator = nameScope.Find<Border>("OptimizeIndicator");
        var optimizeIcon = nameScope.Find<MaterialIcon>("OptimizeIcon");
        var optimizeText = nameScope.Find<TextBlock>("OptimizeText");
        var updateIndicator = nameScope.Find<Border>("UpdateIndicator");
        var updateIcon = nameScope.Find<MaterialIcon>("UpdateIcon");
        var updateText = nameScope.Find<TextBlock>("UpdateText");
        var settingsIndicator = nameScope.Find<Border>("SettingsIndicator");
        var settingsIcon = nameScope.Find<MaterialIcon>("SettingsIcon");
        var settingsText = nameScope.Find<TextBlock>("SettingsText");

        // Reset all buttons
        ResetButtonStyle(homeIndicator, homeIcon, homeText);
        ResetButtonStyle(p2pIndicator, p2pIcon, p2pText);
        ResetButtonStyle(linkIndicator, linkIcon, linkText);
        ResetButtonStyle(etIndicator, etIcon, etText);
        ResetButtonStyle(optimizeIndicator, optimizeIcon, optimizeText);
        ResetButtonStyle(updateIndicator, updateIcon, updateText);
        ResetButtonStyle(settingsIndicator, settingsIcon, settingsText);

        // Highlight selected button
        (Border? indicator, MaterialIcon? icon, TextBlock? text) = pageKey switch
        {
            "Home" => (homeIndicator, homeIcon, homeText),
            "P2P" => (p2pIndicator, p2pIcon, p2pText),
            "Link" => (linkIndicator, linkIcon, linkText),
            "ET" => (etIndicator, etIcon, etText),
            "Optimize" => (optimizeIndicator, optimizeIcon, optimizeText),
            "Update" => (updateIndicator, updateIcon, updateText),
            "Settings" => (settingsIndicator, settingsIcon, settingsText),
            _ => (null, null, null)
        };

        if (indicator != null && icon != null && text != null)
        {
            SetButtonSelectedStyle(indicator, icon, text);
        }
    }

    private void ResetButtonStyle(Border? indicator, MaterialIcon? icon, TextBlock? text)
    {
        if (indicator != null)
            indicator.Background = new SolidColorBrush(Colors.Transparent);
        if (icon != null)
            icon.Foreground = this.FindResource("MaterialOnSurfaceBrush") as IBrush;
        if (text != null)
        {
            text.Foreground = this.FindResource("MaterialOnSurfaceBrush") as IBrush;
            text.Opacity = 0.7;
            text.FontWeight = FontWeight.Normal;
        }
    }

    private void SetButtonSelectedStyle(Border indicator, MaterialIcon icon, TextBlock text)
    {
        indicator.Background = this.FindResource("MaterialSecondaryContainerBrush") as IBrush;
        icon.Foreground = this.FindResource("MaterialOnSecondaryContainerBrush") as IBrush;
        text.Foreground = this.FindResource("MaterialOnSurfaceBrush") as IBrush;
        text.Opacity = 1.0;
        text.FontWeight = FontWeight.Medium;
    }

    // 窗口拖动功能
    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    // 窗口控制按钮事件处理
    private void OnMinimizeButtonClick(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void OnMaximizeButtonClick(object? sender, RoutedEventArgs e)
    {
        // 获取最大化图标控件
        var maximizeIcon = this.FindControl<MaterialIcon>("MaximizeIcon");
        
        if (WindowState == WindowState.Maximized)
        {
            WindowState = WindowState.Normal;
            if (maximizeIcon != null)
                maximizeIcon.Kind = Material.Icons.MaterialIconKind.WindowMaximize;
        }
        else
        {
            WindowState = WindowState.Maximized;
            if (maximizeIcon != null)
                maximizeIcon.Kind = Material.Icons.MaterialIconKind.WindowRestore;
        }
    }

    private void OnCloseButtonClick(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    // 标题栏功能按钮事件处理 - 保持与Form1相同的变量名
    private void buttonSZ_Click(object? sender, RoutedEventArgs e)
    {
        // 导航到设置页面
        if (DataContext is MainWindowViewModel vm)
        {
            vm.NavigateToCommand.Execute("Settings");
        }
    }

    private void button_color_Click(object? sender, RoutedEventArgs e)
    {
        // 导航到帮助页面
        if (DataContext is MainWindowViewModel vm)
        {
            vm.NavigateToCommand.Execute("Help");
        }
    }

    private async void button1_Click(object? sender, RoutedEventArgs e)
    {
        // 刷新当前页面 - 严格按照Form1实现
        try
        {
            if (DataContext is MainWindowViewModel vm)
            {
                // 使用 NavigationService 刷新当前页面
                vm.RefreshCurrentPage();
            }
        }
        catch (Exception ex)
        {
            await ShowMessageBoxAsync($"重载失败：{ex.Message}", "确定", "错误");
        }
    }

    private async void button_mclogs_Click(object? sender, RoutedEventArgs e)
    {
        // 严格按照Form1实现云日志上传
        // button_mclogs.Loading = true; // Avalonia没有内置Loading属性
        const string api = "https://api.mclo.gs/1/log";
        try
        {
            string logPath = LocalStorageService.AppLogPath;
            string configPath = LocalStorageService.GetTempFilePath("config.json");
            string AppconfigPath = LocalStorageService.ConfigFilePath;

            // GetNetVersion
            string Netversion = Environment.Version.ToString();
            // GetSysVersion
            string SystemEvVersion = Environment.OSVersion.VersionString + " " + (Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit");

            if (!File.Exists(logPath) || !File.Exists(configPath) || !File.Exists(AppconfigPath))
            {
                await ShowMessageBoxAsync("日志文件不存在！", "确定", "云日志上传");
                return;
            }

            string logContent;
            var logFileInfo = new FileInfo(logPath);
            if (logFileInfo.Length > MaxMclogsUploadLogBytes)
            {
                logContent = LocalStorageService.ReadTextTail(logPath, MaxMclogsUploadLogBytes);
            }
            else
            {
                logContent = File.ReadAllText(logPath, Encoding.UTF8);
            }
            string logAppConfig = File.ReadAllText(AppconfigPath, Encoding.UTF8);
            string logConfig = File.ReadAllText(configPath, Encoding.UTF8);
            var j = JsonNode.Parse(logConfig);
            var apps = j?["apps"]?.AsArray();
            var app = apps?.Count > 0 ? apps[0] : null;
            
            var configObj = new
            {
                Node = j?["network"]?["Node"]?.ToString(),
                SrcPort = app?["SrcPort"]?.ToString(),
                PeerNode = app?["PeerNode"]?.ToString(),
                DstPort = app?["DstPort"]?.ToString(),
                RelayNode = app?["RelayNode"]?.ToString(),
                Enabled = app?["Enabled"]?.ToString(),
                App = app
            };
            string configJson = JsonSerializer.Serialize(configObj, JsonOptions);
            
            string body = $"UploadTime: {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n" +
                $"MachineName: {Environment.MachineName}\n" +
                $"APPVersion: {version}\n" +
                $"NetVersion:{Netversion}\n" +
                $"SysVersion:{SystemEvVersion}\n\n" +
                $"=========P2PConfig==============\n" +
                $"{configJson}\n\n" +
                $"========APPConfig.ini===========\n" +
                $"{logAppConfig}\n\n" +
                $"===Full_APPLog.ini===\n" +
                $"{logContent}";
            
            body = body
                   .Replace("tokenNormal", "MinecraftConnectTool")
                   .Replace("16947733", "690625244")
                   .Replace("openp2p.cn@gmail.com", "admin@mczlf.xyz")
                   .Replace("openp2p start", "Powered by OpenP2P");
            
            using var hc = new HttpClient();
            var content = new StringContent("content=" + Uri.EscapeDataString(body),
                                            Encoding.UTF8,
                                            "application/x-www-form-urlencoded");

            string resp = await hc.PostAsync(api, content)
                                  .ContinueWith(t => t.Result.Content.ReadAsStringAsync().Result);

            var json = JsonNode.Parse(resp);
            bool success = json?["success"]?.GetValue<bool>() ?? false;
            
            if (!success)
            {
                string error = json?["error"]?.ToString() ?? "未知错误";
                await ShowMessageBoxAsync($"上传失败：{error}", "确定", "云日志上传");
                return;
            }

            string url = json?["url"]?.ToString() ?? "";
            // 复制到剪贴板
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel?.Clipboard != null)
            {
                await topLevel.Clipboard.SetTextAsync(url);
            }
            await ShowMessageBoxAsync($"上传成功！\n日志地址：{url}\n\n已复制入剪切板中，可直接粘贴哦", "确定", "云日志上传");
        }
        catch (Exception ex)
        {
            await ShowMessageBoxAsync($"上传失败：{ex.Message}", "确定", "云日志上传");
        }
    }

    /// <summary>
    /// 显示简单消息框 - 沉浸式标题栏风格，支持亮色/暗色主题
    /// </summary>
    /// <param name="message">消息内容</param>
    /// <param name="buttonText">按钮文本</param>
    /// <param name="title">标题，默认为"增强提醒"</param>
    private async Task ShowMessageBoxAsync(string message, string buttonText, string title = "增强提醒")
    {
        // 先创建窗口引用（用于关闭按钮）
        Window? dialogWindow = null;

        // 获取当前主题是否为暗色
        bool isDarkTheme = ActualThemeVariant == ThemeVariant.Dark;

        // 创建主内容区域 - 使用动态资源适配主题
        var mainContent = new Grid
        {
            RowDefinitions = new RowDefinitions
            {
                new RowDefinition(GridLength.Auto),    // 标题栏
                new RowDefinition(GridLength.Star),    // 内容
                new RowDefinition(GridLength.Auto)     // 按钮
            },
            Margin = new Thickness(0),
            Background = new SolidColorBrush(isDarkTheme ? new Color(255, 45, 45, 45) : new Color(255, 255, 255, 255))
        };

        // 创建关闭按钮
        var closeButton = new Button
        {
            Width = 32,
            Height = 32,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Content = new MaterialIcon
            {
                Kind = MaterialIconKind.Close,
                Width = 16,
                Height = 16,
                Foreground = new SolidColorBrush(isDarkTheme ? Colors.White : Colors.Black)
            }
        };

        // 沉浸式标题栏（5%透明度）- 根据主题调整
        var titleBar = new Border
        {
            Background = new SolidColorBrush(isDarkTheme 
                ? new Color(13, 255, 255, 255)  // 暗色：5%透明白色
                : new Color(13, 0, 0, 0)),      // 亮色：5%透明黑色
            Height = 40,
            Padding = new Thickness(16, 0, 8, 0),
            Child = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions
                {
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto)
                },
                Children =
                {
                    new TextBlock
                    {
                        Text = title,
                        FontSize = 14,
                        FontWeight = FontWeight.Medium,
                        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                        Foreground = new SolidColorBrush(isDarkTheme ? Colors.White : Colors.Black)
                    },
                    closeButton
                }
            }
        };
        Grid.SetRow(titleBar, 0);
        mainContent.Children.Add(titleBar);

        // 消息内容
        var messageBlock = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 14,
            LineHeight = 22,
            Margin = new Thickness(24, 20, 24, 20),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Foreground = new SolidColorBrush(isDarkTheme ? Colors.White : Colors.Black)
        };
        Grid.SetRow(messageBlock, 1);
        mainContent.Children.Add(messageBlock);

        // 确定按钮
        var okButton = new Button
        {
            Content = buttonText,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Width = 80,
            Height = 32,
            Margin = new Thickness(0, 0, 24, 20)
        };
        Grid.SetRow(okButton, 2);
        mainContent.Children.Add(okButton);

        // 创建窗口（沉浸式，无原生标题栏）
        dialogWindow = new Window
        {
            Width = 420,
            Height = 220,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            ShowInTaskbar = false,
            SystemDecorations = SystemDecorations.None, // 移除系统装饰（原生标题栏）
            Content = mainContent
        };

        // 设置按钮点击事件
        closeButton.Click += (s, e) => dialogWindow.Close();
        okButton.Click += (s, e) => dialogWindow.Close();

        await dialogWindow.ShowDialog(this);
    }

    private async void buttonAI_Click(object? sender, RoutedEventArgs e)
    {
        string logContent = string.Empty;
        string pageName = string.Empty;

        // 根据当前页面获取对应日志
        if (_viewModel?.CurrentPage is Pages.LinkPage linkPage && linkPage.DataContext is ViewModels.Pages.LinkPageViewModel linkVm)
        {
            pageName = "Link模式";
            logContent = ReadAiLogSafely(pageName, linkVm.LogText ?? string.Empty);
        }
        else if (_viewModel?.CurrentPage is Pages.P2PPage p2pPage && p2pPage.DataContext is ViewModels.Pages.P2PPageViewModel p2pVm)
        {
            pageName = "P2P模式";
            logContent = ReadAiLogSafely(pageName, p2pVm.LogText ?? string.Empty);
        }
        else if (_viewModel?.CurrentPage is Pages.ETPage etPage && etPage.DataContext is ViewModels.Pages.ETPageViewModel etVm)
        {
            pageName = "ET模式";
            logContent = ReadAiLogSafely(pageName, etVm.LogText ?? string.Empty);
        }
        else
        {
            string logFilePath = LocalStorageService.AppLogPath;
            if (File.Exists(logFilePath))
                logContent = LocalStorageService.ReadTextTail(logFilePath, MaxAiAnalyzeLogBytes, MaxAiAnalyzeLogLines);
            pageName = "全局日志";
        }

        if (string.IsNullOrWhiteSpace(logContent))
        {
            logContent = "暂无日志内容";
        }

        var panel = new RightPage.PanelAiAnalyze(logContent, _aiServerUrl, pageName, _aiTimeoutSeconds);
        var drawer = await ShowRightDrawerAsync(panel, 420);

        // 绑定关闭事件
        if (panel.DataContext is ViewModels.RightPage.PanelAiAnalyzeViewModel vm)
        {
            vm.CloseRequested += async (s, ev) =>
            {
                if (drawer != null)
                {
                    var grid = drawer.Content as Grid;
                    if (grid != null &&
                        grid.Children.Count > 1 &&
                        grid.Children[1] is Border border)
                    {
                        await CloseRightDrawerAsync(drawer, grid, border, 420);
                    }
                }
            };
        }
    }

    private string ReadAiLogSafely(string pageName, string fallbackLog)
    {
        try
        {
            var runLog = TempRunLogService.Read(pageName, MaxAiAnalyzeLogBytes, MaxAiAnalyzeLogLines);
            if (!string.IsNullOrWhiteSpace(runLog))
                return runLog;
        }
        catch { }

        return fallbackLog;
    }

    private async void button2_Click(object? sender, RoutedEventArgs e)
    {
        await ShowPanelAlertAsync();
    }

    /// <summary>
    /// 显示右侧Drawer - 通用方法，供所有RightPanel使用
    /// </summary>
    /// <param name="content">Drawer内容控件</param>
    /// <param name="width">Drawer宽度，默认350</param>
    /// <param name="configureWindow">显示前配置窗口</param>
    /// <returns>Drawer窗口实例，可用于手动关闭</returns>
    private async Task<Window> ShowRightDrawerAsync(Control content, double width = 350,
        Action<Window>? configureWindow = null)
    {
        // 创建遮罩层
        var overlayGrid = new Grid
        {
            Background = new SolidColorBrush(new Color(128, 0, 0, 0)), // 半透明遮罩
            Opacity = 0
        };

        // 创建遮罩点击关闭区域
        var maskBorder = new Border
        {
            Background = Brushes.Transparent,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch
        };
        overlayGrid.Children.Add(maskBorder);

        // Drawer内容容器
        var drawerBorder = new Border
        {
            Width = width,
            Background = this.FindResource("MaterialSurfaceBrush") as IBrush,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch
        };

        // 初始位置在屏幕右侧外
        drawerBorder.RenderTransform = new TranslateTransform((int)width, 0);
        drawerBorder.Child = content;
        overlayGrid.Children.Add(drawerBorder);

        // 创建Popup窗口 - 与主窗口完全重合
        var popupWindow = new Window
        {
            Width = this.Width,
            Height = this.Height, // 全覆盖高度
            WindowStartupLocation = WindowStartupLocation.Manual,
            Position = new PixelPoint(
                (int)this.Position.X,
                (int)this.Position.Y
            ),
            CanResize = false,
            ShowInTaskbar = false,
            SystemDecorations = SystemDecorations.None,
            Background = Brushes.Transparent,
            Content = overlayGrid
        };

        // 点击遮罩关闭
        maskBorder.PointerPressed += (s, e) =>
        {
            _ = CloseRightDrawerAsync(popupWindow, overlayGrid, drawerBorder, (int)width);
        };

        // 显示窗口
        configureWindow?.Invoke(popupWindow);
        popupWindow.Show(this);

        // 动画：遮罩淡入 + Drawer滑入
        await Task.Delay(10);

        // 遮罩淡入
        for (double i = 0; i <= 1; i += 0.1)
        {
            overlayGrid.Opacity = i;
            await Task.Delay(20);
        }

        // Drawer滑入动画
        int step = (int)(width / 15);
        for (int x = (int)width; x >= 0; x -= step)
        {
            drawerBorder.RenderTransform = new TranslateTransform(x, 0);
            await Task.Delay(10);
        }
        drawerBorder.RenderTransform = new TranslateTransform(0, 0);

        return popupWindow;
    }

    /// <summary>
    /// 关闭右侧Drawer
    /// </summary>
    private async Task CloseRightDrawerAsync(Window popupWindow, Grid overlayGrid, Border drawerBorder, int width)
    {
        // Drawer滑出动画
        int step = width / 15;
        for (int x = 0; x <= width; x += step)
        {
            drawerBorder.RenderTransform = new TranslateTransform(x, 0);
            await Task.Delay(10);
        }

        // 遮罩淡出
        for (double i = 1; i >= 0; i -= 0.1)
        {
            overlayGrid.Opacity = i;
            await Task.Delay(20);
        }

        popupWindow.Close();
    }

    /// <summary>
    /// 显示云公告PanelAlert
    /// </summary>
    internal Task<bool> ShowPanelAlertAsync()
    {
        if (_isClosing || !IsVisible)
            return Task.FromResult(false);

        if (_announcementDrawerTask is { IsCompleted: false } openDrawer)
            return openDrawer;

        return _announcementDrawerTask = OpenAnnouncementDrawerAsync();
    }

    private async Task<bool> OpenAnnouncementDrawerAsync()
    {
        var panelAlert = new RightPage.PanelAlert();
        var dismissed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await ShowRightDrawerAsync(panelAlert, 350, ConfigureWindow);
        await dismissed.Task;

        return !_isClosing && IsVisible;

        void ConfigureWindow(Window window)
        {
            window.Closed += (_, _) => dismissed.TrySetResult();

            panelAlert.CloseRequested += async (s, e) =>
            {
                if (window.Content is Grid grid &&
                    grid.Children.Count > 1 &&
                    grid.Children[1] is Border border)
                {
                    await CloseRightDrawerAsync(window, grid, border, 350);
                }
            };
        }
    }

    /// <summary>
    /// 显示贡献者与鸣谢PanelThanks
    /// </summary>
    public async Task ShowPanelThanksAsync()
    {
        var panelThanks = new RightPage.PanelThanks();
        var drawerWindow = await ShowRightDrawerAsync(panelThanks, 380);

        panelThanks.CloseRequested += async (s, e) =>
        {
            if (drawerWindow.Content is Grid grid &&
                grid.Children.Count > 1 &&
                grid.Children[1] is Border border)
            {
                await CloseRightDrawerAsync(drawerWindow, grid, border, 380);
            }
        };
    }

    /// <summary>
    /// 显示自定义邀请信息PanelInviteEdit
    /// </summary>
    public async Task ShowPanelInviteEditAsync()
    {
        var panelInviteEdit = new RightPage.PanelInviteEdit();
        var drawerWindow = await ShowRightDrawerAsync(panelInviteEdit, 350);

        // 绑定关闭事件
        panelInviteEdit.CloseRequested += async (s, e) =>
        {
            if (drawerWindow.Content is Grid grid &&
                grid.Children.Count > 1 &&
                grid.Children[1] is Border border)
            {
                await CloseRightDrawerAsync(drawerWindow, grid, border, 350);
            }
        };
    }

    /// <summary>
    /// 显示玩家管理面板PanelPlayerManager
    /// </summary>
    public async Task ShowPanelPlayerManagerAsync()
    {
        var panelPlayerManager = new RightPage.PanelPlayerManager();
        var drawerWindow = await ShowRightDrawerAsync(panelPlayerManager, 380);

        // 绑定关闭事件
        panelPlayerManager.CloseRequested += async (s, e) =>
        {
            if (drawerWindow.Content is Grid grid &&
                grid.Children.Count > 1 &&
                grid.Children[1] is Border border)
            {
                await CloseRightDrawerAsync(drawerWindow, grid, border, 380);
            }
        };
    }

    /// <summary>
    /// 显示ET房间列表面板ETRoomList
    /// </summary>
    public async Task ShowETRoomListAsync()
    {
        var etRoomList = new RightPage.ETRoomList();
        var drawerWindow = await ShowRightDrawerAsync(etRoomList, 380);

        // 绑定关闭事件
        etRoomList.CloseRequested += async (s, e) =>
        {
            if (drawerWindow.Content is Grid grid &&
                grid.Children.Count > 1 &&
                grid.Children[1] is Border border)
            {
                await CloseRightDrawerAsync(drawerWindow, grid, border, 380);
            }
        };
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    private void paintLogo()
    {
        const string logo = @" _____ ______   ___  ________   _______   ________  ________  ________  ________ _________  ________  ________  ________   ________   _______   ________ _________  _________  ________  ________  ___          
|\   _ \  _   \|\  \|\   ___  \|\  ___ \ |\   ____\|\   __  \|\   __  \|\  _____\\___   ___\\   ____\|\   __  \|\   ___  \|\   ___  \|\  ___ \ |\   ____\\___   ___\\___   ___\\   __  \|\   __  \|\  \         
\ \  \\\__\ \  \ \  \ \  \\ \  \ \   __/|\ \  \___|\ \  \|\  \ \  \|\  \ \  \__/\|___ \  \_\ \  \___|\ \  \|\  \ \  \\ \  \ \  \\ \  \ \   __/|\ \  \___\|___ \  \_\|___ \  \_\ \  \|\  \ \  \|\  \ \  \        
 \ \  \\|__| \  \ \  \ \  \\ \  \ \  \_|/_\ \  \    \ \   _  _\ \   __  \ \   __\    \ \  \ \ \  \    \ \  \\\  \ \  \\ \  \ \  \\ \  \ \  \_|/_\ \  \       \ \  \     \ \  \ \ \  \\\  \ \  \\\  \ \  \       
  \ \  \    \ \  \ \  \ \  \\ \  \ \  \_|\ \ \  \____\ \  \\  \\ \  \ \  \ \  \_|     \ \  \ \ \  \____\ \  \\\  \ \  \\ \  \ \  \\ \  \ \  \_|\ \ \  \____   \ \  \     \ \  \ \ \  \\\  \ \  \\\  \ \  \____  
   \ \__\    \ \__\ \__\ \__\\ \__\ \_______\ \_______\ \__\\ _\\ \__\ \__\ \__\       \ \__\ \ \_______\ \_______\ \__\\ \__\ \__\\ \__\ \_______\ \_______\  \ \__\     \ \__\ \ \_______\ \_______\ \_______\
    \|__|     \|__|\|__|\|__| \|__|\|_______|\|_______|\|__|\|__|\|__|\|__|\|__|        \|__|  \|_______|\|_______|\|__| \|__|\|__| \|__|\|_______|\|_______|   \|__|      \|__|  \|_______|\|_______|\|_______|
                                                                                                                                                                                                                
                                                                                                                                                                                                                                                                                                                                                                                                                              
";
        try
        {
            Console.WriteLine(logo);
        }
        catch (IOException)
        {
        }
    }
}
