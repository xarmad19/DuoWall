using System.Text.Json;
using DuoWall.Core.Engine;
using DuoWall.Core.Gallery;
using DuoWall.Core.Models;
using DuoWall.Core.Packages;
using DuoWall.Core.Services;
using DuoWall.Core.Storage;
using DuoWall.Core.Theming;
using DuoWall.Core.Widgets;
using Xunit;

namespace DuoWall.Tests;

public sealed class V22FeatureTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"duowall_v22_test_{Guid.NewGuid():N}");

    public V22FeatureTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void CalendarHolidayHelper_BuildsMondayFirstGrid_WithWeekendsAndPublicHolidaysHighlighted()
    {
        var cells = CalendarHolidayHelper.BuildMondayFirstMonthGrid(2026, 12, new DateTime(2026, 12, 11));
        Assert.Equal(42, cells.Count);
        Assert.Equal(DayOfWeek.Monday, cells[0].Date.DayOfWeek);

        var dec25 = cells.Single(c => c.Date == new DateTime(2026, 12, 25));
        Assert.True(dec25.IsCurrentMonth);
        Assert.False(string.IsNullOrWhiteSpace(dec25.HolidayName));

        var sat = cells.First(c => c.Date.DayOfWeek == DayOfWeek.Saturday);
        var sun = cells.First(c => c.Date.DayOfWeek == DayOfWeek.Sunday);
        Assert.True(sat.IsWeekend);
        Assert.True(sun.IsWeekend);
    }

    [Fact]
    public void Database_RoundTripsCalendarEventsRemindersAndNotes()
    {
        var db = new DuoWallDatabase(Path.Combine(_tempDir, "cal.db"));
        var ev = new CalendarAgendaEntry
        {
            DateIso = "2026-11-15",
            Kind = CalendarAgendaEntryKind.Reminder,
            Title = "Team Sync Alarm",
            Notes = "Bring Q4 metrics",
            StartTimeText = "14:30",
            DurationMinutes = 45,
            PlayAlarmSound = true
        };
        db.UpsertCalendarEntry(ev);

        var loaded = db.LoadCalendarEntries();
        Assert.Single(loaded);
        Assert.Equal(CalendarAgendaEntryKind.Reminder, loaded[0].Kind);
        Assert.Equal("14:30", loaded[0].StartTimeText);
        Assert.Equal(45, loaded[0].DurationMinutes);
        Assert.True(loaded[0].PlayAlarmSound);

        db.DeleteCalendarEntry(ev.Id);
        Assert.Empty(db.LoadCalendarEntries());
    }

    [Fact]
    public void ShortcutDockConfigHelper_RoundTripsShortcutsAndRespectsExplicitEmptyDeletion()
    {
        var unconfiguredCfg = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Assert.NotEmpty(ShortcutDockConfigHelper.ParseItems(unconfiguredCfg));

        var cfg = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<ShortcutDockItem>
        {
            new() { Label = "Projects Folder", TargetPathOrUrl = @"C:\Projects", IconMode = "Auto", Initials = "PF" },
            new() { Label = "GitHub", TargetPathOrUrl = "https://github.com", IconMode = "CustomIcon", Initials = "GH", CustomIconPath = @"C:\icons\gh.png", CustomColorHex = "#FF6366F1" }
        };

        ShortcutDockConfigHelper.SaveItems(cfg, list);
        var parsed = ShortcutDockConfigHelper.ParseItems(cfg);

        Assert.Equal(2, parsed.Count);
        Assert.Equal("Projects Folder", parsed[0].Label);
        Assert.Equal(@"C:\icons\gh.png", parsed[1].CustomIconPath);

        // Saving empty list after user deletes all icons MUST stay empty (not restore starter defaults)
        ShortcutDockConfigHelper.SaveItems(cfg, Array.Empty<ShortcutDockItem>());
        var afterClear = ShortcutDockConfigHelper.ParseItems(cfg);
        Assert.Empty(afterClear);
    }

    [Fact]
    public void YouTubeSanitizeName_StripsHashTagsAndEmojisForSafePaths()
    {
        string raw = "Samurai Warrior 4K Wallpaper⚔️ For PC #samurai #livewallpaper";
        string clean = YouTubeWallpaperService.SanitizeName(raw);

        Assert.DoesNotContain("#", clean);
        Assert.Contains("Samurai Warrior 4K Wallpaper", clean);
    }

    [Fact]
    public void CustomWebsiteGalleryProvider_ExtractsValidImagesAndSkipsFavicons()
    {
        var html = """
            <html><body>
                <img src="/favicon.ico" />
                <img src="/logo.svg" />
                <a href="/wallpapers/cyber-32-9.jpg">Cyber Horizon</a>
                <img data-src="https://cdn.example.com/dual/space.webp" alt="Deep Space 32:9" />
            </body></html>
            """;

        var items = CustomWebsiteGalleryProvider.ExtractWallpapersFromHtml(html, new Uri("https://example.com/gallery/"));
        Assert.Equal(2, items.Count);
        Assert.Contains(items, i => i.HighResUrl == "https://example.com/wallpapers/cyber-32-9.jpg" && i.Title == "Cyber Horizon");
        Assert.Contains(items, i => i.HighResUrl == "https://cdn.example.com/dual/space.webp" && i.Title == "Deep Space 32:9");
    }

    [Fact]
    public async Task MarketplaceAndBuiltInPresets_ExcludeRemovedWidgets_AndIncludeUpdatedClockAndShortcuts()
    {
        var catalog = await new LocalWidgetMarketplaceProvider().GetCatalogAsync();
        Assert.DoesNotContain(catalog, c => c.Manifest.WidgetKind == WidgetKind.AmbientGeometry);
        Assert.DoesNotContain(catalog, c => c.Manifest.WidgetKind == WidgetKind.PanoramicVideo);
        Assert.Contains(catalog, c => c.Manifest.Id == "rainmeter.mond-clock" && c.Manifest.Name == "Typographic Clock");
        Assert.Contains(catalog, c => c.Manifest.WidgetKind == WidgetKind.ShortcutBar);

        var profiles = BuiltInProfilePresets.CreateDefaultProfiles();
        Assert.All(profiles, p => Assert.DoesNotContain(p.Widgets, w => w.Kind == WidgetKind.AmbientGeometry));
        Assert.All(profiles, p => Assert.DoesNotContain(p.Widgets, w => w.Kind == WidgetKind.PanoramicVideo));
    }

    [Fact]
    public void LayoutPresetBackup_RoundTripsPlacementAndWidgets()
    {
        var backup = new DuoWallLayoutPresetBackup
        {
            PresetName = "Studio Backup",
            WallpaperFilePath = @"C:\wall.jpg",
            WidgetAccentColorHex = "#FFEC4899",
            Placement = new PlacementSettings { Mode = WallpaperPlacementMode.Fill, FlipHorizontal = true, BackgroundColorHex = "#1E293B" },
            Widgets = new List<WidgetInstance>
            {
                new() { Kind = WidgetKind.CalendarAgenda, Title = "Cal", X = 120, Y = 80, Width = 340, Height = 330 }
            }
        };

        string json = JsonSerializer.Serialize(backup);
        var restored = JsonSerializer.Deserialize<DuoWallLayoutPresetBackup>(json);
        Assert.NotNull(restored);
        Assert.True(restored!.Placement.FlipHorizontal);
        Assert.Equal("#FFEC4899", restored.WidgetAccentColorHex);
        Assert.Single(restored.Widgets);
        Assert.Equal(WidgetKind.CalendarAgenda, restored.Widgets[0].Kind);
    }

    [Fact]
    public void ResolveBestPreviewSource_PrefersHighResPreviewOverCachedGridThumbnail()
    {
        string thumbFile = Path.Combine(_tempDir, "thumb_400.jpg");
        string origFile = Path.Combine(_tempDir, "orig_5120.jpg");
        File.WriteAllBytes(thumbFile, new byte[] { 1, 2, 3 });

        var onlineItem = new WallpaperItem
        {
            PreviewUrl = "https://ultrawidewallpapers.net/resizecache.php?image=shot.jpg&width=1700",
            ThumbnailUrl = "https://ultrawidewallpapers.net/resizecachethumbs.php?image=shot.jpg&width=400",
            LocalThumbnailPath = thumbFile
        };
        Assert.Equal(onlineItem.PreviewUrl, WallpaperItem.ResolveBestPreviewSource(onlineItem));

        File.WriteAllBytes(origFile, new byte[] { 4, 5, 6 });
        onlineItem.LocalOriginalPath = origFile;
        Assert.Equal(origFile, WallpaperItem.ResolveBestPreviewSource(onlineItem));

        // Video local file must still resolve its still preview instead of the .mp4 path
        string videoFile = Path.Combine(_tempDir, "live.mp4");
        File.WriteAllBytes(videoFile, new byte[] { 7, 8 });
        var videoItem = new WallpaperItem
        {
            LocalOriginalPath = videoFile,
            LocalThumbnailPath = thumbFile
        };
        Assert.Equal(thumbFile, WallpaperItem.ResolveBestPreviewSource(videoItem));
    }

    [Fact]
    public void MuelleConfigService_PreservesDockOwnedRosterAndUnknownFields()
    {
        string cfgPath = Path.Combine(_tempDir, "muelle", "config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(cfgPath)!);
        File.WriteAllText(cfgPath, """
        {
          "version": 1,
          "pinned": ["C:\\Windows\\explorer.exe", "msedge.exe"],
          "groups": [{ "id": "group-1", "apps": ["code.exe"] }],
          "recent": ["notepad.exe"],
          "customFutureFlag": "preserve-me",
          "iconSize": 52,
          "dockPosition": "left"
        }
        """);

        var svc = new MuelleConfigService(cfgPath);
        var loaded = svc.LoadPreferences();
        Assert.Equal(52, loaded.IconSize);
        Assert.Equal(MuelleDockPosition.Left, loaded.DockPosition);

        loaded.IconSize = 60;
        loaded.MagnifiedSize = 92;
        loaded.Appearance = MuelleAppearance.LiquidGlass;
        loaded.DockHidingMode = MuelleHidingMode.Automatic;
        loaded.GenieSpeed = MuelleGenieSpeed.Faster;
        svc.SavePreferences(loaded);

        string updatedRaw = File.ReadAllText(cfgPath);
        Assert.Contains("\"customFutureFlag\": \"preserve-me\"", updatedRaw);
        Assert.Contains("\"msedge.exe\"", updatedRaw);
        Assert.Contains("\"group-1\"", updatedRaw);
        Assert.Contains("\"appearance\": \"liquidGlass\"", updatedRaw);
        Assert.Contains("\"autoHide\": true", updatedRaw);
        Assert.Contains("\"smartHide\": false", updatedRaw);
        Assert.Contains("\"genieSpeed\": \"faster\"", updatedRaw);
    }

    [Fact]
    public void MuelleConfigService_EnsureInitializedForDuoWall_DisablesSelfUpdater()
    {
        string cfgPath = Path.Combine(_tempDir, "muelle_init", "config.json");
        var svc = new MuelleConfigService(cfgPath);
        svc.EnsureInitializedForDuoWall();

        Assert.True(File.Exists(cfgPath));
        string raw = File.ReadAllText(cfgPath);
        Assert.Contains("\"checkUpdates\": false", raw);
        Assert.Contains("\"autoUpdate\": false", raw);
    }

    [Fact]
    public void MuelleIntegration_PersistsSettingMapsThemesAndBundlesBinaries()
    {
        var db = new DuoWallDatabase(Path.Combine(_tempDir, "muelle_settings.db"));
        var settings = db.LoadSettings();
        Assert.False(settings.EnableMuelleDock);

        settings.EnableMuelleDock = true;
        db.SaveSettings(settings);

        var reloaded = db.LoadSettings();
        Assert.True(reloaded.EnableMuelleDock);

        Assert.Equal(MuelleAppearance.Clear, MuelleConfigService.MapGlassStyleToMuelleAppearance(GlassmorphismStyle.GetPreset("Crystal")));
        Assert.Equal(MuelleAppearance.Dark, MuelleConfigService.MapGlassStyleToMuelleAppearance(GlassmorphismStyle.GetPreset("Dark Glass")));
        Assert.Equal(MuelleAppearance.Frosted, MuelleConfigService.MapGlassStyleToMuelleAppearance(GlassmorphismStyle.GetPreset("Frosted Glass")));

        string root = FindRepoRoot();
        string muelleDir = Path.Combine(root, "src", "DuoWall.App", "Muelle");
        Assert.True(File.Exists(Path.Combine(muelleDir, "muelle.exe")), "Expected bundled muelle.exe");
        Assert.True(File.Exists(Path.Combine(muelleDir, "muelle-settings.exe")), "Expected bundled muelle-settings.exe");
        Assert.True(File.Exists(Path.Combine(muelleDir, "LICENSE")), "Expected Muelle MIT LICENSE");
    }

    [Fact]
    public void ShortcutDockItem_RaisesPropertyChangedForLiveCustomIconUpdates()
    {
        var item = new ShortcutDockItem { Label = "GitHub", IconMode = "Auto" };
        var changedProps = new List<string?>();
        item.PropertyChanged += (_, e) => changedProps.Add(e.PropertyName);

        item.IconMode = "CustomIcon";
        item.CustomIconPath = @"C:\icons\github.png";

        Assert.Contains(nameof(ShortcutDockItem.IconMode), changedProps);
        Assert.Contains(nameof(ShortcutDockItem.CustomIconPath), changedProps);
    }

    [Fact]
    public void WallpaperGeometryEngine_ComputeResizedTransform_KeepsOppositeCornerAnchored()
    {
        var monitors = new List<MonitorInfo>
        {
            new() { Id = "M1", Bounds = new PixelRect(0, 0, 1920, 1080), NativeWidth = 1920, NativeHeight = 1080, IsConnected = true, IsIncluded = true, IsPrimary = true },
            new() { Id = "M2", Bounds = new PixelRect(1920, 0, 1920, 1080), NativeWidth = 1920, NativeHeight = 1080, IsConnected = true, IsIncluded = true }
        };

        var engine = new WallpaperGeometryEngine();
        var startSettings = new PlacementSettings
        {
            Mode = WallpaperPlacementMode.Fill,
            CoordinateSpace = GeometryCoordinateSpace.VirtualPixels,
            Zoom = 1.0,
            PanX = 0.0,
            PanY = 0.0,
            FocalX = 0.5,
            FocalY = 0.5
        };

        var startPlan = engine.ComputePlan(monitors, 3840, 1080, "wall.jpg", startSettings);
        var (newZoom, newPanX, newPanY) = WallpaperGeometryEngine.ComputeResizedTransform(
            startPlan.ImageCanvasRect,
            startPlan.CombinedCanvasWidth,
            startPlan.CombinedCanvasHeight,
            startSettings.Zoom,
            startSettings.FocalX,
            startSettings.FocalY,
            deltaCanvasX: 384,
            deltaCanvasY: 108,
            WallpaperResizeAnchor.BottomRight);

        Assert.True(newZoom > 1.05);

        startSettings.Zoom = newZoom;
        startSettings.PanX = newPanX;
        startSettings.PanY = newPanY;
        var resizedPlan = engine.ComputePlan(monitors, 3840, 1080, "wall.jpg", startSettings);

        // Top-Left corner must stay anchored when dragging BottomRight handle
        Assert.InRange(Math.Abs(resizedPlan.ImageCanvasRect.X - startPlan.ImageCanvasRect.X), 0, 1.5);
        Assert.InRange(Math.Abs(resizedPlan.ImageCanvasRect.Y - startPlan.ImageCanvasRect.Y), 0, 1.5);
    }

    [Fact]
    public async Task LocalWidgetMarketplaceProvider_ContainsQuickSettingsEntry_WithAllTogglesDefaultedToTrue()
    {
        var provider = new LocalWidgetMarketplaceProvider();
        var catalog = await provider.GetCatalogAsync();

        var qs = catalog.FirstOrDefault(e => e.Manifest.Id == "builtin.quick-settings");
        Assert.NotNull(qs);
        Assert.Equal(WidgetKind.QuickSettings, qs.Manifest.WidgetKind);
        Assert.Equal("System & Utilities", qs.Manifest.Category);
        Assert.Equal("true", qs.Manifest.DefaultSettings["ShowWifi"]);
        Assert.Equal("true", qs.Manifest.DefaultSettings["ShowBluetooth"]);
        Assert.Equal("true", qs.Manifest.DefaultSettings["ShowVolume"]);
        Assert.Equal("true", qs.Manifest.DefaultSettings["ShowBrightness"]);
        Assert.Equal("true", qs.Manifest.DefaultSettings["ShowControlPanel"]);
        Assert.Equal("true", qs.Manifest.DefaultSettings["ShowTaskManager"]);
        Assert.Equal("true", qs.Manifest.DefaultSettings["ShowSettings"]);
        Assert.Equal("true", qs.Manifest.DefaultSettings["ShowMixer"]);
        Assert.Equal("true", qs.Manifest.DefaultSettings["ShowBattery"]);
    }

    [Fact]
    public void WidgetKind_QuickSettings_CanBeClonedAndConfigured()
    {
        var w = new WidgetInstance
        {
            Kind = WidgetKind.QuickSettings,
            Title = "Quick Settings",
            Width = 340,
            Height = 280,
            Config = new Dictionary<string, string>
            {
                ["ShowWifi"] = "false",
                ["ShowVolume"] = "true"
            }
        };

        var clone = w.Clone(newInstanceId: true);
        Assert.NotEqual(w.InstanceId, clone.InstanceId);
        Assert.Equal(WidgetKind.QuickSettings, clone.Kind);
        Assert.Equal(340, clone.Width);
        Assert.Equal(280, clone.Height);
        Assert.Equal("false", clone.Config["ShowWifi"]);
        Assert.Equal("true", clone.Config["ShowVolume"]);
    }

    [Fact]
    public void AppSettings_GlassThemePersistence_PreservesCustomStyleAcrossRestarts()
    {
        var db = new DuoWallDatabase(Path.Combine(_tempDir, "glass_settings.db"));
        var settings = new AppSettings
        {
            ActiveGlassPresetId = "midnight-glass",
            ActiveGlassCustomJson = "{\"surfaceTheme\":0,\"backgroundTintHex\":\"#0B0F19\",\"backgroundTransparency\":0.85}"
        };

        db.SaveSettings(settings);
        var loaded = db.LoadSettings();

        Assert.Equal("midnight-glass", loaded.ActiveGlassPresetId);
        Assert.NotNull(loaded.ActiveGlassCustomJson);
        Assert.Contains("#0B0F19", loaded.ActiveGlassCustomJson);
        Assert.NotEqual("frosted-glass", loaded.ActiveGlassPresetId);
    }

    [Fact]
    public void DesktopProfile_CustomGlassStyleJson_PreservedAcrossCloneAndDatabase()
    {
        var db = new DuoWallDatabase(Path.Combine(_tempDir, "glass_profile.db"));
        var profile = new DesktopProfile
        {
            ProfileId = "test-custom-profile",
            Name = "Dark Obsidian Profile",
            GlassPresetName = "Obsidian Glass",
            CustomGlassStyleJson = "{\"surfaceTheme\":0,\"backgroundTintHex\":\"#050811\",\"cornerRadius\":24.0}"
        };

        var clone = profile.Clone();
        Assert.Equal("Obsidian Glass", clone.GlassPresetName);
        Assert.Equal(profile.CustomGlassStyleJson, clone.CustomGlassStyleJson);

        db.SaveDesktopProfile(profile);
        var loadedProfiles = db.LoadDesktopProfilesEnsureDefaults();
        var match = loadedProfiles.FirstOrDefault(p => p.ProfileId == "test-custom-profile");

        Assert.NotNull(match);
        Assert.Equal("Obsidian Glass", match.GlassPresetName);
        Assert.NotNull(match.CustomGlassStyleJson);
        Assert.Contains("#050811", match.CustomGlassStyleJson);
    }

    [Fact]
    public void DuoWallLayoutPresetBackup_IncludesAndRestoresGlassCustomJson()
    {
        var backup = new DuoWallLayoutPresetBackup
        {
            PresetName = "Cyberpunk Glass Layout",
            ActiveGlassPresetId = "cyber-hud",
            ActiveGlassCustomJson = "{\"accentHex\":\"#00F0FF\",\"backgroundTintHex\":\"#0A0E1A\"}"
        };

        string json = JsonSerializer.Serialize(backup);
        var restored = JsonSerializer.Deserialize<DuoWallLayoutPresetBackup>(json);

        Assert.NotNull(restored);
        Assert.Equal("cyber-hud", restored.ActiveGlassPresetId);
        Assert.NotNull(restored.ActiveGlassCustomJson);
        Assert.Contains("#00F0FF", restored.ActiveGlassCustomJson);
    }

    private static string FindRepoRoot()
    {
        string current = AppContext.BaseDirectory;
        for (int i = 0; i < 7; i++)
        {
            if (File.Exists(Path.Combine(current, "DuoWall.sln")))
                return current;
            string? parent = Path.GetDirectoryName(current);
            if (parent == null) break;
            current = parent;
        }
        throw new InvalidOperationException("Could not locate DuoWall.sln repository root.");
    }

    [Fact]
    public void InnoSetupScript_DualInstallAndUpgradeDirectives_ConfiguredCorrectly()
    {
        string root = FindRepoRoot();
        string issPath = Path.Combine(root, "installer", "DuoWall.iss");
        Assert.True(File.Exists(issPath), $"Expected DuoWall.iss to exist at {issPath}");

        string issContent = File.ReadAllText(issPath);
        Assert.Contains("AppMutex=DuoWallBySRMD_SingleInstance_Mutex", issContent);
        Assert.Contains("CloseApplications=yes", issContent);
        Assert.Contains("RestartApplications=yes", issContent);
        Assert.Contains("UsePreviousAppDir=yes", issContent);
        Assert.Contains("restartreplace", issContent);
        Assert.Contains("#ifndef MyAppVersion", issContent);
    }

    [Fact]
    public void AppVersionInfo_ResolvesValidSemanticVersion()
    {
        string ver = AppVersionInfo.Version;
        Assert.False(string.IsNullOrWhiteSpace(ver));
        Assert.True(Version.TryParse(ver, out var parsedVer), $"Expected '{ver}' to be a valid Version string");
        Assert.True(parsedVer.Major >= 2);

        string display = AppVersionInfo.DisplayVersion;
        Assert.StartsWith("v", display);
        Assert.Equal($"v{ver}", display);

        string full = AppVersionInfo.FullProductTitle;
        Assert.Contains("DuoWall by SRMD", full);
        Assert.Contains(ver, full);
    }

    [Fact]
    public void MuelleConfigService_ExportsAndAppliesExactDuoWallGlobalGlassTheme()
    {
        string muelleCfgPath = Path.Combine(_tempDir, "Muelle", "config.json");
        string globalGlassPath = Path.Combine(_tempDir, "DuoWallBySRMD", "duowall-global-glass.json");
        var service = new MuelleConfigService(muelleCfgPath);

        var style = new GlassmorphismStyle
        {
            Name = "Neon Cyber Glass",
            SurfaceTheme = WidgetSurfaceTheme.Glassmorphism,
            AppearanceVariant = GlassAppearanceVariant.Neon,
            BackgroundTintHex = "#0B1120",
            BackgroundTransparency = 0.35,
            BackgroundOpacity = 0.72,
            BorderColorHex = "#38BDF8",
            BorderTransparency = 0.25,
            BorderThickness = 1.5,
            CornerRadius = 14,
            HighlightIntensity = 0.55,
            OuterShadowIntensity = 0.40,
            GlowIntensity = 0.65,
            AccentHex = "#38BDF8",
            TextPrimaryHex = "#F8FAFC",
            EnableBackdropBlur = true
        };

        var applied = service.ApplyDuoWallGlobalTheme(style, syncMenuBar: true, globalGlassPath: globalGlassPath);

        Assert.True(File.Exists(globalGlassPath));
        Assert.True(File.Exists(muelleCfgPath));
        Assert.Equal("Neon Cyber Glass", applied.Label);
        Assert.Equal((uint?)14, applied.CornerRadius);
        Assert.Equal((byte)15, applied.BorderThicknessTenths);
        Assert.True(applied.LightContent);
        Assert.True(applied.Glass);

        var prefs = service.LoadPreferences();
        Assert.Equal(MuelleAppearance.DuoWall, prefs.Appearance);
        Assert.False(prefs.SeparateMenuBarAppearance);

        string rawCfg = File.ReadAllText(muelleCfgPath);
        Assert.Contains("\"appearance\": \"duowall\"", rawCfg);
        Assert.Contains("\"customGlass\"", rawCfg);
        Assert.Contains("\"backgroundTint\"", rawCfg);
    }

    [Fact]
    public void EthernetAdapterClassifier_KeepsOnlyPhysicalEthernetCardsAndExcludesWifiAndBluetooth()
    {
        // Active Intel PCI Ethernet card (PTCL) -> KEEP
        Assert.True(EthernetAdapterClassifier.IsPhysicalEthernet(
            "PTCL",
            "Intel(R) Ethernet Connection (2) I219-LM",
            "Ethernet 802.3",
            physicalAdapter: true,
            pnpDeviceId: @"PCI\VEN_8086&DEV_15B7&SUBSYS_06B91028&REV_31\3&11583659&0&FE",
            managedType: System.Net.NetworkInformation.NetworkInterfaceType.Ethernet));

        // Disabled Realtek PCIe GbE card (AdapterType null, not present in NetworkInterface.GetAllNetworkInterfaces) -> KEEP
        Assert.True(EthernetAdapterClassifier.IsPhysicalEthernet(
            "Ethernet",
            "Realtek PCIe GbE Family Controller",
            adapterType: null,
            physicalAdapter: true,
            pnpDeviceId: @"PCI\VEN_10EC&DEV_8161&SUBSYS_816810EC&REV_15\4&1B4326&0&00E6",
            managedType: null));

        // Renamed disabled Realtek PCIe GbE card ("Secondary ISP") -> STILL KEEP
        Assert.True(EthernetAdapterClassifier.IsPhysicalEthernet(
            "Secondary ISP",
            "Realtek PCIe GbE Family Controller",
            adapterType: null,
            physicalAdapter: true,
            pnpDeviceId: @"PCI\VEN_10EC&DEV_8161&SUBSYS_816810EC&REV_15\4&1B4326&0&00E6",
            managedType: null));

        // Wi-Fi adapter (both disabled and enabled) -> EXCLUDE
        Assert.False(EthernetAdapterClassifier.IsPhysicalEthernet(
            "Wi-Fi",
            "Realtek RTL8723B Wireless LAN 802.11n USB 2.0 Network Adapter",
            adapterType: null,
            physicalAdapter: true,
            pnpDeviceId: @"USB\VID_0BDA&PID_B720&MI_02\6&2CC772BC&0&0002",
            managedType: null));
        Assert.False(EthernetAdapterClassifier.IsPhysicalEthernet(
            "Wi-Fi",
            "Realtek RTL8723B Wireless LAN 802.11n USB 2.0 Network Adapter",
            "Ethernet 802.3",
            physicalAdapter: true,
            pnpDeviceId: @"USB\VID_0BDA&PID_B720&MI_02\6&2CC772BC&0&0002",
            managedType: System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211));

        // Bluetooth PAN (even if Windows reports managedType == Ethernet when active) -> EXCLUDE
        Assert.False(EthernetAdapterClassifier.IsPhysicalEthernet(
            "Bluetooth Network Connection",
            "Bluetooth Device (Personal Area Network)",
            adapterType: null,
            physicalAdapter: true,
            pnpDeviceId: @"BTH\MS_BTHPAN\7&12C0E739&0&2",
            managedType: null));
        Assert.False(EthernetAdapterClassifier.IsPhysicalEthernet(
            "Bluetooth Network Connection",
            "Bluetooth Device (Personal Area Network)",
            "Ethernet 802.3",
            physicalAdapter: true,
            pnpDeviceId: @"BTH\MS_BTHPAN\7&12C0E739&0&2",
            managedType: System.Net.NetworkInformation.NetworkInterfaceType.Ethernet));

        // Virtual / VPN adapters -> EXCLUDE
        Assert.False(EthernetAdapterClassifier.IsPhysicalEthernet(
            "vEthernet (Default Switch)",
            "Hyper-V Virtual Ethernet Adapter",
            "Ethernet 802.3",
            physicalAdapter: false,
            pnpDeviceId: @"ROOT\VMS_MP\0000",
            managedType: System.Net.NetworkInformation.NetworkInterfaceType.Ethernet));
        Assert.False(EthernetAdapterClassifier.IsPhysicalEthernet(
            "WireGuard Tunnel",
            "WireGuard Tunnel",
            null,
            physicalAdapter: false,
            pnpDeviceId: @"SWD\WINTUN\0000",
            managedType: System.Net.NetworkInformation.NetworkInterfaceType.Tunnel));
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }
}

