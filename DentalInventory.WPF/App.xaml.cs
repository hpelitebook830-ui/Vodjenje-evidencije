using System.Windows;
using System.Windows.Threading;

namespace DentalInventory.WPF;

public partial class App : System.Windows.Application
{
    public App()
    {
        this.DispatcherUnhandledException += (s, e) =>
        {
            MessageBox.Show(e.Exception.ToString(), "Greška pri pokretanju", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        };
    }
}