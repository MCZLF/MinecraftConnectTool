using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace MinecraftConnectTool.Services;

[SupportedOSPlatform("windows")]
internal static class WindowsRenderStartupRecovery
{
    public const string RetryArgument = "--render-bundle-retry";
    private const string ExtractDirectoryVariable = "DOTNET_BUNDLE_EXTRACT_BASE_DIR";

    public static bool IsLoadFailure(Exception exception)
    {
        for (Exception? error = exception; error != null; error = error.InnerException)
        {
            if ((error is DllNotFoundException && (error.Message.Contains("'libSkiaSharp'", StringComparison.OrdinalIgnoreCase)
                    || error.Message.Contains("'libHarfBuzzSharp'", StringComparison.OrdinalIgnoreCase)))
                || (error is BadImageFormatException && error.Source is "SkiaSharp" or "HarfBuzzSharp"))
                return true;
        }
        return false;
    }

    [UnconditionalSuppressMessage("SingleFile", "IL3000", Justification = "An empty assembly location identifies the in-memory Windows bundle.")]
    public static bool TryRestart(string[] args, bool isAdmin)
    {
        if (typeof(WindowsRenderStartupRecovery).Assembly.Location.Length != 0
            || Array.IndexOf(args, RetryArgument) >= 0
            || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ExtractDirectoryVariable))
            || Environment.ProcessPath is not { } processPath)
            return false;

        try
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!Path.IsPathFullyQualified(local))
                return false;

            // Only the retry process uses this per-user cache. Never delete a live bundle cache.
            var startInfo = new ProcessStartInfo(processPath)
            {
                UseShellExecute = false,
                WorkingDirectory = Environment.CurrentDirectory
            };
            var recoveryDirectory = Directory.CreateDirectory(Path.Combine(local, "MinecraftConnectTool", "BundleRecovery"));
            startInfo.Environment[ExtractDirectoryVariable] = recoveryDirectory.FullName;
            foreach (var arg in args)
                startInfo.ArgumentList.Add(arg);
            startInfo.ArgumentList.Add(RetryArgument);
            if (isAdmin && Array.IndexOf(args, "--admin") < 0)
                startInfo.ArgumentList.Add("--admin");

            using var process = Process.Start(startInfo);
            return process != null;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return false;
        }
    }

    public static void ShowFailure() => MessageBoxW(IntPtr.Zero,
        "无法加载渲染组件。请重新下载客户端，并检查安全软件是否隔离了 libSkiaSharp 或 libHarfBuzzSharp。如仍无法启动，请提交崩溃报告。",
        "Minecraft Connect Tool", 0x10);

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr window, string text, string caption, uint type);
}
