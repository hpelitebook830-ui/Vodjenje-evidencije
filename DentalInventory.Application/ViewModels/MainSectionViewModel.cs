using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace DentalInventory.Application.ViewModels;

/// <summary>
/// Jedna glavna oblast aplikacije koja grupiše povezane ekrane.
/// </summary>
public partial class MainSectionViewModel : TabViewModelBase
{
    public ObservableCollection<TabViewModelBase> Pages { get; } = new();

    [ObservableProperty]
    private TabViewModelBase? _selectedPage;

    public MainSectionViewModel(string title, params TabViewModelBase[] pages)
    {
        Title = title;
        foreach (var page in pages)
            Pages.Add(page);

        SelectedPage = Pages.FirstOrDefault();
    }
}
