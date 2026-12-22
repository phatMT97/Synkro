using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using Hardcodet.Wpf.TaskbarNotification;
using Synkro.Models;
using Synkro.Services;
using Synkro.ViewModels;

namespace Synkro;

public partial class App : Application
{
    private const string InstanceName = @"Local\Synkro.SingleInstance";
    private const string ShowSignalName = @"Local\Synkro.ShowWindow";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _showSignal;
    private TaskbarIcon? _trayIcon;
    private MainWindow? _mainWindow;
    private MainViewModel? _viewModel;
    private bool _isExiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Two instances would play everything twice, so bring up the running one instead
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName);
        _instanceMutex = new Mutex(true, InstanceName, out bool isFirstInstance);
        if (!isFirstInstance)
        {
            _showSignal.Set();
            Shutdown();
            return;
        }
        ThreadPool.RegisterWaitForSingleObject(_showSignal,
            (_, _) => Dispatcher.BeginInvoke(ShowWindow), null, Timeout.Infinite, executeOnlyOnce: false);

        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show($"Error: {args.Exception}", "Synkro Error",
                MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            var ex = args.ExceptionObject as Exception;
            MessageBox.Show($"Fatal Error: {ex?.Message}\n\n{ex?.StackTrace}",
                "Synkro Fatal Error", MessageBoxButton.OK, MessageBoxImage.Error);
        };

        try
        {
            new StartupService().RefreshPath();

            _viewModel = new MainViewModel();
            _mainWindow = new MainWindow { DataContext = _viewModel };
            _mainWindow.IsVisibleChanged += (_, _) => UpdateWindowVisibility();
            _mainWindow.StateChanged += (_, _) => UpdateWindowVisibility();
            _mainWindow.Closing += OnMainWindowClosing;

            CreateTrayIcon();

            if (!e.Args.Contains(StartupService.MinimizedArgument))
                _mainWindow.Show();

            if (_viewModel.AutoStartPlayback && _viewModel.OutputSlots.Count > 0)
                _viewModel.StartPlayback();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Startup Error:\n{ex.Message}\n\n{ex.StackTrace}",
                "Synkro Error", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void CreateTrayIcon()
    {
        var startStopItem = new MenuItem { Command = _viewModel!.StartStopCommand };
        var openItem = new MenuItem { Header = "Open" };
        openItem.Click += (_, _) => ShowWindow();
        var exitItem = new MenuItem { Header = "Exit" };
        exitItem.Click += (_, _) => ExitApp();

        var menu = new ContextMenu();
        menu.Items.Add(openItem);
        menu.Items.Add(startStopItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(exitItem);

        using var iconStream = GetResourceStream(new Uri("pack://application:,,,/icon.ico"))?.Stream;
        _trayIcon = new TaskbarIcon
        {
            Icon = iconStream != null ? new Icon(iconStream) : SystemIcons.Application,
            MenuActivation = PopupActivationMode.RightClick,
            ContextMenu = menu
        };
        _trayIcon.TrayLeftMouseDown += (_, _) => ShowWindow();

        void Refresh()
        {
            startStopItem.Header = _viewModel.StartStopText;
            _trayIcon.ToolTipText = $"Synkro: {_viewModel.StatusText}";
        }
        _viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(MainViewModel.StatusText) or nameof(MainViewModel.StartStopText))
                Refresh();
        };
        Refresh();
    }

    private void UpdateWindowVisibility()
        => _viewModel!.IsWindowVisible = _mainWindow!.IsVisible && _mainWindow.WindowState != WindowState.Minimized;

    private void OnMainWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        // WPF raises Closing again while shutting down; do not ask a second time
        if (_isExiting) return;
        e.Cancel = true;

        var behavior = _viewModel!.CloseBehavior;
        if (behavior == CloseBehavior.Ask)
        {
            var dialog = new CloseDialog { Owner = _mainWindow };
            if (dialog.ShowDialog() != true) return;
            behavior = dialog.Choice;
            if (dialog.Remember) _viewModel.CloseBehavior = behavior;
        }

        if (behavior == CloseBehavior.Exit)
            // A window cannot be closed from inside its own Closing event
            Dispatcher.BeginInvoke(ExitApp);
        else
            _mainWindow!.Hide();
    }

    private void ShowWindow()
    {
        if (_mainWindow == null || _isExiting) return;
        _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized)
            _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
    }

    private void ExitApp()
    {
        Cleanup();
        Shutdown();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        // Signing out or shutting down: save and restore device volumes without asking
        Cleanup();
        base.OnSessionEnding(e);
    }

    private void Cleanup()
    {
        if (_isExiting) return;
        _isExiting = true;
        _viewModel?.Dispose();
        _trayIcon?.Dispose();
    }
}
