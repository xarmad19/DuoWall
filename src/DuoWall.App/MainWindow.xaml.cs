using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using DuoWall.App.Services;
using DuoWall.App.ViewModels;
using Wpf.Ui.Controls;

namespace DuoWall.App;

public partial class MainWindow : FluentWindow
{
    private SystemTrayManager? _trayManager;
    private bool _isExplicitExit;

    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        UpdateVisiblePage(0);
    }

    public void AttachCoordinator(DesktopOverlayCoordinator coordinator)
    {
        ViewWidgetStudio.AttachCoordinator(coordinator);
        coordinator.HotkeyManager.Initialize(new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle());
    }

    public void AttachTrayManager(SystemTrayManager trayManager)
    {
        _trayManager = trayManager;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_isExplicitExit)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        _trayManager?.RemoveIcon();
        base.OnClosing(e);
    }

    public void ExitApplication()
    {
        _isExplicitExit = true;
        _trayManager?.RemoveIcon();
        Close();
        Application.Current?.Shutdown();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is INotifyPropertyChanged oldVm)
            oldVm.PropertyChanged -= ViewModel_PropertyChanged;
        if (e.NewValue is INotifyPropertyChanged newVm)
            newVm.PropertyChanged += ViewModel_PropertyChanged;
        if (DataContext is MainViewModel vm)
            UpdateVisiblePage(vm.CurrentPageIndex);
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.CurrentPageIndex) && DataContext is MainViewModel vm)
        {
            UpdateVisiblePage(vm.CurrentPageIndex);
        }
    }

    private void NavButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && int.TryParse(rb.Tag?.ToString(), out int idx) && DataContext is MainViewModel vm)
        {
            vm.CurrentPageIndex = idx;
            UpdateVisiblePage(idx);
        }
    }

    private void UpdateVisiblePage(int index)
    {
        ViewHome.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        ViewGallery.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        ViewStudio.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        ViewLibrary.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
        ViewMonitors.Visibility = index == 4 ? Visibility.Visible : Visibility.Collapsed;
        ViewSettings.Visibility = index == 5 ? Visibility.Visible : Visibility.Collapsed;
        ViewWidgetStudio.Visibility = index == 6 ? Visibility.Visible : Visibility.Collapsed;
        ViewProfiles.Visibility = index == 7 ? Visibility.Visible : Visibility.Collapsed;
        ViewMuelleDock.Visibility = index == 9 ? Visibility.Visible : Visibility.Collapsed;
        if (index == 9 && DataContext is MainViewModel vmRefresh)
            vmRefresh.MuelleDock.RefreshRunningStatus();
    }
}
