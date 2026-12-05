using CommunityToolkit.Mvvm.ComponentModel;

namespace DentalInventory.Application.ViewModels;

public partial class TabViewModelBase : ObservableObject
{
    [ObservableProperty]
    private string _title = string.Empty;

    // Poziva se svaki put kada korisnik otvori karticu.
    public virtual Task RefreshAsync() => Task.CompletedTask;
}