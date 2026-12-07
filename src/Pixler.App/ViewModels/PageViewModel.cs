using System.Collections.ObjectModel;
using Pixler.Auth;
using Pixler.Core.Config;
using Pixler.Core.Services;

namespace Pixler.App.ViewModels;

public abstract class PageViewModel : ViewModelBase
{
    public abstract string Key { get; }
    public abstract string Title { get; }
    public abstract string Description { get; }

    public virtual Task OnActivatedAsync() => Task.CompletedTask;
}

public enum ToastKind
{
    Info,
    Success,
    Warning,
    Danger,
}

public sealed class ToastViewModel
{
    public ToastViewModel(string message, ToastKind kind)
    {
        Message = message;
        Kind = kind;
    }

    public string Message { get; }
    public ToastKind Kind { get; }
    public bool IsSuccess => Kind == ToastKind.Success;
    public bool IsWarning => Kind == ToastKind.Warning;
    public bool IsDanger => Kind == ToastKind.Danger;
}

/// <summary>What pages are allowed to ask of the main shell.</summary>
public interface IShell
{
    ObservableCollection<InstanceViewModel> Instances { get; }
    InstanceViewModel? SelectedInstance { get; }
    MinecraftAccount? ActiveAccount { get; }
    IConfigService Config { get; }
    IAppPaths Paths { get; }
    string LaunchStatus { get; }
    double LaunchFraction { get; }

    event EventHandler? StateChanged;

    void Navigate(string page);
    void ShowToast(string message, ToastKind kind = ToastKind.Info);
    void NotifyStateChanged();

    Task<bool> ConfirmAsync(string title, string message, string confirmLabel, bool danger = false);
    Task<InstanceViewModel?> PromptCreateInstanceAsync(string? suggestedName = null);
    Task<InstanceViewModel> AddInstanceAsync(string name, string minecraftVersion, string loader, string? loaderVersion);
    Task DeleteInstanceAsync(InstanceViewModel instance, bool deleteData);
    Task SaveInstancesAsync();
    void SelectInstance(InstanceViewModel instance);
    void OpenInstance(InstanceViewModel instance);
    void ApplyTheme();
    Task SaveConfigAsync();
    Task LaunchAsync();

    /// <summary>Whether the window may use per-pixel transparency (Windows / Wayland / X11 where supported).</summary>
    bool WindowTransparencyEnabled { get; }

    /// <summary>Window opacity multiplier (0..1).</summary>
    double WindowOpacity { get; }

    void ApplyWindowVisuals();
    void SetWindowTransparencyEnabled(bool value);
    void SetWindowOpacity(double value);
}

public sealed class AccountViewModel
{
    public AccountViewModel(MinecraftAccount account, bool isActive)
    {
        Account = account;
        IsActive = isActive;
    }

    public MinecraftAccount Account { get; }
    public bool IsActive { get; }
    public string Username => Account.Username;
    public string Initial => Account.Initial;
    public string TypeLabel => Account.IsMicrosoft ? "Microsoft account" : "Offline profile";
    public string Uuid => string.IsNullOrWhiteSpace(Account.Uuid) ? "—" : Account.Uuid;
    public string AddedText => $"Added {Account.AddedAt.LocalDateTime:MMM d, yyyy}";
    public string? SkinUrl => Account.SkinUrl;
    public string AccountId => Account.Id;
}
