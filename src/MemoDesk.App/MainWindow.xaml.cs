using System.Windows;
using MemoDesk.App.ViewModels;

namespace MemoDesk.App;

public partial class MainWindow : Window
{
    public MainWindow(MainViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        InitializeComponent();
        MemoDesk.Platform.Windows.Windowing.WindowEffects.Attach(this);
        DataContext = viewModel;
    }

    internal event Action? SettingsRequested;

    private void OpenSettings_Click(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke();
}
