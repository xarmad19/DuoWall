using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using DuoWall.Core.Theming;

namespace DuoWall.Core.Services;

public enum MuelleAppearance
{
    Auto,
    Light,
    Dark,
    Frosted,
    Clear,
    LiquidGlass
}

public enum MuelleDockPosition
{
    Bottom,
    Left,
    Right
}

public enum MuelleDockDensity
{
    Compact,
    Normal,
    Spacious
}

public enum MuelleHidingMode
{
    Visible,
    Automatic,
    Intelligent
}

public enum MuelleAutoHideSpeed
{
    Smooth,
    Normal,
    Fast
}

public enum MuelleGenieSpeed
{
    Normal,
    Fast,
    Faster
}

public enum MuelleIslandStyle
{
    Notch,
    Bubble
}

public enum MuelleMascotCharacter
{
    Santa,
    Crab,
    Cat,
    Fox,
    Capybara,
    Mochi,
    Girl
}

public enum MuelleWeatherUnit
{
    Celsius,
    Fahrenheit
}

/// <summary>
/// Typed projection of Muelle's `%APPDATA%\Muelle\config.json` preferences.
/// Dock-owned fields (`pinned`, `groups`, `recent`, `taskbarPins`, `version`) and cached
/// weather locations are preserved untouched during atomic updates.
/// </summary>
public sealed class MuellePreferences
{
    public MuelleAppearance Appearance { get; set; } = MuelleAppearance.Auto;
    public bool SeparateMenuBarAppearance { get; set; }
    public MuelleAppearance MenuBarAppearance { get; set; } = MuelleAppearance.Auto;

    public MuelleDockPosition DockPosition { get; set; } = MuelleDockPosition.Bottom;
    public int IconSize { get; set; } = 48;
    public bool Magnification { get; set; } = true;
    public int MagnifiedSize { get; set; } = 77;
    public MuelleDockDensity DockDensity { get; set; } = MuelleDockDensity.Normal;
    public int DockEdgeGap { get; set; } = 8;

    public MuelleHidingMode DockHidingMode { get; set; } = MuelleHidingMode.Intelligent;
    public MuelleAutoHideSpeed DockAutoHideSpeed { get; set; } = MuelleAutoHideSpeed.Fast;
    public bool Genie { get; set; } = true;
    public MuelleGenieSpeed GenieSpeed { get; set; } = MuelleGenieSpeed.Fast;
    public bool ShowMinimized { get; set; }
    public bool ShowOtherWorkspaces { get; set; }
    public bool BounceOnOpen { get; set; } = true;
    public bool ShowIndicators { get; set; } = true;
    public bool ShowRecents { get; set; } = true;
    public bool JumpLists { get; set; } = true;

    public bool ShowStart { get; set; } = true;
    public bool PinExplorer { get; set; } = true;
    public bool ShowDownloads { get; set; } = true;
    public bool ShowTrash { get; set; } = true;
    public string? ShortcutsFolder { get; set; }

    public bool MenuBar { get; set; } = true;
    public MuelleHidingMode MenuBarHidingMode { get; set; } = MuelleHidingMode.Visible;
    public bool MenuBarAllDisplays { get; set; } = true;
    public bool MenuBarMusic { get; set; } = true;
    public bool AiUsage { get; set; } = true;
    public bool MenuBarSystemMonitor { get; set; }
    public bool MenuBarNotifications { get; set; }
    public bool AccessoryBattery { get; set; }
    public MuelleIslandStyle MenuBarIslandStyle { get; set; } = MuelleIslandStyle.Notch;

    public bool Weather { get; set; } = true;
    public MuelleWeatherUnit WeatherTemperatureUnit { get; set; } = MuelleWeatherUnit.Celsius;

    public bool Mascot { get; set; } = true;
    public MuelleMascotCharacter MascotCharacter { get; set; } = MuelleMascotCharacter.Santa;
    public bool MascotAlwaysVisible { get; set; } = true;
    public bool MascotBreakReminder { get; set; }
}

/// <summary>
/// Reads and safely updates Muelle's persistent configuration at `%APPDATA%\Muelle\config.json`
/// while preserving pinned apps, groups, recents, and unknown future fields.
/// </summary>
public sealed class MuelleConfigService
{
    private static readonly JsonSerializerOptions WriteOpts = new()
    {
        WriteIndented = true
    };

    private readonly string _configPath;

    public MuelleConfigService(string? configPath = null)
    {
        _configPath = string.IsNullOrWhiteSpace(configPath)
            ? GetDefaultConfigPath()
            : configPath;
    }

    public string ConfigPath => _configPath;

    public static string GetDefaultConfigPath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Muelle",
            "config.json");

    /// <summary>
    /// Seeds `%APPDATA%\Muelle\config.json` with safe defaults on first DuoWall launch
    /// (disabling Muelle's standalone self-updater so it doesn't overwrite DuoWall's bundled copy)
    /// without altering existing user configs.
    /// </summary>
    public void EnsureInitializedForDuoWall()
    {
        if (File.Exists(_configPath))
            return;

        string? dir = Path.GetDirectoryName(_configPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        var prefs = new MuellePreferences();
        var root = BuildDefaultJsonObject(prefs);
        root["checkUpdates"] = false;
        root["autoUpdate"] = false;
        WriteAtomic(root);
    }

    public MuellePreferences LoadPreferences()
    {
        var prefs = new MuellePreferences();
        if (!File.Exists(_configPath))
            return prefs;

        try
        {
            string raw = File.ReadAllText(_configPath);
            if (JsonNode.Parse(raw) is not JsonObject obj)
                return prefs;

            prefs.Appearance = ParseAppearance(GetString(obj, "appearance"), MuelleAppearance.Auto);
            string? mbApp = GetString(obj, "menuBarAppearance");
            prefs.SeparateMenuBarAppearance = mbApp != null;
            prefs.MenuBarAppearance = mbApp != null
                ? ParseAppearance(mbApp, prefs.Appearance)
                : prefs.Appearance;

            prefs.DockPosition = ParseEnum(GetString(obj, "dockPosition"), MuelleDockPosition.Bottom);
            prefs.IconSize = Math.Clamp(GetInt(obj, "iconSize", 48), 24, 96);
            prefs.Magnification = GetBool(obj, "magnification", true);
            prefs.MagnifiedSize = Math.Clamp(GetInt(obj, "magnifiedSize", 77), prefs.IconSize, 160);
            prefs.DockDensity = ParseEnum(GetString(obj, "dockDensity"), MuelleDockDensity.Normal);
            prefs.DockEdgeGap = Math.Clamp(GetInt(obj, "dockEdgeGap", 8), 0, 32);

            bool autoHide = GetBool(obj, "autoHide", false);
            bool smartHide = GetBool(obj, "smartHide", true);
            prefs.DockHidingMode = autoHide
                ? MuelleHidingMode.Automatic
                : smartHide
                    ? MuelleHidingMode.Intelligent
                    : MuelleHidingMode.Visible;
            prefs.DockAutoHideSpeed = ParseEnum(GetString(obj, "dockAutoHideSpeed"), MuelleAutoHideSpeed.Fast);

            prefs.Genie = GetBool(obj, "genie", true);
            prefs.GenieSpeed = ParseEnum(GetString(obj, "genieSpeed"), MuelleGenieSpeed.Fast);
            prefs.ShowMinimized = GetBool(obj, "showMinimized", false);
            prefs.ShowOtherWorkspaces = GetBool(obj, "showOtherWorkspaces", false);
            prefs.BounceOnOpen = GetBool(obj, "bounceOnOpen", true);
            prefs.ShowIndicators = GetBool(obj, "showIndicators", true);
            prefs.ShowRecents = GetBool(obj, "showRecents", true);
            prefs.JumpLists = GetBool(obj, "jumpLists", true);

            prefs.ShowStart = GetBool(obj, "showStart", true);
            prefs.PinExplorer = GetBool(obj, "pinExplorer", true);
            prefs.ShowDownloads = GetBool(obj, "showDownloads", true);
            prefs.ShowTrash = GetBool(obj, "showTrash", true);
            prefs.ShortcutsFolder = GetString(obj, "shortcutsFolder");

            prefs.MenuBar = GetBool(obj, "menuBar", true);
            bool mbAutoHide = GetBool(obj, "menuBarAutoHide", false);
            bool mbSmartHide = GetBool(obj, "menuBarSmartHide", false);
            prefs.MenuBarHidingMode = mbAutoHide
                ? MuelleHidingMode.Automatic
                : mbSmartHide
                    ? MuelleHidingMode.Intelligent
                    : MuelleHidingMode.Visible;
            prefs.MenuBarAllDisplays = GetBool(obj, "menuBarAllDisplays", true);
            prefs.MenuBarMusic = GetBool(obj, "menuBarMusic", true);
            prefs.AiUsage = GetBool(obj, "aiUsage", true);
            prefs.MenuBarSystemMonitor = GetBool(obj, "menuBarSystemMonitor", false);
            prefs.MenuBarNotifications = GetBool(obj, "menuBarNotifications", false);
            prefs.AccessoryBattery = GetBool(obj, "accessoryBattery", false);
            prefs.MenuBarIslandStyle = ParseEnum(GetString(obj, "menuBarIslandStyle"), MuelleIslandStyle.Notch);

            prefs.Weather = GetBool(obj, "weather", true);
            prefs.WeatherTemperatureUnit = ParseEnum(GetString(obj, "weatherTemperatureUnit"), MuelleWeatherUnit.Celsius);

            prefs.Mascot = GetBool(obj, "mascot", true);
            prefs.MascotCharacter = ParseEnum(GetString(obj, "mascotCharacter"), MuelleMascotCharacter.Santa);
            prefs.MascotAlwaysVisible = GetBool(obj, "mascotAlwaysVisible", true);
            prefs.MascotBreakReminder = GetBool(obj, "mascotBreakReminder", false);
        }
        catch
        {
            // Keep safe defaults if config.json is temporarily locked or malformed
        }

        return prefs;
    }

    public void SavePreferences(MuellePreferences prefs)
    {
        string? dir = Path.GetDirectoryName(_configPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        JsonObject root;
        if (File.Exists(_configPath))
        {
            try
            {
                root = JsonNode.Parse(File.ReadAllText(_configPath)) as JsonObject
                    ?? BuildDefaultJsonObject(prefs);
            }
            catch
            {
                root = BuildDefaultJsonObject(prefs);
            }
        }
        else
        {
            root = BuildDefaultJsonObject(prefs);
            root["checkUpdates"] = false;
            root["autoUpdate"] = false;
        }

        int clampedIconSize = Math.Clamp(prefs.IconSize, 24, 96);
        int clampedMagnified = Math.Clamp(prefs.MagnifiedSize, clampedIconSize, 160);

        root["appearance"] = FormatAppearance(prefs.Appearance);
        root["menuBarAppearance"] = prefs.SeparateMenuBarAppearance
            ? FormatAppearance(prefs.MenuBarAppearance)
            : null;

        root["dockPosition"] = prefs.DockPosition.ToString().ToLowerInvariant();
        root["iconSize"] = clampedIconSize;
        root["magnification"] = prefs.Magnification;
        root["magnifiedSize"] = clampedMagnified;
        root["dockDensity"] = prefs.DockDensity.ToString().ToLowerInvariant();
        root["dockEdgeGap"] = Math.Clamp(prefs.DockEdgeGap, 0, 32);

        root["autoHide"] = prefs.DockHidingMode == MuelleHidingMode.Automatic;
        root["smartHide"] = prefs.DockHidingMode == MuelleHidingMode.Intelligent;
        root["dockAutoHideSpeed"] = prefs.DockAutoHideSpeed.ToString().ToLowerInvariant();

        root["genie"] = prefs.Genie;
        root["genieSpeed"] = prefs.GenieSpeed.ToString().ToLowerInvariant();
        root["showMinimized"] = prefs.ShowMinimized;
        root["showOtherWorkspaces"] = prefs.ShowOtherWorkspaces;
        root["bounceOnOpen"] = prefs.BounceOnOpen;
        root["showIndicators"] = prefs.ShowIndicators;
        root["showRecents"] = prefs.ShowRecents;
        root["jumpLists"] = prefs.JumpLists;

        root["showStart"] = prefs.ShowStart;
        root["pinExplorer"] = prefs.PinExplorer;
        root["showDownloads"] = prefs.ShowDownloads;
        root["showTrash"] = prefs.ShowTrash;
        if (!string.IsNullOrWhiteSpace(prefs.ShortcutsFolder))
            root["shortcutsFolder"] = prefs.ShortcutsFolder.Trim();
        else
            root["shortcutsFolder"] = null;

        root["menuBar"] = prefs.MenuBar;
        root["menuBarAutoHide"] = prefs.MenuBarHidingMode == MuelleHidingMode.Automatic;
        root["menuBarSmartHide"] = prefs.MenuBarHidingMode == MuelleHidingMode.Intelligent;
        root["menuBarAllDisplays"] = prefs.MenuBarAllDisplays;
        root["menuBarMusic"] = prefs.MenuBarMusic;
        root["aiUsage"] = prefs.AiUsage;
        root["menuBarSystemMonitor"] = prefs.MenuBarSystemMonitor;
        root["menuBarNotifications"] = prefs.MenuBarNotifications;
        root["accessoryBattery"] = prefs.AccessoryBattery;
        root["menuBarIslandStyle"] = prefs.MenuBarIslandStyle.ToString().ToLowerInvariant();

        root["weather"] = prefs.Weather;
        root["weatherTemperatureUnit"] = prefs.WeatherTemperatureUnit.ToString().ToLowerInvariant();

        root["mascot"] = prefs.Mascot;
        root["mascotCharacter"] = prefs.MascotCharacter.ToString().ToLowerInvariant();
        root["mascotAlwaysVisible"] = prefs.MascotAlwaysVisible;
        root["mascotBreakReminder"] = prefs.MascotBreakReminder;

        WriteAtomic(root);
    }

    /// <summary>
    /// Maps a DuoWall universal Glassmorphism theme onto the closest Muelle appearance preset.
    /// </summary>
    public static MuelleAppearance MapGlassStyleToMuelleAppearance(GlassmorphismStyle style)
    {
        if (style.SurfaceTheme == WidgetSurfaceTheme.TransparentMinimal)
            return MuelleAppearance.Clear;

        return style.AppearanceVariant switch
        {
            GlassAppearanceVariant.Aurora => MuelleAppearance.LiquidGlass,
            GlassAppearanceVariant.Crystal => MuelleAppearance.Clear,
            GlassAppearanceVariant.Minimal => MuelleAppearance.Clear,
            GlassAppearanceVariant.Dark or GlassAppearanceVariant.Midnight or GlassAppearanceVariant.Neon => MuelleAppearance.Dark,
            GlassAppearanceVariant.Light => MuelleAppearance.Light,
            _ => MuelleAppearance.Frosted
        };
    }

    private static JsonObject BuildDefaultJsonObject(MuellePreferences prefs) => new()
    {
        ["version"] = 1,
        ["pinned"] = new JsonArray(),
        ["groups"] = new JsonArray(),
        ["recent"] = new JsonArray(),
        ["appearance"] = FormatAppearance(prefs.Appearance),
        ["menuBarAppearance"] = prefs.SeparateMenuBarAppearance ? FormatAppearance(prefs.MenuBarAppearance) : null,
        ["dockPosition"] = prefs.DockPosition.ToString().ToLowerInvariant(),
        ["iconSize"] = prefs.IconSize,
        ["magnification"] = prefs.Magnification,
        ["magnifiedSize"] = prefs.MagnifiedSize,
        ["dockDensity"] = prefs.DockDensity.ToString().ToLowerInvariant(),
        ["dockEdgeGap"] = prefs.DockEdgeGap,
        ["autoHide"] = prefs.DockHidingMode == MuelleHidingMode.Automatic,
        ["smartHide"] = prefs.DockHidingMode == MuelleHidingMode.Intelligent,
        ["dockAutoHideSpeed"] = prefs.DockAutoHideSpeed.ToString().ToLowerInvariant(),
        ["genie"] = prefs.Genie,
        ["genieSpeed"] = prefs.GenieSpeed.ToString().ToLowerInvariant(),
        ["showMinimized"] = prefs.ShowMinimized,
        ["showOtherWorkspaces"] = prefs.ShowOtherWorkspaces,
        ["bounceOnOpen"] = prefs.BounceOnOpen,
        ["showIndicators"] = prefs.ShowIndicators,
        ["showRecents"] = prefs.ShowRecents,
        ["jumpLists"] = prefs.JumpLists,
        ["showStart"] = prefs.ShowStart,
        ["pinExplorer"] = prefs.PinExplorer,
        ["showDownloads"] = prefs.ShowDownloads,
        ["showTrash"] = prefs.ShowTrash,
        ["menuBar"] = prefs.MenuBar,
        ["menuBarAutoHide"] = prefs.MenuBarHidingMode == MuelleHidingMode.Automatic,
        ["menuBarSmartHide"] = prefs.MenuBarHidingMode == MuelleHidingMode.Intelligent,
        ["menuBarAllDisplays"] = prefs.MenuBarAllDisplays,
        ["menuBarMusic"] = prefs.MenuBarMusic,
        ["aiUsage"] = prefs.AiUsage,
        ["menuBarSystemMonitor"] = prefs.MenuBarSystemMonitor,
        ["menuBarNotifications"] = prefs.MenuBarNotifications,
        ["accessoryBattery"] = prefs.AccessoryBattery,
        ["menuBarIslandStyle"] = prefs.MenuBarIslandStyle.ToString().ToLowerInvariant(),
        ["weather"] = prefs.Weather,
        ["weatherTemperatureUnit"] = prefs.WeatherTemperatureUnit.ToString().ToLowerInvariant(),
        ["mascot"] = prefs.Mascot,
        ["mascotCharacter"] = prefs.MascotCharacter.ToString().ToLowerInvariant(),
        ["mascotAlwaysVisible"] = prefs.MascotAlwaysVisible,
        ["mascotBreakReminder"] = prefs.MascotBreakReminder
    };

    private void WriteAtomic(JsonObject root)
    {
        string tempPath = _configPath + ".tmp";
        string json = root.ToJsonString(WriteOpts);
        File.WriteAllText(tempPath, json);

        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                File.Move(tempPath, _configPath, overwrite: true);
                return;
            }
            catch (IOException) when (attempt < 4)
            {
                Thread.Sleep(20);
            }
            catch (UnauthorizedAccessException) when (attempt < 4)
            {
                Thread.Sleep(20);
            }
        }
    }

    private static string FormatAppearance(MuelleAppearance value) => value switch
    {
        MuelleAppearance.LiquidGlass => "liquidGlass",
        _ => value.ToString().ToLowerInvariant()
    };

    private static MuelleAppearance ParseAppearance(string? raw, MuelleAppearance fallback)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        string normalized = raw.Trim();
        if (normalized.Equals("liquidGlass", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("aurora", StringComparison.OrdinalIgnoreCase))
            return MuelleAppearance.LiquidGlass;
        return Enum.TryParse<MuelleAppearance>(normalized, ignoreCase: true, out var parsed)
            ? parsed
            : fallback;
    }

    private static TEnum ParseEnum<TEnum>(string? raw, TEnum fallback) where TEnum : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        return Enum.TryParse<TEnum>(raw.Trim(), ignoreCase: true, out var parsed)
            ? parsed
            : fallback;
    }

    private static string? GetString(JsonObject obj, string key)
    {
        if (!obj.TryGetPropertyValue(key, out var node) || node == null) return null;
        try { return node.GetValue<string>(); } catch { return null; }
    }

    private static bool GetBool(JsonObject obj, string key, bool fallback)
    {
        if (!obj.TryGetPropertyValue(key, out var node) || node == null) return fallback;
        try { return node.GetValue<bool>(); } catch { return fallback; }
    }

    private static int GetInt(JsonObject obj, string key, int fallback)
    {
        if (!obj.TryGetPropertyValue(key, out var node) || node == null) return fallback;
        try { return node.GetValue<int>(); } catch { return fallback; }
    }
}
