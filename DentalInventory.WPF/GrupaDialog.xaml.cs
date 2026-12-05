using System.Windows;

namespace DentalInventory.WPF;

public partial class GrupaDialog : Window
{
    public string Naziv { get; private set; } = string.Empty;
    public string Jedinica { get; private set; } = "kom";

    public GrupaDialog()
    {
        InitializeComponent();
    }

    private void BtnSacuvaj_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(txtNaziv.Text))
        {
            MessageBox.Show("Naziv grupe je obavezan.", "Greška", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Naziv = txtNaziv.Text.Trim();
        Jedinica = string.IsNullOrWhiteSpace(txtJedinica.Text) ? "kom" : txtJedinica.Text.Trim();
        DialogResult = true;
        Close();
    }

    private void BtnOtkazi_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}