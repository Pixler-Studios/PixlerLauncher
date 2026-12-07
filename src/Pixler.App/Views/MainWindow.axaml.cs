using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.Animation;
using Microsoft.Extensions.DependencyInjection;
using Pixler.App.Services;
using Pixler.App.ViewModels;

namespace Pixler.App.Views;

public partial class MainWindow : Window
{
    private MainWindowViewModel? _viewModel;

    public MainWindow()
    {
        InitializeComponent();
        LoadLogo();
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        DataContextChanged += OnDataContextChanged;
    }

    private void LoadLogo()
    {
        // Resolve from DI when available (runtime). Design-time or tests may not have services.
        try
        {
            var branding = App.Services?.GetService<BrandingService>();
            if (branding?.Logo is not null)
            {
                LogoImage.Source = branding.Logo;
                Icon = new WindowIcon(branding.Logo);
                return;
            }
        }
        catch
        {
            // Fall through to no-logo state.
        }

        // No logo available - show the bundled fallback if possible, otherwise hide the slot.
        try
        {
            var uri = new Uri("avares://Pixler.App/Assets/logo-fallback.png");
            if (Avalonia.Platform.AssetLoader.Exists(uri))
            {
                LogoImage.Source = new Bitmap(Avalonia.Platform.AssetLoader.Open(uri));
                return;
            }
        }
        catch
        {
            // Ignore and hide the logo slot.
        }

        LogoImage.IsVisible = false;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = DataContext as MainWindowViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            _viewModel.SetWindow(this);
            _viewModel.ApplyWindowVisuals();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        switch (e.PropertyName)
        {
            case nameof(MainWindowViewModel.WindowTransparencyEnabled):
                ApplyWindowVisuals();
                break;

            case nameof(MainWindowViewModel.WindowOpacity):
                ApplyWindowVisuals();
                break;

            case nameof(MainWindowViewModel.CurrentPage):
                ApplyPageTransition();
                break;

            case nameof(MainWindowViewModel.IsCommandPaletteVisible):
                if (_viewModel.IsCommandPaletteVisible)
                {
                    ShowOverlay(CommandPaletteOverlay);
                    Dispatcher.UIThread.Post(() =>
                    {
                        PaletteSearch.Focus();
                        PaletteSearch.SelectAll();
                    });
                }
                else
                {
                    HideOverlay(CommandPaletteOverlay);
                }

                break;
            case nameof(MainWindowViewModel.IsCreateInstanceVisible):
                if (_viewModel.IsCreateInstanceVisible)
                {
                    ShowOverlay(CreateInstanceOverlay);
                    Dispatcher.UIThread.Post(() =>
                    {
                        CreateNameBox.Focus();
                        CreateNameBox.SelectAll();
                    });
                }
                else
                {
                    HideOverlay(CreateInstanceOverlay);
                }

                break;
            case nameof(MainWindowViewModel.IsConfirmVisible):
                if (_viewModel.IsConfirmVisible)
                {
                    ShowOverlay(ConfirmOverlay);
                }
                else
                {
                    HideOverlay(ConfirmOverlay);
                }

                break;
            case nameof(MainWindowViewModel.IsOnboardingVisible):
                if (_viewModel.IsOnboardingVisible)
                {
                    ShowOverlay(OnboardingOverlay);
                }
                else
                {
                    HideOverlay(OnboardingOverlay);
                }

                break;
        }
    }

    private void ApplyPageTransition()
    {
        if (PageHost is null)
        {
            return;
        }

        var config = _viewModel?.Config.Current;
        var preset = config?.Animations.Preset ?? "Smooth";
        var speed = config?.Animations.SpeedMultiplier > 0 ? config.Animations.SpeedMultiplier : 1.0;
        var respectReducedMotion = config?.Animations.RespectReducedMotion ?? true;

        var duration = preset switch
        {
            "Off" => TimeSpan.Zero,
            "Expressive" => TimeSpan.FromMilliseconds(Math.Max(60, 320 * speed)),
            _ => TimeSpan.FromMilliseconds(Math.Max(60, 200 * speed)),
        };

        if (!respectReducedMotion || duration <= TimeSpan.Zero)
        {
            PageHost.Transitions = new Avalonia.Animation.Transitions();
            return;
        }

        PageHost.Transitions = new Avalonia.Animation.Transitions
        {
            new Avalonia.Animation.DoubleTransition { Duration = duration, Property = Avalonia.Layout.Layoutable.OpacityProperty },
        };
    }

    private static void ApplyOverlayTransition(Avalonia.Layout.Layoutable overlay, TimeSpan duration)
    {
        overlay.Transitions = new Avalonia.Animation.Transitions
        {
            new Avalonia.Animation.DoubleTransition { Duration = duration, Property = Avalonia.Layout.Layoutable.OpacityProperty },
        };
    }

    private void ShowOverlay(Avalonia.Layout.Layoutable overlay)
    {
        ApplyOverlayTransition(overlay, GetOverlayDuration());
        overlay.Opacity = 1;
    }

    private void HideOverlay(Avalonia.Layout.Layoutable overlay)
    {
        ApplyOverlayTransition(overlay, GetOverlayDuration());
        overlay.Opacity = 0;
    }

    private TimeSpan GetOverlayDuration()
    {
        var config = _viewModel?.Config.Current;
        var preset = config?.Animations.Preset ?? "Smooth";
        var speed = config?.Animations.SpeedMultiplier > 0 ? config.Animations.SpeedMultiplier : 1.0;

        return preset switch
        {
            "Off" => TimeSpan.Zero,
            "Expressive" => TimeSpan.FromMilliseconds(Math.Max(60, 320 * speed)),
            _ => TimeSpan.FromMilliseconds(Math.Max(60, 200 * speed)),
        };
    }

    private void ApplyWindowVisuals()
    {
        var enabled = _viewModel?.WindowTransparencyEnabled ?? true;
        var opacity = _viewModel?.WindowOpacity ?? 0.88;
        Opacity = enabled ? Math.Clamp(opacity, 0.5, 1.0) : 1.0;
        TransparencyLevelHint = enabled
            ? new WindowTransparencyLevel[] { WindowTransparencyLevel.Transparent }
            : Array.Empty<WindowTransparencyLevel>();
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);

        if (ctrl && e.Key == Key.K)
        {
            _viewModel.ToggleCommandPaletteCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.N)
        {
            _viewModel.OpenCreateInstanceCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.OemComma)
        {
            _viewModel.Navigate("Settings");
            e.Handled = true;
            return;
        }

        if (_viewModel.IsCommandPaletteVisible)
        {
            switch (e.Key)
            {
                case Key.Escape:
                    _viewModel.IsCommandPaletteVisible = false;
                    e.Handled = true;
                    return;
                case Key.Enter:
                    _viewModel.ExecuteSelectedPaletteItem();
                    e.Handled = true;
                    return;
                case Key.Down:
                    _viewModel.PaletteMove(1);
                    e.Handled = true;
                    return;
                case Key.Up:
                    _viewModel.PaletteMove(-1);
                    e.Handled = true;
                    return;
            }

            return;
        }

        if (_viewModel.IsOnboardingVisible && e.Key == Key.Enter)
        {
            _viewModel.OnboardingNextCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            if (_viewModel.HasOverlay)
            {
                _viewModel.CloseOverlays();
                e.Handled = true;
            }

            return;
        }

        if (ctrl)
        {
            var index = e.Key switch
            {
                Key.D1 or Key.NumPad1 => 0,
                Key.D2 or Key.NumPad2 => 1,
                Key.D3 or Key.NumPad3 => 2,
                Key.D4 or Key.NumPad4 => 3,
                Key.D5 or Key.NumPad5 => 4,
                Key.D6 or Key.NumPad6 => 5,
                Key.D7 or Key.NumPad7 => 6,
                Key.D8 or Key.NumPad8 => 7,
                Key.D9 or Key.NumPad9 => 8,
                _ => -1,
            };

            if (index >= 0)
            {
                _viewModel.SelectInstanceByIndex(index);
                e.Handled = true;
                return;
            }

            if (e.Key == Key.D0)
            {
                _viewModel.Navigate("Home");
                e.Handled = true;
            }
        }
    }
}
