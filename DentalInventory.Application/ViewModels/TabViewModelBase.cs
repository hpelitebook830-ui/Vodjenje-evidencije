using CommunityToolkit.Mvvm.ComponentModel;

namespace DentalInventory.Application.ViewModels;

public partial class TabViewModelBase : ObservableObject
{
    [ObservableProperty]
    private string _title = string.Empty;
}