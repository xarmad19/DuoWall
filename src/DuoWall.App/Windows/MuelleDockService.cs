using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using DuoWall.Core.Services;

namespace DuoWall.App.Windows;

/// <summary>
/// Manages the bundled crafter-station/Muelle native Windows dock &amp; top menu bar sidecar
/// (`muelle.exe` and `muelle-settings.exe`), including Win32 IPC for live config reloads,
/// wallpaper backdrop updates, and clean Windows taskbar restoration.
/// </summary>
public sealed class MuelleDockService : IDisposable
{
    private const string DockWindowClass = "MuelleWindow";
    private const string ConfigChangedMessageName = "Muelle.ConfigChanged";
    private const uint WM_SETTINGCHANGE = 0x001A;
    private const uint SPI_SETDESKWALLPAPER = 0x0014;
    private const int SW_SHOW = 5;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindowW(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterWindowMessageW(string lpString);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    private readonly MuelleConfigService _configService;
    private bool _disposed;
    private bool _startedByDuoWall;

    public MuelleDockService(MuelleConfigService configService)
    {
        _configService = configService;
    }

    public MuelleConfigService ConfigService => _configService;

    public string? FindDockExePath() => ResolveMuelleBinary("muelle.exe");

    public string? FindSettingsExePath() => ResolveMuelleBinary("muelle-settings.exe");

    public bool IsBundled => FindDockExePath() != null;

    public bool IsDockRunning
    {
        get
        {
            if (FindWindowW(DockWindowClass, null) != IntPtr.Zero)
                return true;

            try
            {
                return Process.GetProcessesByName("muelle").Length > 0;
            }
            catch
            {
                return false;
            }
        }
    }

    public bool StartDock(out string statusMessage)
    {
        string? dockExe = FindDockExePath();
        if (string.IsNullOrWhiteSpace(dockExe) || !File.Exists(dockExe))
        {
            statusMessage = "Bundled Muelle binary (Muelle\\muelle.exe) was not found in the application directory.";
            return false;
        }

        _configService.EnsureInitializedForDuoWall();

        if (IsDockRunning)
        {
            NotifyConfigChanged();
            statusMessage = "Muelle Dock is already active and synchronized.";
            return true;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = dockExe,
                WorkingDirectory = Path.GetDirectoryName(dockExe) ?? AppContext.BaseDirectory,
                UseShellExecute = false
            };
            Process.Start(psi);
            _startedByDuoWall = true;

            // Wait briefly for MuelleWindow to register so UI status reflects immediately
            for (int i = 0; i < 15; i++)
            {
                if (FindWindowW(DockWindowClass, null) != IntPtr.Zero)
                    break;
                Thread.Sleep(60);
            }

            statusMessage = "Muelle Dock & Menu Bar started (Windows taskbar handed off cleanly).";
            return true;
        }
        catch (Exception ex)
        {
            statusMessage = $"Failed to launch Muelle Dock: {ex.Message}";
            return false;
        }
    }

    public bool StopDockAndRestoreTaskbar(out string statusMessage)
    {
        string? dockExe = FindDockExePath();
        try
        {
            if (!string.IsNullOrWhiteSpace(dockExe) && File.Exists(dockExe))
            {
                var psi = new ProcessStartInfo
                {
                    FileName = dockExe,
                    Arguments = "--restore",
                    WorkingDirectory = Path.GetDirectoryName(dockExe) ?? AppContext.BaseDirectory,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var proc = Process.Start(psi);
                proc?.WaitForExit(5000);
            }

            // Close Muelle Settings if open, then ensure no orphaned muelle dock processes linger
            foreach (var procName in new[] { "muelle-settings", "muelle" })
            {
                foreach (var p in Process.GetProcessesByName(procName))
                {
                    try
                    {
                        if (!p.HasExited)
                        {
                            p.WaitForExit(800);
                            if (!p.HasExited && string.Equals(procName, "muelle", StringComparison.OrdinalIgnoreCase))
                                p.Kill(entireProcessTree: true);
                        }
                    }
                    catch { }
                    finally
                    {
                        p.Dispose();
                    }
                }
            }

            EnsureNativeTaskbarsVisible();
            _startedByDuoWall = false;
            statusMessage = "Muelle Dock stopped and default Windows taskbar restored.";
            return true;
        }
        catch (Exception ex)
        {
            EnsureNativeTaskbarsVisible();
            statusMessage = $"Restored Windows taskbar (Muelle cleanup note: {ex.Message}).";
            return false;
        }
    }

    public bool RestartDock(out string statusMessage)
    {
        StopDockAndRestoreTaskbar(out _);
        Thread.Sleep(180);
        return StartDock(out statusMessage);
    }

    public bool OpenMuelleSettings(out string statusMessage)
    {
        string? settingsExe = FindSettingsExePath();
        if (string.IsNullOrWhiteSpace(settingsExe) || !File.Exists(settingsExe))
        {
            statusMessage = "Muelle Settings studio executable (Muelle\\muelle-settings.exe) was not found.";
            return false;
        }

        try
        {
            _configService.EnsureInitializedForDuoWall();
            Process.Start(new ProcessStartInfo
            {
                FileName = settingsExe,
                WorkingDirectory = Path.GetDirectoryName(settingsExe) ?? AppContext.BaseDirectory,
                UseShellExecute = false
            });
            statusMessage = "Opened Muelle Settings Studio.";
            return true;
        }
        catch (Exception ex)
        {
            statusMessage = $"Unable to launch Muelle Settings Studio: {ex.Message}";
            return false;
        }
    }

    public void SaveAndNotify(MuellePreferences prefs, bool previewMascot = false)
    {
        _configService.SavePreferences(prefs);
        NotifyConfigChanged(previewMascot);
    }

    public static void NotifyConfigChanged(bool previewMascot = false)
    {
        IntPtr dockHwnd = FindWindowW(DockWindowClass, null);
        if (dockHwnd == IntPtr.Zero) return;

        uint msg = RegisterWindowMessageW(ConfigChangedMessageName);
        if (msg != 0)
        {
            PostMessageW(dockHwnd, msg, previewMascot ? new IntPtr(1) : IntPtr.Zero, IntPtr.Zero);
        }
    }

    public static void NotifyWallpaperChanged()
    {
        IntPtr dockHwnd = FindWindowW(DockWindowClass, null);
        if (dockHwnd == IntPtr.Zero) return;

        PostMessageW(dockHwnd, WM_SETTINGCHANGE, new IntPtr(SPI_SETDESKWALLPAPER), IntPtr.Zero);
    }

    private static void EnsureNativeTaskbarsVisible()
    {
        try
        {
            IntPtr primary = FindWindowW("Shell_TrayWnd", null);
            if (primary != IntPtr.Zero)
                ShowWindow(primary, SW_SHOW);

            EnumWindows((hwnd, _) =>
            {
                var sb = new StringBuilder(64);
                if (GetClassName(hwnd, sb, sb.Capacity) > 0 &&
                    string.Equals(sb.ToString(), "Shell_SecondaryTrayWnd", StringComparison.Ordinal))
                {
                    ShowWindow(hwnd, SW_SHOW);
                }
                return true;
            }, IntPtr.Zero);
        }
        catch { }
    }

    private static string? ResolveMuelleBinary(string fileName)
    {
        var candidates = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "Muelle", fileName),
            Path.Combine(AppContext.BaseDirectory, fileName)
        };

        string? dir = AppContext.BaseDirectory;
        for (int i = 0; i < 6 && !string.IsNullOrWhiteSpace(dir); i++)
        {
            candidates.Add(Path.Combine(dir, "src", "DuoWall.App", "Muelle", fileName));
            dir = Path.GetDirectoryName(dir);
        }

        return candidates.FirstOrDefault(File.Exists);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_startedByDuoWall)
        {
            StopDockAndRestoreTaskbar(out _);
        }
    }
}
