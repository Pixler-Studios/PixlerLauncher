namespace Pixler.Core.Config;

/// <summary>
/// User-editable application configuration. Stored as JSON in the config directory.
/// </summary>
public sealed class AppConfig
{
    public int ConfigVersion { get; set; } = 2;

    public UiConfig Ui { get; set; } = new();
    public AnimationConfig Animations { get; set; } = new();
    public JavaConfig Java { get; set; } = new();
    public NetworkConfig Network { get; set; } = new();
    public UpdateConfig Updates { get; set; } = new();
    public AuthConfig Auth { get; set; } = new();
}

public sealed class UiConfig
{
    public string Theme { get; set; } = "Midnight";
    public string Language { get; set; } = "system";

    /// <summary>auto, fixed, or off.</summary>
    public string AccentMode { get; set; } = "auto";

    /// <summary>Accent used when <see cref="AccentMode"/> is fixed.</summary>
    public string FixedAccent { get; set; } = "#7C6CFF";

    public bool UseNativeWindowDecorations { get; set; } = true;
    public bool OnboardingCompleted { get; set; }

    /// <summary>Library layout: grid or list.</summary>
    public string LibraryView { get; set; } = "grid";

    public string LastPage { get; set; } = "Home";
    public double WindowWidth { get; set; } = 1280;
    public double WindowHeight { get; set; } = 760;

    /// <summary>Whether the window may use per-pixel transparency (Windows / Wayland / X11 where supported).</summary>
    public bool EnableWindowTransparency { get; set; } = true;

    /// <summary>Window opacity multiplier (0..1). 1 is opaque; values below 1 give a slightly transparent glass window.</summary>
    public double WindowOpacity { get; set; } = 0.88;
}

public sealed class AnimationConfig
{
    /// <summary>Preset: Off, Smooth, Expressive.</summary>
    public string Preset { get; set; } = "Smooth";
    public bool RespectReducedMotion { get; set; } = true;
    public double SpeedMultiplier { get; set; } = 1.0;
}

public sealed class JavaConfig
{
    /// <summary>auto or system.</summary>
    public string Mode { get; set; } = "auto";

    /// <summary>When true, Pixler downloads a matching runtime if none is found.</summary>
    public bool AutoDownload { get; set; } = true;

    public string? CustomJavaPath { get; set; }
    public int MinMemoryMb { get; set; } = 1024;
    public int MaxMemoryMb { get; set; } = 4096;
}

public sealed class NetworkConfig
{
    /// <summary>CurseForge API key. User-supplied; never committed.</summary>
    public string? CurseForgeApiKey { get; set; }

    public int MaxParallelDownloads { get; set; } = 4;

    public string UserAgent { get; set; } = "PixlerLauncher/0.1.0 (contact: local-user)";
}

public sealed class UpdateConfig
{
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>stable or beta.</summary>
    public string Channel { get; set; } = "stable";
}

public sealed class AuthConfig
{
    /// Microsoft OAuth client ID for the Pixler Launcher Azure app. Built into the launcher; not user-configurable.
}
