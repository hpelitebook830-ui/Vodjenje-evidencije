using System.Windows;
using System.Globalization;
using DentalInventory.Domain;

namespace DentalInventory.WPF;

public partial class MaterijalDialog : Window
{
    public MaterialItem? Rezultat { get; private set; }

    public MaterijalDialog(IEnumerable<MaterialGroup> grupe)
    {
        InitializeComponent();
        cmbGrupa.ItemsSource = grupe;
        if (grupe.Any()) cmbGrupa.SelectedIndex = 0;
        if (cmbGrupa.SelectedItem is MaterialGroup grupa) txtJedinica.Text = grupa.DefaultUnit;
    }

    private void CmbGrupa_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (cmbGrupa.SelectedItem is MaterialGroup grupa)
            txtJedinica.Text = grupa.DefaultUnit;
    }

    private void BtnSacuvaj_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(txtNaziv.Text))
        {
            MessageBox.Show("Naziv materijala je obavezan.", "Greška", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (cmbGrupa.SelectedItem is not MaterialGroup grupa)
        {
            MessageBox.Show("Izaberite grupu.", "Greška", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        decimal minZaliha = 0, rucnaRezerva = 0;
        int rokIsporuke = 5, daniPokrica = 15, daniRezerve = 5;
        if (!decimal.TryParse(txtMinZaliha.Text.Replace(",", "."), NumberStyles.Number, CultureInfo.InvariantCulture, out minZaliha) || minZaliha < 0 ||
            !int.TryParse(txtRokIsporuke.Text, out rokIsporuke) || rokIsporuke < 0 ||
            !int.TryParse(txtDaniPokrica.Text, out daniPokrica) || daniPokrica < 0 ||
            !int.TryParse(txtDaniRezerve.Text, out daniRezerve) || daniRezerve < 0 ||
            !decimal.TryParse(txtRucnaRezerva.Text.Replace(",", "."), NumberStyles.Number, CultureInfo.InvariantCulture, out rucnaRezerva) || rucnaRezerva < 0)
        {
            MessageBox.Show("Proverite numeričke vrednosti. Sve vrednosti moraju biti nula ili veće.", "Greška", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Rezultat = new MaterialItem
        {
            Name = txtNaziv.Text.Trim(),
            GroupId = grupa.Id,
            Unit = txtJedinica.Text.Trim(),
            MinStockLevel = minZaliha,
            LeadTimeDays = rokIsporuke,
            CoverageDays = daniPokrica,
            SafetyReserveDays = daniRezerve,
            ManualSafetyReserveQty = rucnaRezerva
        };

        DialogResult = true;
        Close();
    }

    private void BtnOtkazi_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}