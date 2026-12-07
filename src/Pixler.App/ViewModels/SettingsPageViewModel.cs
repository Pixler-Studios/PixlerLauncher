using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixler.App.Services;
using Pixler.Core.Config;
using Pixler.Core.Java;
using Pixler.Core.Theming;

namespace Pixler.App.ViewModels;

public partial class SettingsPageViewModel : PageViewModel
{
    private readonly IShell _shell;
    private readonly IConfigService _config;
    private readonly IThemeService _theme;
    private readonly IJavaService _java;
    private readonly IShellService _shellService;

    public SettingsPageViewModel(IShell shell, IConfigService config, IThemeService theme, IJavaService java, IShellService shellService)
    {
        _shell = shell;
        _config = config;
        _theme = theme;
        _java = java;
        _shellService = shellService;

        DetectedJava = [];
        LoadFromConfig();
    }

    public override string Key => "Settings";
    public override string Title => "Settings";
    public override string Description => "Appearance, Java, network, and data.";

    public static IReadOnlyList<string> Themes => AppTheme.All;
    public IReadOnlyList<string> AccentModes { get; } = ["auto", "fixed", "off"];
    public IReadOnlyList<string> AnimationPresets { get; } = ["Off", "Smooth", "Expressive"];
    public IReadOnlyList<string> JavaModes { get; } = ["auto", "system"];
    public IReadOnlyList<string> UpdateChannels { get; } = ["stable", "beta"];
    public IReadOnlyList<string> LibraryViews { get; } = ["grid", "list"];

    [ObservableProperty]
    public partial string Theme { get; set; } = "Midnight";

    [ObservableProperty]
    public partial string AccentMode { get; set; } = "auto";

    [ObservableProperty]
    public partial string FixedAccent { get; set; } = "#7C6CFF";

    [ObservableProperty]
    public partial string LibraryView { get; set; } = "grid";

    [ObservableProperty]
    public partial string AnimationPreset { get; set; } = "Smooth";

    [ObservableProperty]
    public partial double AnimationSpeed { get; set; } = 1.0;

    [ObservableProperty]
    public partial bool WindowTransparencyEnabled { get; set; } = true;

    [ObservableProperty]
    public partial double WindowOpacity { get; set; } = 0.88;

    partial void OnWindowTransparencyEnabledChanged(bool value)
    {
        _shell.SetWindowTransparencyEnabled(value);
    }

    partial void OnWindowOpacityChanged(double value)
    {
        _shell.SetWindowOpacity(Math.Clamp(value, 0.5, 1.0));
    }

    [ObservableProperty]
    public partial string JavaMode { get; set; } = "auto";

    [ObservableProperty]
    public partial bool AutoDownloadJava { get; set; } = true;

    [ObservableProperty]
    public partial string JavaPath { get; set; } = string.Empty;

    [ObservableProperty]
    public partial int MinMemoryMb { get; set; } = 1024;

    [ObservableProperty]
    public partial int MaxMemoryMb { get; set; } = 4096;

    [ObservableProperty]
    public partial string CurseForgeApiKey { get; set; } = string.Empty;

    [ObservableProperty]
    public partial int MaxParallelDownloads { get; set; } = 4;

    [ObservableProperty]
    public partial string UserAgent { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string UpdateChannel { get; set; } = "stable";

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = "Changes apply when you save.";

    [ObservableProperty]
    public partial bool IsDetectingJava { get; set; }

    [ObservableProperty]
    public partial string JavaDownloadMajor { get; set; } = "21";

    [ObservableProperty]
    public partial string JavaStatus { get; set; } = string.Empty;

    public ObservableCollection<string> DetectedJava { get; }

    public string DataRoot => _shell.Paths.DataRoot;
    public string ConfigDirectory => _shell.Paths.ConfigDirectory;
    public bool IsPortable => _shell.Paths.IsPortable;
    public static string VersionText => "Pixler Launcher 0.1.0 · Dusk glass";
    public string CurrentThemeLine => $"Active theme: {_theme.CurrentTheme}";

    partial void OnThemeChanged(string value)
    {
        _config.Current.Ui.Theme = value;
        _shell.ApplyTheme();
        OnPropertyChanged(nameof(CurrentThemeLine));
    }

    partial void OnAccentModeChanged(string value)
    {
        _config.Current.Ui.AccentMode = value;
        _shell.ApplyTheme();
    }

    partial void OnFixedAccentChanged(string value)
    {
        _config.Current.Ui.FixedAccent = ColorUtil.NormalizeHex(value, "#7C6CFF");
        _shell.ApplyTheme();
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        var config = _config.Current;
        config.Ui.Theme = AppTheme.Normalize(Theme);
        config.Ui.AccentMode = AccentMode is "auto" or "fixed" or "off" ? AccentMode : "auto";
        config.Ui.FixedAccent = ColorUtil.NormalizeHex(FixedAccent, "#7C6CFF");
        config.Ui.LibraryView = LibraryView is "grid" or "list" ? LibraryView : "grid";
        config.Animations.Preset = AnimationPreset is "Off" or "Smooth" or "Expressive" ? AnimationPreset : "Smooth";
        config.Animations.SpeedMultiplier = Math.Clamp(AnimationSpeed, 0.5, 2.0);
        config.Java.Mode = JavaMode is "auto" or "system" ? JavaMode : "auto";
        config.Java.AutoDownload = AutoDownloadJava;
        config.Java.CustomJavaPath = string.IsNullOrWhiteSpace(JavaPath) ? null : JavaPath.Trim();
        config.Java.MinMemoryMb = Math.Clamp(MinMemoryMb, 256, 65536);
        config.Java.MaxMemoryMb = Math.Clamp(Math.Max(MinMemoryMb, MaxMemoryMb), config.Java.MinMemoryMb, 65536);
        config.Network.CurseForgeApiKey = string.IsNullOrWhiteSpace(CurseForgeApiKey) ? null : CurseForgeApiKey.Trim();
        config.Network.MaxParallelDownloads = Math.Clamp(MaxParallelDownloads, 1, 32);
        config.Network.UserAgent = string.IsNullOrWhiteSpace(UserAgent) ? "PixlerLauncher/0.1.0 (contact: local-user)" : UserAgent.Trim();
        config.Updates.Channel = UpdateChannel is "stable" or "beta" ? UpdateChannel : "stable";

        _shell.ApplyTheme();
        await _shell.SaveConfigAsync().ConfigureAwait(true);
        StatusMessage = "Settings saved.";
        _shell.ShowToast("Settings saved.", ToastKind.Success);
        OnPropertyChanged(nameof(CurrentThemeLine));
    }

    [RelayCommand]
    private async Task DetectJavaAsync()
    {
        if (IsDetectingJava)
        {
            return;
        }

        IsDetectingJava = true;
        JavaStatus = "Looking for Java runtimes...";
        try
        {
            var runtimes = await _java.DetectAsync().ConfigureAwait(true);
            DetectedJava.Clear();
            foreach (var runtime in runtimes)
            {
                DetectedJava.Add($"{runtime.DisplayName} · {runtime.ExecutablePath}");
            }

            JavaStatus = runtimes.Count == 0
                ? "No Java runtime found. Download one below or install Java system-wide."
                : $"Found {runtimes.Count} runtime{(runtimes.Count == 1 ? string.Empty : "s")}.";
        }
        catch (Exception ex)
        {
            JavaStatus = $"Java detection failed: {ex.Message}";
        }
        finally
        {
            IsDetectingJava = false;
        }
    }

    [RelayCommand]
    private async Task DownloadJavaAsync()
    {
        if (!int.TryParse(JavaDownloadMajor, out var major) || major < 8 || major > 100)
        {
            JavaStatus = "Enter a Java major version, for example 21.";
            return;
        }

        try
        {
            var progress = new Progress<JavaRuntimeProgress>(p => JavaStatus = $"{p.Message} ({p.Fraction:P0})");
            var runtime = await _java.DownloadAsync(major, progress).ConfigureAwait(true);
            DetectedJava.Add($"{runtime.DisplayName} · {runtime.ExecutablePath}");
            JavaStatus = $"{runtime.DisplayName} downloaded.";
            _shell.ShowToast($"Java {major} ready.", ToastKind.Success);
        }
        catch (Exception ex)
        {
            JavaStatus = $"Download failed: {ex.Message}";
        }
    }

    [RelayCommand]
    private void OpenData() => _shellService.OpenPath(DataRoot);

    [RelayCommand]
    private void OpenConfig() => _shellService.OpenPath(ConfigDirectory);

    [RelayCommand]
    private void OpenLogs() => _shellService.OpenPath(_shell.Paths.LogsDirectory);

    [RelayCommand]
    private void CopyDataPath() => _ = _shellService.CopyTextAsync(DataRoot);

    private void LoadFromConfig()
    {
        var config = _config.Current;
        Theme = config.Ui.Theme;
        AccentMode = config.Ui.AccentMode;
        FixedAccent = config.Ui.FixedAccent;
        LibraryView = config.Ui.LibraryView;
        AnimationPreset = config.Animations.Preset;
        AnimationSpeed = config.Animations.SpeedMultiplier;
        WindowTransparencyEnabled = config.Ui.EnableWindowTransparency;
        WindowOpacity = config.Ui.WindowOpacity;
        JavaMode = config.Java.Mode;
        AutoDownloadJava = config.Java.AutoDownload;
        JavaPath = config.Java.CustomJavaPath ?? string.Empty;
        MinMemoryMb = config.Java.MinMemoryMb;
        MaxMemoryMb = config.Java.MaxMemoryMb;
        CurseForgeApiKey = config.Network.CurseForgeApiKey ?? string.Empty;
        MaxParallelDownloads = config.Network.MaxParallelDownloads;
        UserAgent = config.Network.UserAgent;
        UpdateChannel = config.Updates.Channel;
    }
}
