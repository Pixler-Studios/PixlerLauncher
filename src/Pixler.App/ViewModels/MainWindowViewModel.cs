using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixler.App.Services;
using Pixler.Auth;
using Pixler.Content;
using Pixler.Core.Config;
using Pixler.Core.Game;
using Pixler.Core.Instances;
using Pixler.Core.Java;
using Pixler.Core.Launch;
using Pixler.Core.Services;
using Pixler.Core.Servers;
using Pixler.Core.Skins;
using Pixler.Core.Theming;

namespace Pixler.App.ViewModels;

public partial class MainWindowViewModel : ViewModelBase, IShell
{
    private readonly IConfigService _configService;
    private readonly IInstanceStore _instanceStore;
    private readonly IAccountManager _accounts;
    private readonly ILauncherService _launcher;
    private readonly IThemeService _theme;
    private readonly IShellService _shell;
    private readonly IVersionService _versions;
    private readonly IJavaService _java;
    private readonly IServerStore _servers;
    private readonly IServerPingService _ping;
    private readonly ISkinService _skins;
    private readonly IMicrosoftAuthService _microsoft;
    private readonly ModrinthClient _modrinth;
    private readonly CurseForgeClient _curseForge;
    private readonly IContentInstaller _installer;
    private readonly IAppPaths _paths;
    private readonly BrandingService _branding;

    private readonly List<CommandPaletteItem> _allPaletteItems = [];
    private TaskCompletionSource<InstanceViewModel?>? _createTcs;
    private TaskCompletionSource<bool>? _confirmTcs;
    private bool _initialized;
    private Window? _window;

    public MainWindowViewModel(
        IAppPaths paths,
        IConfigService configService,
        IInstanceStore instanceStore,
        IAccountManager accounts,
        ILauncherService launcher,
        IThemeService theme,
        IShellService shell,
        IVersionService versions,
        IJavaService java,
        IServerStore servers,
        IServerPingService ping,
        ISkinService skins,
        IMicrosoftAuthService microsoft,
        ModrinthClient modrinth,
        CurseForgeClient curseForge,
        IContentInstaller installer,
        BrandingService branding)
    {
        _paths = paths;
        _configService = configService;
        _instanceStore = instanceStore;
        _accounts = accounts;
        _launcher = launcher;
        _theme = theme;
        _shell = shell;
        _versions = versions;
        _java = java;
        _servers = servers;
        _ping = ping;
        _skins = skins;
        _microsoft = microsoft;
        _modrinth = modrinth;
        _curseForge = curseForge;
        _installer = installer;
        _branding = branding;

        Instances = [];
        Toasts = [];
        PaletteItems = [];

        HomePage = new HomePageViewModel(this, launcher, accounts, shell);
        LibraryPage = new LibraryPageViewModel(this, instanceStore, shell, launcher);
        DiscoverPage = new DiscoverPageViewModel(this, modrinth, curseForge, installer, shell);
        AccountsPage = new AccountsPageViewModel(this, accounts, microsoft, shell, launcher);
        SettingsPage = new SettingsPageViewModel(this, configService, theme, java, shell);
        ServersPage = new ServersPageViewModel(this, servers, ping, launcher, accounts, shell);
        SkinsPage = new SkinsPageViewModel(this, skins, accounts, shell);
        InstanceDetailPage = new InstanceDetailPageViewModel(this, versions, java, launcher, accounts, shell);

        _currentPage = HomePage;
        SelectedMinecraftVersion = string.Empty;
        StatusText = "Welcome to Pixler.";
        WindowTransparencyEnabled = _configService.Current.Ui.EnableWindowTransparency;
        WindowOpacity = _configService.Current.Ui.WindowOpacity;
        BuildPalette();
        UpdateNavFlags();
        ApplyWindowVisuals();
    }

    public static string Title => "Pixler Launcher";

    // ---- Shell state -------------------------------------------------

    public ObservableCollection<InstanceViewModel> Instances { get; }
    public ObservableCollection<ToastViewModel> Toasts { get; }
    public ObservableCollection<CommandPaletteItem> PaletteItems { get; }

    public HomePageViewModel HomePage { get; }
    public LibraryPageViewModel LibraryPage { get; }
    public DiscoverPageViewModel DiscoverPage { get; }
    public AccountsPageViewModel AccountsPage { get; }
    public SettingsPageViewModel SettingsPage { get; }
    public ServersPageViewModel ServersPage { get; }
    public SkinsPageViewModel SkinsPage { get; }
    public InstanceDetailPageViewModel InstanceDetailPage { get; }

    public IConfigService Config => _configService;
    public IAppPaths Paths => _paths;

    public bool WindowTransparencyEnabled { get; private set; } = true;
    public double WindowOpacity { get; private set; } = 0.88;

    public void SetWindow(Window? window) => _window = window;

    public void ApplyWindowVisuals()
    {
        var window = _window;
        if (window is null)
        {
            return;
        }

        window.Opacity = WindowTransparencyEnabled ? Math.Clamp(WindowOpacity, 0.5, 1.0) : 1.0;
        window.TransparencyLevelHint = WindowTransparencyEnabled
            ? new WindowTransparencyLevel[] { WindowTransparencyLevel.Transparent }
            : Array.Empty<WindowTransparencyLevel>();
    }

    public void SetWindowTransparencyEnabled(bool value)
    {
        WindowTransparencyEnabled = value;
        Config.Current.Ui.EnableWindowTransparency = value;
        _ = SaveConfigAsync();
        ApplyWindowVisuals();
    }

    public void SetWindowOpacity(double value)
    {
        WindowOpacity = Math.Clamp(value, 0.5, 1.0);
        Config.Current.Ui.WindowOpacity = WindowOpacity;
        _ = SaveConfigAsync();
        ApplyWindowVisuals();
    }

    private PageViewModel _currentPage;
    public PageViewModel CurrentPage
    {
        get => _currentPage;
        private set
        {
            if (ReferenceEquals(_currentPage, value))
            {
                return;
            }

            _currentPage = value;
            OnPropertyChanged();
            UpdateNavFlags();
            OnPropertyChanged(nameof(CurrentPageTitle));
            OnPropertyChanged(nameof(CurrentPageDescription));

            if (_initialized)
            {
                _ = ActivateAsync(value);
                Config.Current.Ui.LastPage = value.Key;
                _ = SafeSaveConfigAsync();
            }
        }
    }

    public string CurrentPageTitle => CurrentPage.Title;
    public string CurrentPageDescription => CurrentPage.Description;

    private async Task ActivateAsync(PageViewModel page)
    {
        try
        {
            await page.OnActivatedAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Page {Page} failed to activate", page.Key);
            StatusText = $"{page.Title} could not load: {ex.Message}";
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedInstance))]
    [NotifyPropertyChangedFor(nameof(SelectedInstanceName))]
    [NotifyPropertyChangedFor(nameof(SelectedInstanceLine))]
    [NotifyPropertyChangedFor(nameof(SelectedInstanceStatus))]
    public partial InstanceViewModel? SelectedInstance { get; set; }

    public MinecraftAccount? ActiveAccount => _accounts.ActiveAccount;

    [ObservableProperty]
    public partial string StatusText { get; set; }

    [ObservableProperty]
    public partial string AccountName { get; set; } = "Sign in";

    [ObservableProperty]
    public partial string AccountInitial { get; set; } = "?";

    [ObservableProperty]
    public partial bool IsSignedIn { get; set; }

    [ObservableProperty]
    public partial bool IsGameRunning { get; set; }

    [ObservableProperty]
    public partial string LaunchStatus { get; set; } = "Ready";

    [ObservableProperty]
    public partial double LaunchFraction { get; set; }

    public bool HasSelectedInstance => SelectedInstance is not null;
    public string SelectedInstanceName => SelectedInstance?.Name ?? "No instance selected";
    public string SelectedInstanceLine => SelectedInstance?.LoaderLine ?? "Create an instance to start playing";
    public string SelectedInstanceStatus => SelectedInstance?.LastPlayedText ?? "Never launched";

    public bool IsHomeSelected => CurrentPage.Key == "Home";
    public bool IsLibrarySelected => CurrentPage.Key == "Library";
    public bool IsDiscoverSelected => CurrentPage.Key == "Discover";
    public bool IsSkinsSelected => CurrentPage.Key == "Skins";
    public bool IsServersSelected => CurrentPage.Key == "Servers";
    public bool IsSettingsSelected => CurrentPage.Key == "Settings";
    public bool IsAccountsSelected => CurrentPage.Key == "Accounts";
    public bool IsInstanceDetailSelected => CurrentPage.Key == "Instance";

    // ---- Overlays ----------------------------------------------------

    [ObservableProperty]
    public partial bool IsCommandPaletteVisible { get; set; }

    [ObservableProperty]
    public partial string PaletteQuery { get; set; } = string.Empty;

    [ObservableProperty]
    public partial CommandPaletteItem? SelectedPaletteItem { get; set; }

    [ObservableProperty]
    public partial bool IsCreateInstanceVisible { get; set; }

    [ObservableProperty]
    public partial string NewInstanceName { get; set; } = "New instance";

    [ObservableProperty]
    public partial string SelectedMinecraftVersion { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLoaderVersion))]
    [NotifyPropertyChangedFor(nameof(LoaderHint))]
    public partial string NewLoader { get; set; } = "Vanilla";

    [ObservableProperty]
    public partial string? NewLoaderVersion { get; set; }

    public bool ShowLoaderVersion => NewLoader is "Fabric" or "Quilt";

    public string LoaderHint => NewLoader switch
    {
        "Fabric" => "Leave blank to use the latest Fabric loader for this version.",
        "Quilt" => "Leave blank to use the latest Quilt loader for this version.",
        _ => "Vanilla needs no loader version.",
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCreateError))]
    public partial string CreateInstanceError { get; set; } = string.Empty;

    public bool HasCreateError => !string.IsNullOrWhiteSpace(CreateInstanceError);

    [ObservableProperty]
    public partial bool IsLoadingVersions { get; set; }

    public ObservableCollection<string> AvailableVersions { get; } = [];
    public IReadOnlyList<string> Loaders { get; } = ["Vanilla", "Fabric", "Quilt"];

    [ObservableProperty]
    public partial string NewInstanceModpack { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsConfirmVisible { get; set; }

    [ObservableProperty]
    public partial string ConfirmTitle { get; set; } = "Are you sure?";

    [ObservableProperty]
    public partial string ConfirmMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ConfirmLabel { get; set; } = "Confirm";

    [ObservableProperty]
    public partial bool ConfirmIsDanger { get; set; }

    [ObservableProperty]
    public partial bool IsOnboardingVisible { get; set; }

    [ObservableProperty]
    public partial int OnboardingStep { get; set; }

    [ObservableProperty]
    public partial string OnboardingTheme { get; set; } = "Midnight";

    [ObservableProperty]
    public partial string OnboardingAccentMode { get; set; } = "auto";

    public static IReadOnlyList<string> Themes => AppTheme.All;
    public IReadOnlyList<string> AccentModes { get; } = ["auto", "fixed", "off"];

    public bool IsOnboardingFirst => OnboardingStep == 0;
    public bool IsOnboardingLast => OnboardingStep >= 2;
    public string OnboardingNextLabel => IsOnboardingLast ? "Finish" : "Continue";
    public string OnboardingProgressText => $"Step {OnboardingStep + 1} of 3";
    public bool IsOnboardingStepZero => OnboardingStep == 0;
    public bool IsOnboardingStepOne => OnboardingStep == 1;
    public bool IsOnboardingStepTwo => OnboardingStep == 2;

    public string OnboardingTitle => OnboardingStep switch
    {
        0 => "Welcome to Pixler",
        1 => "Make it yours",
        _ => "Bring your worlds",
    };

    public string OnboardingDescription => OnboardingStep switch
    {
        0 => "A calm, fast Minecraft launcher. Everything lives in floating islands — no crowded menus, no noise.",
        1 => "Pick a theme and accent. You can change these anytime in Settings, and each instance can carry its own accent.",
        _ => "Your worlds stay yours. Add your Microsoft account and create your first instance whenever you are ready.",
    };

    public bool HasOverlay => IsCommandPaletteVisible || IsCreateInstanceVisible || IsConfirmVisible || IsOnboardingVisible;

    // ---- Lifecycle ---------------------------------------------------

    public async Task InitializeAsync()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        _accounts.Changed += OnAccountsChanged;
        _launcher.ProgressChanged += OnLaunchProgress;
        _launcher.Exited += OnLaunchExited;

        await _accounts.LoadAsync().ConfigureAwait(true);
        await LoadInstancesAsync().ConfigureAwait(true);
        ApplyTheme();

        OnboardingTheme = Config.Current.Ui.Theme;
        OnboardingAccentMode = Config.Current.Ui.AccentMode;

        var lastPage = Config.Current.Ui.LastPage;
        CurrentPage = lastPage switch
        {
            "Library" => LibraryPage,
            "Discover" => DiscoverPage,
            "Skins" => SkinsPage,
            "Servers" => ServersPage,
            "Settings" => SettingsPage,
            "Accounts" => AccountsPage,
            _ => HomePage,
        };
        await CurrentPage.OnActivatedAsync().ConfigureAwait(true);

        if (!Config.Current.Ui.OnboardingCompleted)
        {
            IsOnboardingVisible = true;
        }
    }

    private async Task LoadInstancesAsync()
    {
        try
        {
            var stored = await _instanceStore.LoadAsync().ConfigureAwait(true);
            Instances.Clear();
            foreach (var model in stored)
            {
                Instances.Add(new InstanceViewModel(model));
            }

            SelectedInstance = Instances.FirstOrDefault();
            UpdateSelectionFlags();
            StatusText = Instances.Count == 0
                ? "No instances yet. Create one when you are ready."
                : $"{Instances.Count} instance{(Instances.Count == 1 ? string.Empty : "s")} ready.";
        }
        catch (Exception ex)
        {
            StatusText = $"Could not load instances: {ex.Message}";
        }

        NotifyStateChanged();
    }

    // ---- IShell ------------------------------------------------------

    public void Navigate(string page)
    {
        Serilog.Log.Information("Navigate -> {Page}", page);
        CurrentPage = page switch
        {
            "Home" => HomePage,
            "Library" => LibraryPage,
            "Discover" => DiscoverPage,
            "Skins" => SkinsPage,
            "Servers" => ServersPage,
            "Settings" => SettingsPage,
            "Accounts" => AccountsPage,
            "Instance" => InstanceDetailPage,
            _ => HomePage,
        };
        IsCommandPaletteVisible = false;
    }

    [RelayCommand]
    private void GoToPage(string? page)
    {
        if (!string.IsNullOrWhiteSpace(page))
        {
            Navigate(page);
        }
    }

    public void ShowToast(string message, ToastKind kind = ToastKind.Info)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        void Add()
        {
            var toast = new ToastViewModel(message, kind);
            Toasts.Add(toast);
            _ = RemoveToastLaterAsync(toast);
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            Add();
        }
        else
        {
            Dispatcher.UIThread.Post(Add);
        }
    }

    private async Task RemoveToastLaterAsync(ToastViewModel toast)
    {
        await Task.Delay(4200).ConfigureAwait(false);
        Dispatcher.UIThread.Post(() => Toasts.Remove(toast));
    }

    public void NotifyStateChanged()
    {
        UpdateSelectionFlags();
        OnPropertyChanged(nameof(HasSelectedInstance));
        OnPropertyChanged(nameof(SelectedInstanceName));
        OnPropertyChanged(nameof(SelectedInstanceLine));
        OnPropertyChanged(nameof(SelectedInstanceStatus));
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? StateChanged;

    public void SelectInstance(InstanceViewModel instance)
    {
        SelectedInstance = instance;
        StatusText = $"Selected {instance.Name}.";
        NotifyStateChanged();
    }

    [RelayCommand]
    private void SelectDockInstance(InstanceViewModel? instance)
    {
        if (instance is null)
        {
            return;
        }

        SelectInstance(instance);
        if (CurrentPage.Key is not ("Home" or "Library" or "Instance"))
        {
            Navigate("Home");
        }
    }

    public void OpenInstance(InstanceViewModel instance)
    {
        SelectedInstance = instance;
        InstanceDetailPage.Load(instance);
        Navigate("Instance");
        NotifyStateChanged();
    }

    private void UpdateSelectionFlags()
    {
        foreach (var instance in Instances)
        {
            instance.IsSelected = ReferenceEquals(instance, SelectedInstance);
        }
    }

    public async Task<InstanceViewModel> AddInstanceAsync(string name, string minecraftVersion, string loader, string? loaderVersion)
    {
        var preset = ArtPreset.PickRandom();
        var model = new MinecraftInstance
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = string.IsNullOrWhiteSpace(name) ? "New instance" : name.Trim(),
            MinecraftVersion = minecraftVersion,
            Loader = string.IsNullOrWhiteSpace(loader) ? "Vanilla" : loader,
            LoaderVersion = loaderVersion,
            ArtPreset = preset.Id,
            AccentHex = preset.Accent,
            SortOrder = Instances.Count,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        var vm = new InstanceViewModel(model);
        Instances.Add(vm);
        SelectedInstance = vm;
        await SaveInstancesAsync().ConfigureAwait(true);
        NotifyStateChanged();
        StatusText = $"Created {vm.Name}.";
        return vm;
    }

    public async Task SaveInstancesAsync()
    {
        var models = new List<MinecraftInstance>(Instances.Count);
        for (var i = 0; i < Instances.Count; i++)
        {
            var instance = Instances[i];
            instance.Model.SortOrder = i;
            models.Add(instance.Model);
        }

        await _instanceStore.SaveAsync(models).ConfigureAwait(true);
    }

    public async Task DeleteInstanceAsync(InstanceViewModel instance, bool deleteData)
    {
        if (!Instances.Remove(instance))
        {
            return;
        }

        if (ReferenceEquals(SelectedInstance, instance))
        {
            SelectedInstance = Instances.FirstOrDefault();
        }

        await SaveInstancesAsync().ConfigureAwait(true);
        if (deleteData)
        {
            try
            {
                await _instanceStore.DeleteInstanceDataAsync(instance.Id).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                ShowToast($"Instance removed, but files could not be deleted: {ex.Message}", ToastKind.Warning);
            }
        }

        NotifyStateChanged();
        StatusText = $"Removed {instance.Name}.";
    }

    // ---- Create instance dialog -------------------------------------

    public async Task<InstanceViewModel?> PromptCreateInstanceAsync(string? suggestedName = null)
    {
        _createTcs?.TrySetResult(null);
        _createTcs = new TaskCompletionSource<InstanceViewModel?>(TaskCreationOptions.RunContinuationsAsynchronously);

        NewInstanceName = string.IsNullOrWhiteSpace(suggestedName)
            ? $"Instance {Instances.Count + 1}"
            : suggestedName!;
        NewLoader = "Vanilla";
        NewLoaderVersion = null;
        NewInstanceModpack = string.Empty;
        CreateInstanceError = string.Empty;

        if (!string.IsNullOrWhiteSpace(SelectedInstance?.MinecraftVersion))
        {
            SelectedMinecraftVersion = SelectedInstance!.MinecraftVersion;
        }

        IsCreateInstanceVisible = true;
        await EnsureVersionsLoadedAsync().ConfigureAwait(true);
        return await _createTcs.Task.ConfigureAwait(true);
    }

    [RelayCommand]
    private void OpenCreateInstance()
    {
        _ = PromptCreateInstanceAsync();
    }

    private async Task EnsureVersionsLoadedAsync()
    {
        if (AvailableVersions.Count > 0)
        {
            if (string.IsNullOrWhiteSpace(SelectedMinecraftVersion))
            {
                SelectedMinecraftVersion = AvailableVersions[0];
            }

            return;
        }

        IsLoadingVersions = true;
        try
        {
            var manifest = await _versions.GetManifestAsync().ConfigureAwait(true);
            foreach (var version in manifest.Versions.Where(v => v.Type is "release" or "snapshot").Take(120))
            {
                AvailableVersions.Add(version.Id);
            }

            if (string.IsNullOrWhiteSpace(SelectedMinecraftVersion) && AvailableVersions.Count > 0)
            {
                SelectedMinecraftVersion = manifest.Latest.Release is { Length: > 0 } release
                    ? release
                    : AvailableVersions[0];
            }
        }
        catch (Exception ex)
        {
            CreateInstanceError = $"Could not load Minecraft versions: {ex.Message}";
        }
        finally
        {
            IsLoadingVersions = false;
        }
    }

    [RelayCommand]
    private async Task ConfirmCreateInstanceAsync()
    {
        CreateInstanceError = string.Empty;
        if (string.IsNullOrWhiteSpace(NewInstanceName))
        {
            CreateInstanceError = "Give the instance a name.";
            return;
        }

        if (string.IsNullOrWhiteSpace(SelectedMinecraftVersion))
        {
            CreateInstanceError = "Choose a Minecraft version.";
            return;
        }

        try
        {
            var instance = await AddInstanceAsync(
                NewInstanceName,
                SelectedMinecraftVersion.Trim(),
                string.IsNullOrWhiteSpace(NewLoader) ? "Vanilla" : NewLoader,
                string.IsNullOrWhiteSpace(NewLoaderVersion) ? null : NewLoaderVersion.Trim()).ConfigureAwait(true);

            if (!string.IsNullOrWhiteSpace(NewInstanceModpack))
            {
                await InstallModpackAsync(instance, NewInstanceModpack).ConfigureAwait(true);
            }

            IsCreateInstanceVisible = false;
            _createTcs?.TrySetResult(instance);
            _createTcs = null;
            Navigate("Home");
        }
        catch (Exception ex)
        {
            CreateInstanceError = ex.Message;
        }
    }

    private async Task InstallModpackAsync(InstanceViewModel instance, string modpackName)
    {
        CreateInstanceError = string.Empty;
        try
        {
            var search = await _modrinth.SearchAsync(new ContentSearchQuery(modpackName.Trim(), ContentKind.Modpack)).ConfigureAwait(true);
            var project = search.Items.FirstOrDefault();
            if (project is null)
            {
                CreateInstanceError = $"No modpack named '{modpackName.Trim()}' was found on Modrinth.";
                return;
            }

            var versions = await _modrinth.GetVersionsAsync(project).ConfigureAwait(true);
            var packVersion = versions.FirstOrDefault(v => v.Kind == ContentKind.Modpack);
            if (packVersion is null)
            {
                CreateInstanceError = $"'{project.Name}' has no downloadable modpack version.";
                return;
            }

            await _installer.InstallAsync(project, packVersion, instance.Model).ConfigureAwait(true);
            ShowToast($"{project.Name} installed into {instance.Name}.", ToastKind.Success);
        }
        catch (Exception ex)
        {
            CreateInstanceError = $"Modpack install failed: {ex.Message}";
        }
    }

    [RelayCommand]
    private void CancelCreateInstance()
    {
        IsCreateInstanceVisible = false;
        _createTcs?.TrySetResult(null);
        _createTcs = null;
    }

    // ---- Confirmation dialog ----------------------------------------

    public async Task<bool> ConfirmAsync(string title, string message, string confirmLabel, bool danger = false)
    {
        _confirmTcs?.TrySetResult(false);
        _confirmTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ConfirmTitle = title;
        ConfirmMessage = message;
        ConfirmLabel = confirmLabel;
        ConfirmIsDanger = danger;
        IsConfirmVisible = true;
        return await _confirmTcs.Task.ConfigureAwait(true);
    }

    [RelayCommand]
    private void ConfirmAccept()
    {
        IsConfirmVisible = false;
        _confirmTcs?.TrySetResult(true);
        _confirmTcs = null;
    }

    [RelayCommand]
    private void ConfirmCancel()
    {
        IsConfirmVisible = false;
        _confirmTcs?.TrySetResult(false);
        _confirmTcs = null;
    }

    // ---- Onboarding --------------------------------------------------

    [RelayCommand]
    private void OnboardingNext()
    {
        if (OnboardingStep >= 2)
        {
            _ = CompleteOnboardingAsync();
            return;
        }

        OnboardingStep++;
        RaiseOnboardingFlags();
    }

    [RelayCommand]
    private void OnboardingBack()
    {
        if (OnboardingStep > 0)
        {
            OnboardingStep--;
            RaiseOnboardingFlags();
        }
    }

    [RelayCommand]
    private void OnboardingSignIn()
    {
        Navigate("Accounts");
    }

    [RelayCommand]
    private async Task CompleteOnboardingAsync()
    {
        Config.Current.Ui.Theme = AppTheme.Normalize(OnboardingTheme);
        Config.Current.Ui.AccentMode = OnboardingAccentMode is "auto" or "fixed" or "off" ? OnboardingAccentMode : "auto";
        Config.Current.Ui.OnboardingCompleted = true;
        ApplyTheme();
        IsOnboardingVisible = false;
        await SaveConfigAsync().ConfigureAwait(true);
        ShowToast("Welcome to Pixler.", ToastKind.Success);
    }

    [RelayCommand]
    private async Task SkipOnboardingAsync()
    {
        Config.Current.Ui.OnboardingCompleted = true;
        IsOnboardingVisible = false;
        await SaveConfigAsync().ConfigureAwait(true);
    }

    partial void OnOnboardingStepChanged(int value) => RaiseOnboardingFlags();
    partial void OnOnboardingThemeChanged(string value)
    {
        Config.Current.Ui.Theme = value;
        ApplyTheme();
    }

    partial void OnOnboardingAccentModeChanged(string value)
    {
        Config.Current.Ui.AccentMode = value;
        ApplyTheme();
    }

    private void RaiseOnboardingFlags()
    {
        OnPropertyChanged(nameof(IsOnboardingFirst));
        OnPropertyChanged(nameof(IsOnboardingLast));
        OnPropertyChanged(nameof(IsOnboardingStepZero));
        OnPropertyChanged(nameof(IsOnboardingStepOne));
        OnPropertyChanged(nameof(IsOnboardingStepTwo));
        OnPropertyChanged(nameof(OnboardingNextLabel));
        OnPropertyChanged(nameof(OnboardingProgressText));
        OnPropertyChanged(nameof(OnboardingTitle));
        OnPropertyChanged(nameof(OnboardingDescription));
    }

    // ---- Palette -----------------------------------------------------

    private void BuildPalette()
    {
        _allPaletteItems.Clear();
        AddPalette("Go home", "Home", "Navigation", () => Navigate("Home"));
        AddPalette("Open library", "All instances", "Navigation", () => Navigate("Library"));
        AddPalette("Discover content", "Mods and modpacks", "Navigation", () => Navigate("Discover"));
        AddPalette("Skins", "Skin library", "Navigation", () => Navigate("Skins"));
        AddPalette("Servers", "Saved servers", "Navigation", () => Navigate("Servers"));
        AddPalette("Settings", "Appearance, Java, network", "Navigation", () => Navigate("Settings"));
        AddPalette("Accounts", "Microsoft and offline profiles", "Navigation", () => Navigate("Accounts"));
        AddPalette("Create instance", "New isolated game directory", "Actions", () => _ = PromptCreateInstanceAsync());
        AddPalette("Play selected instance", "Launch with the active account", "Actions", () => _ = PlaySelectedAsync());
        AddPalette("Open data folder", _paths.DataRoot, "Actions", () => _shell.OpenPath(_paths.DataRoot));
        AddPalette("Open config folder", _paths.ConfigDirectory, "Actions", () => _shell.OpenPath(_paths.ConfigDirectory));
        AddPalette("Sign in with Microsoft", "Add a Minecraft account", "Accounts", () => Navigate("Accounts"));
        AddPalette("Add offline profile", "Play without Microsoft", "Accounts", () => Navigate("Accounts"));
        AddPalette("Cycle theme", "Midnight, Cloud, Aurora, Ember, Mono", "Appearance", CycleTheme);
        AddPalette("Copy data path", _paths.DataRoot, "Actions", () => _ = _shell.CopyTextAsync(_paths.DataRoot));

        FilterPalette();
    }

    private void AddPalette(string title, string subtitle, string category, Action action)
    {
        _allPaletteItems.Add(new CommandPaletteItem(title, subtitle, category, action));
    }

    private void FilterPalette()
    {
        var query = PaletteQuery?.Trim() ?? string.Empty;
        var filtered = string.IsNullOrEmpty(query)
            ? _allPaletteItems
            : _allPaletteItems
                .Where(i => i.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                            i.Subtitle.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                            i.Category.Contains(query, StringComparison.OrdinalIgnoreCase))
                .ToList();

        PaletteItems.Clear();
        foreach (var item in filtered.Take(40))
        {
            PaletteItems.Add(item);
        }

        SelectedPaletteItem = PaletteItems.FirstOrDefault();
    }

    private void CycleTheme()
    {
        var themes = AppTheme.All;
        var index = Array.IndexOf(themes, AppTheme.Normalize(Config.Current.Ui.Theme));
        Config.Current.Ui.Theme = themes[(index + 1) % themes.Length];
        ApplyTheme();
        _ = SaveConfigAsync();
        ShowToast($"Theme set to {Config.Current.Ui.Theme}.", ToastKind.Success);
    }

    public void PaletteMove(int delta)
    {
        if (PaletteItems.Count == 0)
        {
            return;
        }

        var index = SelectedPaletteItem is null ? -1 : PaletteItems.IndexOf(SelectedPaletteItem);
        index = Math.Clamp(index + delta, 0, PaletteItems.Count - 1);
        SelectedPaletteItem = PaletteItems[index];
    }

    public void ExecuteSelectedPaletteItem()
    {
        var item = SelectedPaletteItem ?? PaletteItems.FirstOrDefault();
        if (item is null)
        {
            return;
        }

        IsCommandPaletteVisible = false;
        item.Invoke();
    }

    [RelayCommand]
    private void ExecutePaletteItem(CommandPaletteItem? item)
    {
        if (item is null)
        {
            return;
        }

        IsCommandPaletteVisible = false;
        item.Invoke();
    }

    partial void OnPaletteQueryChanged(string value) => FilterPalette();

    [RelayCommand]
    private void ToggleCommandPalette()
    {
        if (IsCommandPaletteVisible)
        {
            IsCommandPaletteVisible = false;
            return;
        }

        PaletteQuery = string.Empty;
        FilterPalette();
        IsCommandPaletteVisible = true;
    }

    public void CloseOverlays()
    {
        if (IsCommandPaletteVisible)
        {
            IsCommandPaletteVisible = false;
            return;
        }

        if (IsConfirmVisible)
        {
            ConfirmCancel();
            return;
        }

        if (IsCreateInstanceVisible)
        {
            CancelCreateInstance();
        }
    }

    public void SelectInstanceByIndex(int index)
    {
        if (index >= 0 && index < Instances.Count)
        {
            SelectInstance(Instances[index]);
        }
    }

    public async Task LaunchAsync()
    {
        Navigate("Home");
        await HomePage.PlayAsync().ConfigureAwait(true);
    }

    private async Task PlaySelectedAsync()
    {
        await LaunchAsync().ConfigureAwait(true);
    }

    // ---- Configuration / theme --------------------------------------

    public void ApplyTheme()
    {
        _theme.Apply(
            Config.Current.Ui.Theme,
            Config.Current.Ui.AccentMode,
            Config.Current.Ui.FixedAccent,
            SelectedInstance?.AccentHex,
            SelectedInstance?.ArtPresetId);
    }

    public async Task SaveConfigAsync()
    {
        try
        {
            await _configService.SaveAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            ShowToast($"Could not save settings: {ex.Message}", ToastKind.Danger);
        }
    }

    private async Task SafeSaveConfigAsync()
    {
        try
        {
            await _configService.SaveAsync().ConfigureAwait(true);
        }
        catch
        {
            // Navigation should never fail because saving is unavailable.
        }
    }

    // ---- Service events ---------------------------------------------

    private void OnAccountsChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var account = _accounts.ActiveAccount;
            AccountName = account?.Username ?? "Sign in";
            AccountInitial = account?.Initial ?? "?";
            IsSignedIn = account is not null;
            OnPropertyChanged(nameof(ActiveAccount));
            NotifyStateChanged();
        });
    }

    private void OnLaunchProgress(object? sender, LaunchProgress progress)
    {
        Dispatcher.UIThread.Post(() =>
        {
            IsGameRunning = _launcher.IsRunning;
            LaunchStatus = progress.Message;
            LaunchFraction = progress.Fraction;
            NotifyStateChanged();
        });
    }

    private void OnLaunchExited(object? sender, LaunchExitInfo info)
    {
        Dispatcher.UIThread.Post(() =>
        {
            IsGameRunning = _launcher.IsRunning;
            LaunchStatus = "Minecraft closed";
            LaunchFraction = 1;
            if (SelectedInstance?.Id == info.InstanceId && Instances.FirstOrDefault(i => i.Id == info.InstanceId) is { } instance)
            {
                instance.Model.LastPlayedAt = DateTimeOffset.UtcNow;
                instance.Model.TotalPlayTimeSeconds += (long)Math.Max(0, info.Duration.TotalSeconds);
                instance.Refresh();
                _ = SaveInstancesAsync();
            }

            NotifyStateChanged();
        });
    }

    partial void OnSelectedInstanceChanged(InstanceViewModel? value)
    {
        UpdateSelectionFlags();
        NotifyStateChanged();
        if (Config.Current.Ui.AccentMode == "auto")
        {
            ApplyTheme();
        }
    }

    private void UpdateNavFlags()
    {
        OnPropertyChanged(nameof(IsHomeSelected));
        OnPropertyChanged(nameof(IsLibrarySelected));
        OnPropertyChanged(nameof(IsDiscoverSelected));
        OnPropertyChanged(nameof(IsSkinsSelected));
        OnPropertyChanged(nameof(IsServersSelected));
        OnPropertyChanged(nameof(IsSettingsSelected));
        OnPropertyChanged(nameof(IsAccountsSelected));
        OnPropertyChanged(nameof(IsInstanceDetailSelected));
    }
}

public sealed class CommandPaletteItem
{
    public CommandPaletteItem(string title, string subtitle, string category, Action action)
    {
        Title = title;
        Subtitle = subtitle;
        Category = category;
        Action = action;
    }

    public string Title { get; }
    public string Subtitle { get; }
    public string Category { get; }
    public Action Action { get; }

    public void Invoke() => Action();
}
