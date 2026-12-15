using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SteinAnimation.App.Services;
using SteinAnimation.App.ViewModels;

namespace SteinAnimation.App.Views;

public partial class MainWindow : Window
{
    private readonly ThemeManager _themes;

    public MainWindow(MainViewModel viewModel, ThemeManager themes)
    {
        InitializeComponent();
        DataContext = viewModel;
        _themes = themes;
        SourceInitialized += (_, _) => ApplyTheme();
        themes.ThemeChanged += OnThemeChanged;
        Closed += (_, _) => themes.ThemeChanged -= OnThemeChanged;
        ApplyTheme();
    }

    public event EventHandler? ExitRequested;

    private void OnThemeChanged(object? sender, EventArgs e) => ApplyTheme();


    private void ApplyTheme()
    {
        // With Mica the window background must be transparent so the system backdrop shows through.
        Background = ThemeManager.SupportsMica ? Brushes.Transparent : (Brush)FindResource("WindowBackgroundBrush");
        DashboardPreview.IsDark = _themes.IsDark;
        CustomizePreview.IsDark = _themes.IsDark;
        MagnificationPreview.IsDark = _themes.IsDark;
        _themes.ApplyToWindow(this);
    }

    private void PlayDashboardPreview(object sender, RoutedEventArgs e) => DashboardPreview.Play();

    private void PlayCustomizePreview(object sender, RoutedEventArgs e) => CustomizePreview.Play();

    private void ExitClick(object sender, RoutedEventArgs e) => ExitRequested?.Invoke(this, EventArgs.Empty);

    private void ExclusionKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is MainViewModel vm && vm.AddExclusionCommand.CanExecute(null))
        {
            vm.AddExclusionCommand.Execute(null);
        }
    }
}
