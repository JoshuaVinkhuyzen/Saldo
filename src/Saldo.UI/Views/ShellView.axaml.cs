using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Input;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Saldo.Core.Services;
using Saldo.Presentation.Services;
using Saldo.Presentation.ViewModels;
using Saldo.UI.Controls;

namespace Saldo.UI.Views;

/// <summary>
/// The app's one view: navigation, the page, its guide, and the dialogs over them. A desktop puts
/// it in a window; a phone shows it as the activity's view.
/// </summary>
public partial class ShellView : UserControl
{
    private IServiceProvider? _services;
    private Guides? _guides;
    private bool _starting = true;
    private int _guideRequest;

    /// <summary>Below this width the destinations go along the bottom: a phone.</summary>
    public const double NarrowWidth = 640;

    /// <summary>Below this width the sidebar becomes an icon rail.</summary>
    public const double MediumWidth = 1100;

    /// <summary>Below this height, on a window too wide for the bottom bar, the side and the Ledger keep to the height: a phone on its side.</summary>
    public const double ShortHeight = 520;

    /// <summary>The icon of a destination, from its page key.</summary>
    public static readonly IValueConverter PageIcon = new FuncValueConverter<string?, Geometry>(Icons.ForPage);

    public ShellView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => FitSize(e.NewSize);
    }

    private TopLevel? _backSource;

    // A phone's keyboard: the shell ends above it while it is up, and leaves out the bottom bar.
    private KeyboardRoom? _keyboard;

    /// <summary>
    /// Back (Android's, or the mouse's or keyboard's where the platform raises it): closes a dialog
    /// or a guide if one is up. Then, with <see cref="BackGoesToLedger"/> (a phone), it goes to the
    /// Ledger from any other page and never leaves the app (0.6.0; MainViewModel.BackToLedger);
    /// otherwise it goes back a page.
    /// </summary>
    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        // An Android activity can be made anew (Back and reopen, a density change): listen to the new one only.
        if (_backSource is not null)
        {
            _backSource.BackRequested -= OnBackRequested;
        }

        _backSource = TopLevel.GetTopLevel(this);
        if (_backSource is not null)
        {
            _backSource.BackRequested += OnBackRequested;
            _keyboard?.Release();
            _keyboard = new KeyboardRoom(_backSource, _backSource.InputPane, up => Classes.Set("Typing", up));
        }
    }

    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        if (_backSource is not null)
        {
            _backSource.BackRequested -= OnBackRequested;
            _backSource = null;
        }

        _keyboard?.Release();
        _keyboard = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnBackRequested(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (Dialogs.HasDialog)
        {
            Dialogs.DismissTop();
            args.Handled = true;
        }
        else if (GuideLayer.IsShowing)
        {
            GuideLayer.Close();
            args.Handled = true;
        }
        else if (ViewModel is not { } viewModel)
        {
            return;
        }
        else if (BackGoesToLedger)
        {
            args.Handled = viewModel.BackToLedger();
        }
        else if (viewModel.CanGoBack)
        {
            viewModel.GoBackCommand.Execute(null);
            args.Handled = true;
        }
    }

    /// <summary>A phone's Back: to the Ledger, never out of the app (set by the head; Windows walks back through its pages).</summary>
    public bool BackGoesToLedger { get; set; }

    /// <summary>A screen people touch rather than point at: every target grows to finger size.</summary>
    public bool IsTouch
    {
        get => Classes.Contains("Touch");
        set
        {
            Classes.Set("Touch", value);
            GuideLayer.IsTouch = value;
        }
    }

    /// <summary>
    /// Wide, Medium or Narrow, set as a class on the shell, so styles anywhere below it can follow:
    /// the navigation here, page margins and the Ledger's cards in Themes/Saldo.axaml. Short is set
    /// beside Wide or Medium when the height is little (a phone on its side, about 870 × 380): the
    /// side lists its destinations in rows that fit, and the Ledger scrolls as one, as on a phone.
    /// Narrow never has Short: the phone layout already scrolls.
    /// </summary>
    private void FitSize(Avalonia.Size size)
    {
        // The keyboard coming up is not a lower screen: a tablet keeps its layout while typing.
        var height = size.Height + (_keyboard?.Height ?? 0);
        var narrow = size.Width < NarrowWidth;
        Classes.Set("Narrow", narrow);
        Classes.Set("Medium", !narrow && size.Width < MediumWidth);
        Classes.Set("Wide", size.Width >= MediumWidth);
        Classes.Set("Short", !narrow && height < ShortHeight);
    }

    /// <summary>Where dialogs are shown.</summary>
    public DialogLayer Dialogs => DialogHost;

    /// <summary>The page on screen, for whatever has to find its parts.</summary>
    public ContentControl Page => PageHost;

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    /// <summary>First launch: the setup, then the first page's guide. Later launches: just the guide, if unseen.</summary>
    public async Task StartAsync(IServiceProvider services)
    {
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        _services = services;
        _guides = services.GetRequiredService<Guides>();
        viewModel.PropertyChanged += OnViewModelChanged;
        viewModel.SettingsViewModel.GettingStartedRequested += async (_, _) => await GettingStartedAsync();

        try
        {
            var settings = services.GetRequiredService<ISettingsService>();
            if (!await settings.GetAsync(SettingKeys.SetupCompleted, false))
            {
                await ShowSetupAsync();
            }

            // The page the app opens on loads once the setup has had its say (currency, language).
            await viewModel.StartAsync();
            await _guides.LoadAsync();
        }
        catch (Exception ex)
        {
            Errors.Note("Starting the first page failed.", ex);
        }

        _starting = false;
        StartUpdateCheck(services);
        await ShowGuideIfNewAsync();
    }

    /// <summary>
    /// Once the first page is up, in the background: asks whether a newer Saldo is out, and shows the
    /// notice if so. Offline or on any error it says nothing. Before the guide, which waits for the
    /// user. A speed test makes no request, so what it times is only Saldo.
    /// </summary>
    private void StartUpdateCheck(IServiceProvider services)
    {
        var updates = services.GetRequiredService<UpdatesViewModel>();
        UpdateNotice.DataContext = updates;

        // Sync's indicator (0.6.0); a tap that needs Settings goes to its Data tab.
        var sync = services.GetRequiredService<CloudSyncViewModel>();
        SyncChip.DataContext = sync;
        sync.SettingsRequested += (_, _) =>
        {
            if (ViewModel is { } shell)
            {
                shell.SettingsViewModel.Tab = SettingsTab.Data;
                shell.NavigateTo("Settings");
            }
        };
        if (Saldo.Presentation.Diagnostics.SpeedTest.RequestedOutput is null)
        {
            _ = updates.CheckOnStartAsync();

            // A bug report written offline goes now, if there is a connection (0.6.0).
            if (services.GetService<Saldo.Core.Feedback.BugReporting>() is { } reports)
            {
                _ = reports.SendPendingAsync(services.GetRequiredService<IPlatformService>().Version);
            }
        }
    }

    private Task ShowSetupAsync() =>
        _services!.GetRequiredService<IDialogService>().ShowAsync(_services!.GetRequiredService<WelcomeViewModel>());

    private async void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.CurrentViewModel))
        {
            return;
        }

        // A finger already down on another destination when the guide came up still opens it: the
        // guide of the page left behind goes, and comes again on the next visit.
        if (GuideLayer.IsShowing)
        {
            GuideLayer.Close(seen: false);
        }

        if (!_starting)
        {
            await ShowGuideIfNewAsync();
        }
    }

    /// <summary>
    /// A page opened for the first time explains itself, unless guides were turned off. A page with
    /// nothing on it yet (Analytics on an empty ledger) waits: its guide is not marked seen, so it
    /// comes the first time the page has something to point at.
    /// </summary>
    private async Task ShowGuideIfNewAsync()
    {
        if (ViewModel is { } viewModel && _guides is not null && _guides.ShouldShow(viewModel.CurrentPageKey))
        {
            await ShowGuideAsync(viewModel.CurrentPageKey, onlyWithSomethingToShow: true);
        }
    }

    private async Task ShowGuideAsync(string page, bool onlyWithSomethingToShow = false)
    {
        if (!Guides.Pages.TryGetValue(page, out var steps) || GuideLayer.IsShowing || _guides is null)
        {
            return;
        }

        // Only the latest page asked for: going to and fro quickly would start one guide twice.
        var request = ++_guideRequest;
        bool IsStillWanted() => request == _guideRequest && PageHost.Content is not null && ViewModel?.CurrentPageKey == page;

        // Wait for the page to be built and laid out, so its parts can be found.
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        await Task.Delay(250);
        if (!IsStillWanted())
        {
            return;
        }

        // Someone quicker than the guide may have a dialog open (+ Add entry): the guide waits until
        // it is closed, and for the page to have loaded what it shows.
        while (ViewModel?.CurrentViewModel is PageViewModel current && (Dialogs.HasDialog || !current.Settled.IsCompleted))
        {
            await Dialogs.WhenClearAsync();
            await current.Settled;
            if (!IsStillWanted())
            {
                return;
            }
        }

        if (onlyWithSomethingToShow && ViewModel?.CurrentViewModel is PageViewModel { HasGuideSubject: false })
        {
            return;
        }

        if (await GuideLayer.ShowAsync(PageHost, steps))
        {
            await _guides.MarkSeenAsync(page);
        }
    }

    /// <summary>Settings → Getting started: ask what to explain, then go there and explain it.</summary>
    private async Task GettingStartedAsync()
    {
        if (_services is null || ViewModel is not { } viewModel)
        {
            return;
        }

        var chooser = new GuideChooserViewModel();
        if (!await _services.GetRequiredService<IDialogService>().ShowAsync(chooser) || chooser.Chosen is not { } choice)
        {
            return;
        }

        if (choice.Key == GuideChooserViewModel.SetupKey)
        {
            await ShowSetupAsync();
            return;
        }

        // Getting started is on the Help tab; the guide of Settings explains the General one.
        viewModel.SettingsViewModel.Tab = SettingsTab.General;
        _starting = true;
        viewModel.NavigateTo(choice.Key);
        _starting = false;
        await ShowGuideAsync(choice.Key);
    }

    // Backspace means "back" only when it isn't deleting text. Ctrl+N and Ctrl+F (0.5.0) are
    // Ctrl and the letter and nothing else: AltGr arrives as Ctrl+Alt, and on some layouts AltGr+N
    // or AltGr+F types a letter. No text box uses either, so they work with the cursor in one.
    // Ctrl+S (after 0.6.0) syncs now, the same way. Like the others it stays out of any open
    // dialog, so a dialog's own keys (the entry dialog's Ctrl+Enter) are never taken over.
    // Ctrl+Z (after 0.6.0) takes back what the page's Undo bar offers. In a text box it is left
    // to the box, which takes back the typing.
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || _starting || Dialogs.HasDialog || GuideLayer.IsShowing)
        {
            return;
        }

        if (e.Key == Key.Back && e.Source is not TextBox)
        {
            ViewModel?.GoBackCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.N && ViewModel is { } main)
        {
            main.NewEntryCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.F && ViewModel is { } shell)
        {
            shell.ShowFilterCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.S && SyncChip.DataContext is CloudSyncViewModel sync)
        {
            sync.SyncFromShortcutCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.Z && e.Source is not TextBox && ViewModel is { } undo)
        {
            undo.UndoCommand.Execute(null);
            e.Handled = true;
        }
    }

    // The mouse's side buttons both go back: there is no forward history.
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this).Properties;
        if ((point.IsXButton1Pressed || point.IsXButton2Pressed) && !Dialogs.HasDialog && !GuideLayer.IsShowing)
        {
            ViewModel?.GoBackCommand.Execute(null);
            e.Handled = true;
        }
    }
}
