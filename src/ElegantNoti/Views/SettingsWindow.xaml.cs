using System.Windows;
using System.Windows.Input;
using ElegantNoti.Interop;
using ElegantNoti.ViewModels;

namespace ElegantNoti.Views;

public partial class SettingsWindow : Window
{
    public SettingsWindow(SettingsViewModel vm)
    {
        InitializeComponent();
        WindowDragger.Attach(this, HeaderBar);
        DataContext = vm;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
