using System.Windows;

namespace DentalInventory.WPF;

public partial class InputDialog : Window
{
    public string UnetaVrednost { get; private set; } = string.Empty;

    public InputDialog(string naslov, string poruka, string pocetnaVrednost = "")
    {
        InitializeComponent();
        Title = naslov;
        lblPoruka.Text = poruka;
        txtUnos.Text = pocetnaVrednost;
        txtUnos.Focus();
        txtUnos.SelectAll();
    }

    private void BtnSacuvaj_Click(object sender, RoutedEventArgs e)
    {
        UnetaVrednost = txtUnos.Text.Trim();
        DialogResult = true;
        Close();
    }

    private void BtnOtkazi_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}