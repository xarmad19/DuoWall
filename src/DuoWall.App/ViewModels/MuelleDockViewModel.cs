using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DuoWall.App.Windows;
using DuoWall.Core.Models;
using DuoWall.Core.Services;
using DuoWall.Core.Storage;
using DuoWall.Core.Theming;

namespace DuoWall.App.ViewModels;

public sealed partial class MuelleDockViewModel : ObservableObject
{
    private readonly DuoWallDatabase _db;
    private readonly MuelleDockService _service;
    private readonly Func<GlassmorphismStyle> _getLiveGlassStyle;
    private readonly Action<string, bool> _setStatus;

    private AppSettings _settings = new();
    private bool _suppressPush;
    private DispatcherTimer? _liveGlassSyncTimer;

    public MuelleDockViewModel(
        DuoWallDatabase db,
        MuelleDockService service,
        Func<GlassmorphismStyle> getLiveGlassStyle,
        Action<string, bool> setStatus)
    {
        _db = db;
        _service = service;
        _getLiveGlassStyle = getLiveGlassStyle;
        _setStatus = setStatus;
    }

    public IReadOnlyList<MuelleAppearance> AppearanceOptions { get; } = Enum.GetValues<MuelleAppearance>();
    public IReadOnlyList<MuelleDockPosition> DockPositionOptions { get; } = Enum.GetValues<MuelleDockPosition>();
    public IReadOnlyList<MuelleDockDensity> DockDensityOptions { get; } = Enum.GetValues<MuelleDockDensity>();
    public IReadOnlyList<MuelleHidingMode> HidingModeOptions { get; } = Enum.GetValues<MuelleHidingMode>();
    public IReadOnlyList<MuelleAutoHideSpeed> AutoHideSpeedOptions { get; } = Enum.GetValues<MuelleAutoHideSpeed>();
    public IReadOnlyList<MuelleGenieSpeed> GenieSpeedOptions { get; } = Enum.GetValues<MuelleGenieSpeed>();
    public IReadOnlyList<MuelleIslandStyle> IslandStyleOptions { get; } = Enum.GetValues<MuelleIslandStyle>();
    public IReadOnlyList<MuelleMascotCharacter> MascotCharacters { get; } = Enum.GetValues<MuelleMascotCharacter>();
    public IReadOnlyList<MuelleWeatherUnit> WeatherUnitOptions { get; } = Enum.GetValues<MuelleWeatherUnit>();

    [ObservableProperty] private bool _enableMuelleDock;
    [ObservableProperty] private bool _isDockRunning;
    [ObservableProperty] private string _dockStatusLabel = "Stopped (Windows Taskbar Active)";
    [ObservableProperty] private string _activeGlassSummary = "Frosted Glass";
    [ObservableProperty] private string _muelleConfigPath = MuelleConfigService.GetDefaultConfigPath();

    // Appearance
    [ObservableProperty] private MuelleAppearance _appearance = MuelleAppearance.Auto;
    [ObservableProperty] private bool _separateMenuBarAppearance;
    [ObservableProperty] private MuelleAppearance _menuBarAppearance = MuelleAppearance.Auto;

    // Dock Layout & Magnification
    [ObservableProperty] private MuelleDockPosition _dockPosition = MuelleDockPosition.Bottom;
    [ObservableProperty] private int _iconSize = 48;
    [ObservableProperty] private bool _magnification = true;
    [ObservableProperty] private int _magnifiedSize = 77;
    [ObservableProperty] private MuelleDockDensity _dockDensity = MuelleDockDensity.Normal;
    [ObservableProperty] private int _dockEdgeGap = 8;

    // Behavior & Window Effects
    [ObservableProperty] private MuelleHidingMode _dockHidingMode = MuelleHidingMode.Intelligent;
    [ObservableProperty] private MuelleAutoHideSpeed _dockAutoHideSpeed = MuelleAutoHideSpeed.Fast;
    [ObservableProperty] private bool _genie = true;
    [ObservableProperty] private MuelleGenieSpeed _genieSpeed = MuelleGenieSpeed.Fast;
    [ObservableProperty] private bool _showMinimized;
    [ObservableProperty] private bool _showOtherWorkspaces;
    [ObservableProperty] private bool _bounceOnOpen = true;
    [ObservableProperty] private bool _showIndicators = true;
    [ObservableProperty] private bool _showRecents = true;
    [ObservableProperty] private bool _jumpLists = true;

    // Dock Items
    [ObservableProperty] private bool _showStart = true;
    [ObservableProperty] private bool _pinExplorer = true;
    [ObservableProperty] private bool _showDownloads = true;
    [ObservableProperty] private bool _showTrash = true;
    [ObservableProperty] private string? _shortcutsFolder;

    // Top Menu Bar
    [ObservableProperty] private bool _menuBar = true;
    [ObservableProperty] private MuelleHidingMode _menuBarHidingMode = MuelleHidingMode.Visible;
    [ObservableProperty] private bool _menuBarAllDisplays = true;
    [ObservableProperty] private bool _menuBarMusic = true;
    [ObservableProperty] private bool _aiUsage = true;
    [ObservableProperty] private bool _menuBarSystemMonitor;
    [ObservableProperty] private bool _menuBarNotifications;
    [ObservableProperty] private bool _accessoryBattery;
    [ObservableProperty] private MuelleIslandStyle _menuBarIslandStyle = MuelleIslandStyle.Notch;

    // Weather & Mascot
    [ObservableProperty] private bool _weather = true;
    [ObservableProperty] private MuelleWeatherUnit _weatherTemperatureUnit = MuelleWeatherUnit.Celsius;
    [ObservableProperty] private bool _mascot = true;
    [ObservableProperty] private MuelleMascotCharacter _mascotCharacter = MuelleMascotCharacter.Santa;
    [ObservableProperty] private bool _mascotAlwaysVisible = true;
    [ObservableProperty] private bool _mascotBreakReminder;

    public void Initialize(AppSettings settings)
    {
        _settings = settings;
        _suppressPush = true;

        EnableMuelleDock = settings.EnableMuelleDock;
        MuelleConfigPath = _service.ConfigService.ConfigPath;
        var liveStyle = _getLiveGlassStyle();
        ActiveGlassSummary = liveStyle.Name;
        _service.ConfigService.UpdateCustomGlassIfActive(liveStyle);

        LoadFromMuelleConfigInternal();
        _suppressPush = false;

        if (settings.EnableMuelleDock)
        {
            if (_service.StartDock(out string msg))
                _setStatus(msg, false);
        }

        RefreshRunningStatus();
    }

    public void RefreshGlassThemeSummary()
    {
        var style = _getLiveGlassStyle();
        ActiveGlassSummary = style.Name;

        _liveGlassSyncTimer ??= CreateLiveGlassSyncTimer();
        _liveGlassSyncTimer.Stop();
        _liveGlassSyncTimer.Start();
    }

    private DispatcherTimer CreateLiveGlassSyncTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var style = _getLiveGlassStyle();
            if (_service.ConfigService.UpdateCustomGlassIfActive(style))
            {
                MuelleDockService.NotifyConfigChanged();
            }
        };
        return timer;
    }

    public void RefreshRunningStatus()
    {
        bool running = _service.IsDockRunning;
        IsDockRunning = running;
        if (!_service.IsBundled)
            DockStatusLabel = "Muelle Binary Missing";
        else if (running)
            DockStatusLabel = "Running · Replacing Windows Taskbar";
        else
            DockStatusLabel = "Stopped · Default Windows Taskbar Active";
    }

    private void LoadFromMuelleConfigInternal()
    {
        var p = _service.ConfigService.LoadPreferences();
        Appearance = p.Appearance;
        SeparateMenuBarAppearance = p.SeparateMenuBarAppearance;
        MenuBarAppearance = p.MenuBarAppearance;

        DockPosition = p.DockPosition;
        IconSize = p.IconSize;
        Magnification = p.Magnification;
        MagnifiedSize = p.MagnifiedSize;
        DockDensity = p.DockDensity;
        DockEdgeGap = p.DockEdgeGap;

        DockHidingMode = p.DockHidingMode;
        DockAutoHideSpeed = p.DockAutoHideSpeed;
        Genie = p.Genie;
        GenieSpeed = p.GenieSpeed;
        ShowMinimized = p.ShowMinimized;
        ShowOtherWorkspaces = p.ShowOtherWorkspaces;
        BounceOnOpen = p.BounceOnOpen;
        ShowIndicators = p.ShowIndicators;
        ShowRecents = p.ShowRecents;
        JumpLists = p.JumpLists;

        ShowStart = p.ShowStart;
        PinExplorer = p.PinExplorer;
        ShowDownloads = p.ShowDownloads;
        ShowTrash = p.ShowTrash;
        ShortcutsFolder = p.ShortcutsFolder;

        MenuBar = p.MenuBar;
        MenuBarHidingMode = p.MenuBarHidingMode;
        MenuBarAllDisplays = p.MenuBarAllDisplays;
        MenuBarMusic = p.MenuBarMusic;
        AiUsage = p.AiUsage;
        MenuBarSystemMonitor = p.MenuBarSystemMonitor;
        MenuBarNotifications = p.MenuBarNotifications;
        AccessoryBattery = p.AccessoryBattery;
        MenuBarIslandStyle = p.MenuBarIslandStyle;

        Weather = p.Weather;
        WeatherTemperatureUnit = p.WeatherTemperatureUnit;
        Mascot = p.Mascot;
        MascotCharacter = p.MascotCharacter;
        MascotAlwaysVisible = p.MascotAlwaysVisible;
        MascotBreakReminder = p.MascotBreakReminder;
    }

    private MuellePreferences BuildPreferencesSnapshot() => new()
    {
        Appearance = Appearance,
        SeparateMenuBarAppearance = SeparateMenuBarAppearance,
        MenuBarAppearance = MenuBarAppearance,

        DockPosition = DockPosition,
        IconSize = IconSize,
        Magnification = Magnification,
        MagnifiedSize = Math.Max(IconSize, MagnifiedSize),
        DockDensity = DockDensity,
        DockEdgeGap = DockEdgeGap,

        DockHidingMode = DockHidingMode,
        DockAutoHideSpeed = DockAutoHideSpeed,
        Genie = Genie,
        GenieSpeed = GenieSpeed,
        ShowMinimized = ShowMinimized,
        ShowOtherWorkspaces = ShowOtherWorkspaces,
        BounceOnOpen = BounceOnOpen,
        ShowIndicators = ShowIndicators,
        ShowRecents = ShowRecents,
        JumpLists = JumpLists,

        ShowStart = ShowStart,
        PinExplorer = PinExplorer,
        ShowDownloads = ShowDownloads,
        ShowTrash = ShowTrash,
        ShortcutsFolder = ShortcutsFolder,

        MenuBar = MenuBar,
        MenuBarHidingMode = MenuBarHidingMode,
        MenuBarAllDisplays = MenuBarAllDisplays,
        MenuBarMusic = MenuBarMusic,
        AiUsage = AiUsage,
        MenuBarSystemMonitor = MenuBarSystemMonitor,
        MenuBarNotifications = MenuBarNotifications,
        AccessoryBattery = AccessoryBattery,
        MenuBarIslandStyle = MenuBarIslandStyle,

        Weather = Weather,
        WeatherTemperatureUnit = WeatherTemperatureUnit,
        Mascot = Mascot,
        MascotCharacter = MascotCharacter,
        MascotAlwaysVisible = MascotAlwaysVisible,
        MascotBreakReminder = MascotBreakReminder,
        CustomGlass = (Appearance == MuelleAppearance.DuoWall ||
                       (SeparateMenuBarAppearance && MenuBarAppearance == MuelleAppearance.DuoWall))
            ? MuelleConfigService.BuildCustomGlassTheme(_getLiveGlassStyle())
            : null
    };

    [RelayCommand]
    private void ReloadConfigFromDisk()
    {
        _suppressPush = true;
        LoadFromMuelleConfigInternal();
        _suppressPush = false;
        RefreshRunningStatus();
        _setStatus("Reloaded live preferences from Muelle config.json.", false);
    }

    [RelayCommand]
    private void OpenMuelleSettingsStudio()
    {
        if (_service.OpenMuelleSettings(out string msg))
        {
            _setStatus(msg, false);
            RefreshRunningStatus();
        }
        else
        {
            _setStatus(msg, true);
        }
    }

    [RelayCommand]
    private void RestartDock()
    {
        _suppressPush = true;
        EnableMuelleDock = true;
        _suppressPush = false;
        _settings.EnableMuelleDock = true;
        _db.SaveSettings(_settings);

        bool ok = _service.RestartDock(out string msg);
        RefreshRunningStatus();
        _setStatus(msg, !ok);
    }

    [RelayCommand]
    private void RestoreDefaultTaskbar()
    {
        _suppressPush = true;
        EnableMuelleDock = false;
        _suppressPush = false;

        _settings.EnableMuelleDock = false;
        _db.SaveSettings(_settings);

        bool ok = _service.StopDockAndRestoreTaskbar(out string msg);
        RefreshRunningStatus();
        _setStatus(msg, !ok);
    }

    [RelayCommand]
    private void SyncGlassThemeFromWidgetStudio()
    {
        var style = _getLiveGlassStyle();
        ActiveGlassSummary = style.Name;
        _suppressPush = true;
        Appearance = MuelleAppearance.DuoWall;
        SeparateMenuBarAppearance = false;
        _suppressPush = false;
        _service.ConfigService.ApplyDuoWallGlobalTheme(style, syncMenuBar: true);
        MuelleDockService.NotifyConfigChanged();
        RefreshRunningStatus();
        _setStatus($"Applied exact DuoWall Global Glass Theme ('{style.Name}') to Muelle Dock & Menu Bar.", false);
    }

    [RelayCommand]
    private void OpenMuelleGitHub()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "https://github.com/crafter-station/Muelle",
                UseShellExecute = true
            });
        }
        catch { }
    }

    partial void OnEnableMuelleDockChanged(bool value)
    {
        if (_suppressPush) return;

        _settings.EnableMuelleDock = value;
        _db.SaveSettings(_settings);

        if (value)
        {
            PushMuelleConfig();
            bool ok = _service.StartDock(out string msg);
            RefreshRunningStatus();
            _setStatus(msg, !ok);
            if (!ok)
            {
                _suppressPush = true;
                EnableMuelleDock = false;
                _suppressPush = false;
                _settings.EnableMuelleDock = false;
                _db.SaveSettings(_settings);
            }
        }
        else
        {
            bool ok = _service.StopDockAndRestoreTaskbar(out string msg);
            RefreshRunningStatus();
            _setStatus(msg, !ok);
        }
    }

    partial void OnAppearanceChanged(MuelleAppearance value) => PushMuelleConfig();
    partial void OnSeparateMenuBarAppearanceChanged(bool value) => PushMuelleConfig();
    partial void OnMenuBarAppearanceChanged(MuelleAppearance value) => PushMuelleConfig();

    partial void OnDockPositionChanged(MuelleDockPosition value) => PushMuelleConfig();
    partial void OnIconSizeChanged(int value)
    {
        if (!_suppressPush && MagnifiedSize < value)
            MagnifiedSize = value;
        PushMuelleConfig();
    }
    partial void OnMagnificationChanged(bool value) => PushMuelleConfig();
    partial void OnMagnifiedSizeChanged(int value) => PushMuelleConfig();
    partial void OnDockDensityChanged(MuelleDockDensity value) => PushMuelleConfig();
    partial void OnDockEdgeGapChanged(int value) => PushMuelleConfig();

    partial void OnDockHidingModeChanged(MuelleHidingMode value) => PushMuelleConfig();
    partial void OnDockAutoHideSpeedChanged(MuelleAutoHideSpeed value) => PushMuelleConfig();
    partial void OnGenieChanged(bool value) => PushMuelleConfig();
    partial void OnGenieSpeedChanged(MuelleGenieSpeed value) => PushMuelleConfig();
    partial void OnShowMinimizedChanged(bool value) => PushMuelleConfig();
    partial void OnShowOtherWorkspacesChanged(bool value) => PushMuelleConfig();
    partial void OnBounceOnOpenChanged(bool value) => PushMuelleConfig();
    partial void OnShowIndicatorsChanged(bool value) => PushMuelleConfig();
    partial void OnShowRecentsChanged(bool value) => PushMuelleConfig();
    partial void OnJumpListsChanged(bool value) => PushMuelleConfig();

    partial void OnShowStartChanged(bool value) => PushMuelleConfig();
    partial void OnPinExplorerChanged(bool value) => PushMuelleConfig();
    partial void OnShowDownloadsChanged(bool value) => PushMuelleConfig();
    partial void OnShowTrashChanged(bool value) => PushMuelleConfig();

    partial void OnMenuBarChanged(bool value) => PushMuelleConfig();
    partial void OnMenuBarHidingModeChanged(MuelleHidingMode value) => PushMuelleConfig();
    partial void OnMenuBarAllDisplaysChanged(bool value) => PushMuelleConfig();
    partial void OnMenuBarMusicChanged(bool value) => PushMuelleConfig();
    partial void OnAiUsageChanged(bool value) => PushMuelleConfig();
    partial void OnMenuBarSystemMonitorChanged(bool value) => PushMuelleConfig();
    partial void OnMenuBarNotificationsChanged(bool value) => PushMuelleConfig();
    partial void OnAccessoryBatteryChanged(bool value) => PushMuelleConfig();
    partial void OnMenuBarIslandStyleChanged(MuelleIslandStyle value) => PushMuelleConfig();

    partial void OnWeatherChanged(bool value) => PushMuelleConfig();
    partial void OnWeatherTemperatureUnitChanged(MuelleWeatherUnit value) => PushMuelleConfig();
    partial void OnMascotChanged(bool value) => PushMuelleConfig();
    partial void OnMascotCharacterChanged(MuelleMascotCharacter value) => PushMuelleConfig(previewMascot: true);
    partial void OnMascotAlwaysVisibleChanged(bool value) => PushMuelleConfig();
    partial void OnMascotBreakReminderChanged(bool value) => PushMuelleConfig();

    private void PushMuelleConfig(bool previewMascot = false)
    {
        if (_suppressPush) return;

        var prefs = BuildPreferencesSnapshot();
        _service.SaveAndNotify(prefs, previewMascot);
        RefreshRunningStatus();
    }
}
