using System.Collections.ObjectModel;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DentalInventory.Application.Abstractions;
using DentalInventory.Application.Seed;
using DentalInventory.Domain;

namespace DentalInventory.Application.ViewModels;

public partial class CenaCelija : ObservableObject
{
    public Guid SupplierId { get; init; }
    [ObservableProperty] private decimal? _cena;
    [ObservableProperty] private bool _izabrano;
    [ObservableProperty] private bool _najboljaCena;
    public MatricaRed Parent { get; init; } = null!;

    partial void OnCenaChanged(decimal? value)
    {
        Parent?.OsveziCene();
        Parent?.Parent?.ScheduleSave();
    }

    partial void OnIzabranoChanged(bool value) => Parent?.Parent?.ScheduleSave();
}

public partial class MatricaRed : ObservableObject
{
    public Guid Id { get; } = Guid.NewGuid();

    [ObservableProperty] private MaterialGroup? _grupa;
    [ObservableProperty] private MaterialItem? _materijal;
    [ObservableProperty] private Shade? _selektovanaNijansa;
    [ObservableProperty] private bool _isParanRed;
    [ObservableProperty] private bool _prikaziNijansu;
    [ObservableProperty] private decimal _vecNaruceno;
    [ObservableProperty] private decimal _preostaloZaPrijem;

    [ObservableProperty] private string? _linkSuggestion;
    internal MaterialItem? Candidate { get; set; }

    [RelayCommand]
    private void ConfirmLink() => Parent.ConfirmMaterial(this);

    public string VecNarucenoText
    {
        get
        {
            if (Materijal == null && Celije.Any(c => c.Cena.HasValue || c.Izabrano))
                return "Izaberite grupu i materijal";
            var unit = Materijal?.Unit ?? string.Empty;
            if (VecNaruceno > 0)
            {
                var naruceno = $"{VecNaruceno:0.##} {unit}".Trim();
                return PreostaloZaPrijem > 0
                    ? $"{naruceno} ({PreostaloZaPrijem:0.##} preostalo)"
                    : naruceno;
            }

            return Predlog > 0
                ? $"{Predlog:0.##} {unit} (predlog)"
                : $"0 {unit}".Trim();
        }
    }

    public ObservableCollection<MaterialItem> FiltriraniMaterijali { get; } = new();
    public ObservableCollection<Shade> DostupneNijanse { get; } = new();
    public ObservableCollection<CenaCelija> Celije { get; } = new();
    public MatricaCenaViewModel Parent { get; init; } = null!;

    internal void RefreshOfferText() => OnPropertyChanged(nameof(VecNarucenoText));
    private bool _isUpdating;

    partial void OnGrupaChanging(MaterialGroup? value)
    {
        if (Grupa?.Id != value?.Id) Parent?.ResetOffers(this);
    }

    partial void OnGrupaChanged(MaterialGroup? oldValue, MaterialGroup? value)
    {
        if (oldValue?.Id == value?.Id) return;
        OsveziFiltriraneMaterijale();
        if (Materijal != null && Materijal.GroupId != value?.Id)
        {
            Materijal = null;
            SelektovanaNijansa = null;
        }
        OsveziNijanse(value);
        Parent?.ScheduleSave();
    }

    private decimal _predlog;
    internal decimal Predlog
    {
        get => _predlog;
        set
        {
            if (_predlog == value) return;
            _predlog = value;
            OnPropertyChanged(nameof(VecNarucenoText));
        }
    }
    partial void OnMaterijalChanging(MaterialItem? value)
    {
        if (Materijal?.Id == value?.Id) return;
        Parent?.ResetOffers(this);
        Predlog = 0;
    }

    partial void OnMaterijalChanged(MaterialItem? value)
    {
        OnPropertyChanged(nameof(VecNarucenoText));
        Parent?.ScheduleSave();
    }

    partial void OnVecNarucenoChanged(decimal value) => OnPropertyChanged(nameof(VecNarucenoText));
    partial void OnPreostaloZaPrijemChanged(decimal value) => OnPropertyChanged(nameof(VecNarucenoText));

    partial void OnSelektovanaNijansaChanging(Shade? value)
    {
        if (!string.Equals(SelektovanaNijansa?.Name ?? string.Empty, value?.Name ?? string.Empty, StringComparison.OrdinalIgnoreCase))
            Predlog = 0;
    }

    partial void OnSelektovanaNijansaChanged(Shade? value) => Parent?.ScheduleSave();

    private void OsveziNijanse(MaterialGroup? grupa)
    {
        DostupneNijanse.Clear();
        SelektovanaNijansa = null;
        PrikaziNijansu = false;

        if (grupa == null || Parent == null) return;

        if (SeedData.GroupsWithShades.Contains(grupa.Name))
        {
            PrikaziNijansu = true;
            foreach (var nijansa in Parent.AllShades)
            {
                DostupneNijanse.Add(nijansa);
            }
        }
    }

    public void OsveziFiltriraneMaterijale()
    {
        FiltriraniMaterijali.Clear();
        if (Parent == null || Grupa == null) return;
        foreach (var mat in Parent.AllMaterials.Where(m => m.GroupId == Grupa.Id))
        {
            FiltriraniMaterijali.Add(mat);
        }
    }

    [RelayCommand]
    private void ObrisiRed() => Parent?.ObrisiRed(this);

    public void OsveziCene()
    {
        if (_isUpdating) return;
        _isUpdating = true;
        try
        {
            var validne = Celije.Where(c => c.Cena > 0).ToList();
            foreach (var c in Celije) c.NajboljaCena = false;
            if (validne.Count == 0) return;
            var min = validne.Min(c => c.Cena!.Value);
            foreach (var c in validne.Where(c => c.Cena!.Value == min)) c.NajboljaCena = true;
        }
        finally { _isUpdating = false; }
    }
}

public partial class SupplierHeaderVm : ObservableObject
{
    public SupplierColumn Supplier { get; }
    public MatricaCenaViewModel Parent { get; }

    [ObservableProperty] private string _name;

    public SupplierHeaderVm(SupplierColumn supplier, MatricaCenaViewModel parent)
    {
        Supplier = supplier;
        Parent = parent;
        _name = supplier.Name;
    }

    partial void OnNameChanged(string value) => Supplier.Name = value;

    [RelayCommand]
    private void ResetujIzbor() => Parent.ResetujIzborDobavljaca(Supplier.Id);

    [RelayCommand]
    private void Obrisi() => Parent.ObrisiDobavljaca(Supplier);
}

public partial class MatricaCenaViewModel : TabViewModelBase
{
    private readonly IMaterialCatalogService _catalog;
    private readonly ISupplierService _supplierService;
    private readonly IShadeCatalogService _shadeService;
    private readonly IPriceMatrixService _priceMatrixService;
    private readonly IProcurementOrderService _orders;

    private readonly Guid _matrixId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private bool _isLoading;
    private bool _batchSelection;
    private IReadOnlyList<PurchaseOrder> _history = Array.Empty<PurchaseOrder>();

    private void UpdateSuggestion(MatricaRed row)
    {
        MaterialItem? candidate = null;
        if (row.Materijal == null)
        {
            var chosen = row.Celije.Where(c => c.Izabrano && c.Cena > 0).ToArray();
            if (chosen.Length == 1)
            {
                var offer = chosen[0];
                var supplier = Suppliers.FirstOrDefault(s => s.Supplier.Id == offer.SupplierId)?.Name;
                if (!string.IsNullOrWhiteSpace(supplier) && Suppliers.Count(s => s.Name == supplier) == 1)
                {
                    // Older orders used the offer as a line total. Never accept a match silently.
                    var ids = _history.Where(o => o.SupplierName == supplier).SelectMany(o => o.Lines)
                        .Where(l => l.OrderedQty > 0 && (l.UnitPrice == offer.Cena || l.UnitPrice * l.OrderedQty == offer.Cena))
                        .Select(l => l.MaterialId).Distinct().Take(2).ToArray();
                    if (ids.Length == 1 && ids[0] != Guid.Empty)
                        candidate = AllMaterials.FirstOrDefault(m => m.Id == ids[0] && m.IsActive &&
                            (row.Grupa == null || row.Grupa.Id == m.GroupId) &&
                            Groups.Any(g => g.Id == m.GroupId && !SeedData.GroupsWithShades.Contains(g.Name)));
                }
            }
        }
        row.Candidate = candidate;
        row.LinkSuggestion = candidate == null ? null : $"Poveži: {candidate.Name} ({candidate.Unit})";
    }

    internal void ResetOffers(MatricaRed row)
    {
        // Refresh can temporarily clear WPF selections. Explicit link recovery also keeps offers.
        if (_isLoading || _batchSelection) return;
        _batchSelection = true;
        try
        {
            row.Predlog = row.VecNaruceno = row.PreostaloZaPrijem = 0;
            foreach (var cell in row.Celije)
            {
                cell.Izabrano = false;
                cell.Cena = null;
                cell.NajboljaCena = false;
            }
        }
        finally { _batchSelection = false; }
    }

    internal void ConfirmMaterial(MatricaRed row)
    {
        if (_isLoading || !Redovi.Contains(row)) return;
        var item = row.Candidate;
        UpdateSuggestion(row);
        if (item == null || row.Candidate != item) return;
        _batchSelection = true;
        try
        {
            row.Grupa = Groups.First(g => g.Id == item.GroupId);
            row.Materijal = item;
        }
        finally { _batchSelection = false; }
        ScheduleSave();
    }
    private Task _initializationTask = Task.CompletedTask;

    public ObservableCollection<MaterialGroup> Groups { get; } = new();
    public ObservableCollection<MaterialItem> AllMaterials { get; } = new();
    public ObservableCollection<Shade> AllShades { get; } = new();
    public ObservableCollection<SupplierHeaderVm> Suppliers { get; } = new();
    public ObservableCollection<MatricaRed> Redovi { get; } = new();

    [ObservableProperty] private string _noviDobavljacText = string.Empty;
    [ObservableProperty] private string _statusMessage = string.Empty;

    public event Action<List<BasketItem>>? KreirajNabavkuRequested;

    public MatricaCenaViewModel(
        IMaterialCatalogService catalog,
        ISupplierService supplierService,
        IShadeCatalogService shadeService,
        IPriceMatrixService priceMatrixService,
        IProcurementOrderService orders)
    {
        Title = "📊 Poređenje cena";
        _catalog = catalog;
        _supplierService = supplierService;
        _shadeService = shadeService;
        _priceMatrixService = priceMatrixService;
        _orders = orders;
        _initializationTask = InitAsync();
    }

    public override async Task RefreshAsync()
    {
        // Osvežavamo šifarnike, ali ne učitavamo ponovo nacrt matrice
        // kako ne bismo pregazili cene i izmene koje korisnik trenutno unosi.
        var groups = (await _catalog.GetGroupsAsync()).ToArray();
        var materials = (await _catalog.GetMaterialsAsync()).Where(m => m.IsActive).ToArray();
        var shades = (await _shadeService.GetShadesAsync()).ToArray();
        var currentSuppliers = await _supplierService.GetSuppliersAsync();

        // WPF clears TwoWay SelectedItem synchronously when its source is reset.
        // Snapshot after all awaits and before the first collection change.
        var selections = Redovi.Select(row => new
        {
            Row = row, GroupId = row.Grupa?.Id, MaterialId = row.Materijal?.Id,
            ShadeName = row.SelektovanaNijansa?.Name, row.Predlog
        }).ToArray();
        var wasLoading = _isLoading;
        _isLoading = true;
        try
        {
            Groups.Clear();
            AllMaterials.Clear();
            AllShades.Clear();
            foreach (var material in materials) AllMaterials.Add(material);
            foreach (var shade in shades) AllShades.Add(shade);
            foreach (var group in groups) Groups.Add(group);

            foreach (var saved in selections)
            {
                var row = saved.Row;
                var material = materials.FirstOrDefault(m => m.Id == saved.MaterialId);
                row.Grupa = null;
                row.Grupa = groups.FirstOrDefault(g => g.Id == (material?.GroupId ?? saved.GroupId));
                row.Materijal = row.FiltriraniMaterijali.FirstOrDefault(m => m.Id == saved.MaterialId);
                row.SelektovanaNijansa = row.DostupneNijanse.FirstOrDefault(s => s.Name == saved.ShadeName);
                if (row.Materijal != null && row.SelektovanaNijansa?.Name == saved.ShadeName)
                    row.Predlog = saved.Predlog;
            }
        }
        finally { _isLoading = wasLoading; }
        CheckOfferLinks();

        foreach (var header in Suppliers)
        {
            var latest = currentSuppliers.FirstOrDefault(s => s.Id == header.Supplier.Id);
            if (latest != null) header.Name = latest.Name;
        }

        await OsveziVecNarucenoAsync();
    }

    private async Task OsveziVecNarucenoAsync()
    {
        var orders = await _orders.GetOrdersAsync();
        _history = orders.ToArray();
        CheckOfferLinks();
        foreach (var row in Redovi)
        {
            if (row.Materijal == null)
            {
                row.VecNaruceno = 0;
                row.PreostaloZaPrijem = 0;
                continue;
            }

            var shade = row.SelektovanaNijansa?.Name ?? row.Materijal.Shade ?? string.Empty;
            var matchingLines = orders
                .Where(order => order.Status != "Zatvorena")
                .SelectMany(order => order.Lines)
                .Where(line => line.MaterialId == row.Materijal.Id
                    && string.Equals(line.Shade ?? string.Empty, shade, StringComparison.OrdinalIgnoreCase))
                .ToList();
            row.VecNaruceno = matchingLines.Sum(line => line.OrderedQty);
            row.PreostaloZaPrijem = matchingLines.Sum(line => line.RemainingQty);
        }
    }

    private async Task InitAsync()
    {
        try
        {
            _isLoading = true;
            
            Groups.Clear();
            foreach (var g in await _catalog.GetGroupsAsync()) Groups.Add(g);

            AllMaterials.Clear();
            foreach (var m in (await _catalog.GetMaterialsAsync()).Where(m => m.IsActive)) AllMaterials.Add(m);

            AllShades.Clear();
            foreach (var s in await _shadeService.GetShadesAsync()) AllShades.Add(s);

            var (savedRows, savedSuppliers) = await _priceMatrixService.LoadDraftAsync(_matrixId);
            
            if (savedSuppliers != null && savedSuppliers.Count > 0)
            {
                Suppliers.Clear();
                foreach (var s in savedSuppliers) Suppliers.Add(new SupplierHeaderVm(s, this));
            }
            else
            {
                Suppliers.Clear();
                foreach (var s in await _supplierService.GetSuppliersAsync()) Suppliers.Add(new SupplierHeaderVm(s, this));
            }

            Redovi.Clear();
            if (savedRows != null && savedRows.Count > 0)
            {
                foreach (var row in savedRows)
                {
                    var red = new MatricaRed
                    {
                        Parent = this,
                        Grupa = Groups.FirstOrDefault(g => g.Id == (AllMaterials.FirstOrDefault(m => m.Id == row.MaterialId)?.GroupId ?? row.GroupId))
                    };
                    if (row.MaterialId.HasValue)
                    {
                        red.Materijal = AllMaterials.FirstOrDefault(m => m.Id == row.MaterialId.Value);
                    }
                    red.Predlog = row.PlannedQty;
                    red.IsParanRed = Redovi.Count % 2 == 1;
                    Redovi.Add(red);
                    PopuniCelijeZaRed(red);
                    foreach (var cell in row.Offers.Values)
                    {
                        var targetCell = red.Celije.FirstOrDefault(c => c.SupplierId == cell.SupplierId);
                        if (targetCell != null)
                        {
                            targetCell.Cena = cell.Price;
                            targetCell.Izabrano = cell.IsSelected;
                        }
                    }
                }
            }
            else
            {
                for (int i = 0; i < 10; i++) DodajRed();
            }
            
            CheckOfferLinks();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Greška: {ex.Message}");
        }
        finally
        {
            _isLoading = false;
        }

        await OsveziVecNarucenoAsync();
    }

    public async void ScheduleSave()
    {
        if (_isLoading || _batchSelection) return;
        try { await SaveAsync(); }
        catch (Exception ex) { StatusMessage = $"Matrica nije sačuvana. {ex.Message}"; }
    }

    [RelayCommand]
    private void IzaberiNajnize()
    {
        int selected = 0, changed = 0, missing = 0;
        _batchSelection = true;
        try
        {
            foreach (var row in Redovi)
            {
                if (row.Materijal?.IsActive == false) continue;
                row.OsveziCene();
                var best = row.Celije.Where(c => c.Cena > 0)
                    .OrderBy(c => c.Cena).ThenByDescending(c => c.Izabrano).FirstOrDefault();
                if (best == null) continue;
                selected++;
                if (row.Materijal == null) missing++;
                if (row.Celije.Any(c => c.Izabrano != (c == best))) changed++;
                foreach (var cell in row.Celije) cell.Izabrano = cell == best;
            }
        }
        finally { _batchSelection = false; }
        StatusMessage = selected == 0
            ? "Unesite bar jednu cenu veću od nule."
            : changed == 0 ? $"Najniže cene su već označene u {selected} redova."
            : $"Označene najniže cene u {selected} redova. Promenjeno redova: {changed}.";
        if (missing > 0) StatusMessage += $" Pre nabavke izaberite materijal u još {missing} redova.";
        if (changed > 0) ScheduleSave();
    }

    private bool CheckOfferLinks()
    {
        const string warning = "Cene bez materijala u redu ";
        foreach (var row in Redovi) { UpdateSuggestion(row); row.RefreshOfferText(); }
        var invalid = Redovi.FirstOrDefault(r => r.Materijal == null && r.Celije.Any(c => c.Cena.HasValue || c.Izabrano));
        if (invalid != null)
        {
            StatusMessage = $"{warning}{Redovi.IndexOf(invalid) + 1}. Proverite predlog iz porudžbina ili izaberite grupu i materijal. Čuvanje čeka povezivanje svih cena.";
            return false;
        }
        if (StatusMessage.StartsWith(warning, StringComparison.Ordinal)) StatusMessage = string.Empty;
        return true;
    }

    private async Task SaveAsync()
    {
        if (_isLoading || !CheckOfferLinks()) return;
        
        var rows = new List<PriceMatrixRow>();
        foreach (var r in Redovi)
        {
            var row = new PriceMatrixRow
            {
                GroupId = r.Grupa?.Id,
                MaterialId = r.Materijal?.Id,
                PlannedQty = r.Predlog
            };
            
            foreach (var c in r.Celije)
            {
                row.Offers[c.SupplierId] = new SupplierOfferCell
                {
                    RowId = r.Id,
                    SupplierId = c.SupplierId,
                    Price = c.Cena,
                    IsSelected = c.Izabrano
                };
            }
            
            rows.Add(row);
        }

        var suppliers = Suppliers.Select(s => s.Supplier).ToList();
        await _priceMatrixService.SaveDraftAsync(_matrixId, rows, suppliers);
    }

    [RelayCommand]
    private async Task DodajDobavljacaAsync()
    {
        var ime = string.IsNullOrWhiteSpace(NoviDobavljacText) ? $"Dobavljač {Suppliers.Count + 1}" : NoviDobavljacText.Trim();
        var novi = await _supplierService.AddSupplierAsync(ime);
        Suppliers.Add(new SupplierHeaderVm(novi, this));
        OsveziCelije();
        NoviDobavljacText = string.Empty;
        await SaveAsync();
    }

    [RelayCommand]
    private async Task DodajRedAsync()
    {
        var red = new MatricaRed { Parent = this };
        if (Redovi.Count > 0) red.Grupa = Redovi.Last().Grupa;
        red.IsParanRed = Redovi.Count % 2 == 1;
        Redovi.Add(red);
        red.OsveziFiltriraneMaterijale();
        PopuniCelijeZaRed(red);
        await SaveAsync();
    }

    public void DodajRed()
    {
        var red = new MatricaRed { Parent = this };
        if (Redovi.Count > 0) red.Grupa = Redovi.Last().Grupa;
        red.IsParanRed = Redovi.Count % 2 == 1;
        Redovi.Add(red);
        red.OsveziFiltriraneMaterijale();
        PopuniCelijeZaRed(red);
        _ = SaveAsync();
    }

    public void ResetujIzborDobavljaca(Guid supplierId)
    {
        foreach (var red in Redovi)
        {
            var celija = red.Celije.FirstOrDefault(c => c.SupplierId == supplierId);
            if (celija != null) celija.Izabrano = false;
        }

        var naziv = Suppliers.FirstOrDefault(s => s.Supplier.Id == supplierId)?.Name ?? "dobavljača";
        StatusMessage = $"Poništeni su svi izbori za: {naziv}. Cene su sačuvane.";
        _ = SaveAsync();
    }

    public void ObrisiRed(MatricaRed red)
    {
        if (!Redovi.Contains(red)) return;

        var naziv = red.Materijal?.Name;
        Redovi.Remove(red);

        // Osveži naizmenične boje redova nakon brisanja.
        for (int i = 0; i < Redovi.Count; i++)
            Redovi[i].IsParanRed = i % 2 == 1;

        StatusMessage = string.IsNullOrWhiteSpace(naziv)
            ? "Red je obrisan."
            : $"Red sa materijalom „{naziv}“ je obrisan.";

        _ = SaveAsync();
    }

    public void ObrisiDobavljaca(SupplierColumn supplier)
    {
        var header = Suppliers.FirstOrDefault(h => h.Supplier.Id == supplier.Id);
        if (header != null) Suppliers.Remove(header);
        OsveziCelije();
        _ = SaveAsync();
    }

    private void OsveziCelije()
    {
        foreach (var red in Redovi) PopuniCelijeZaRed(red);
    }

    private void PopuniCelijeZaRed(MatricaRed red)
    {
        for (int i = red.Celije.Count - 1; i >= 0; i--)
        {
            if (!Suppliers.Any(s => s.Supplier.Id == red.Celije[i].SupplierId)) red.Celije.RemoveAt(i);
        }
        foreach (var s in Suppliers)
        {
            if (!red.Celije.Any(c => c.SupplierId == s.Supplier.Id))
                red.Celije.Add(new CenaCelija { SupplierId = s.Supplier.Id, Parent = red });
        }
    }

    internal async Task PripremiAsync(IEnumerable<WarningVm> predlozi)
    {
        int dodato = 0, postojece = 0, preskoceno = 0;
        if (_isLoading) { StatusMessage = "Matrica se učitava. Pokušajte ponovo."; return; }
        _batchSelection = true;
        try
        {
            foreach (var row in Redovi) row.Predlog = 0;
            foreach (var p in predlozi.Where(p => p.PredlogZaNabavku > 0)
                         .DistinctBy(p => (p.MaterialId, p.Nijansa)))
            {
                var mat = AllMaterials.FirstOrDefault(m => m.Id == p.MaterialId && m.IsActive);
                var grupa = Groups.FirstOrDefault(g => g.Id == mat?.GroupId);
                if (mat == null || grupa == null) { preskoceno++; continue; }
                var row = Redovi.FirstOrDefault(r => r.Materijal?.Id == mat.Id &&
                    (r.SelektovanaNijansa?.Name ?? mat.Shade ?? "") == p.Nijansa);
                if (row == null)
                {
                    row = Redovi.FirstOrDefault(r => r.Grupa == null && r.Materijal == null &&
                        r.SelektovanaNijansa == null && r.Celije.All(c => c.Cena == null && !c.Izabrano));
                    if (row == null)
                    {
                        row = new MatricaRed { Parent = this, IsParanRed = Redovi.Count % 2 == 1 };
                        PopuniCelijeZaRed(row);
                        Redovi.Add(row);
                    }
                    row.Grupa = grupa;
                    row.Materijal = mat;
                    dodato++;
                }
                else postojece++;
                if (row.SelektovanaNijansa == null && !string.IsNullOrEmpty(p.Nijansa))
                    row.SelektovanaNijansa = row.DostupneNijanse.FirstOrDefault(n => n.Name == p.Nijansa);
                row.Predlog = p.PredlogZaNabavku;
            }
        }
        finally { _batchSelection = false; }
        if (dodato + postojece > 0) await SaveAsync();
        StatusMessage = dodato + postojece + preskoceno == 0 ? "Trenutno nema predloga za nabavku."
            : $"Dodato {dodato}, već u matrici {postojece}, preskočeno {preskoceno}. Proverite izbore pre prenosa.";
    }

    public async Task DodajStavkuIzUpozorenjaAsync(Guid materialId, string materialName, string shade, decimal kolicina, string jedinica)
    {
        // Sačekaj inicijalno učitavanje kataloga i nacrta matrice pre dodavanja stavke.
        await _initializationTask;
        var mat = AllMaterials.FirstOrDefault(m => m.Id == materialId && m.IsActive)
            ?? AllMaterials.FirstOrDefault(m => m.Name == materialName && m.IsActive);
        if (mat == null)
        {
            StatusMessage = $"Materijal „{materialName}“ nije pronađen ili nije aktivan u katalogu.";
            return;
        }

        var grupa = Groups.FirstOrDefault(g => g.Id == mat.GroupId);
        if (grupa == null)
        {
            StatusMessage = $"Grupa za materijal „{mat.Name}“ nije pronađena.";
            return;
        }

        var trazenaNijansa = shade ?? string.Empty;
        var red = Redovi.FirstOrDefault(r =>
            r.Materijal?.Id == mat.Id &&
            (r.SelektovanaNijansa?.Name ?? r.Materijal.Shade ?? string.Empty) == trazenaNijansa);

        // Ako je materijal već u matrici, ažuriramo njegov predlog umesto da pravimo duplikat.
        if (red == null)
        {
            red = Redovi.FirstOrDefault(r => r.Materijal == null && r.Celije.All(c => !c.Cena.HasValue && !c.Izabrano));
            if (red == null)
            {
                DodajRed();
                red = Redovi.Last();
            }

            red.Grupa = grupa;
            red.Materijal = mat;
        }

        if (!string.IsNullOrEmpty(trazenaNijansa))
        {
            var nijansa = AllShades.FirstOrDefault(s => s.Name == trazenaNijansa);
            if (nijansa != null)
                red.SelektovanaNijansa = nijansa;
        }

        red.Predlog = Math.Max(0m, kolicina);
        await SaveAsync();
        StatusMessage = $"✓ {mat.Name}: preporučena količina {red.Predlog:0.##} {mat.Unit} preneta u Matricu cena.";
    }

    [RelayCommand]
    private async Task KreirajNabavkuAsync()
    {
        if (_isLoading || !CheckOfferLinks()) return;
        await SaveAsync();

        var stavke = new List<BasketItem>();
        var neispravne = 0;

        foreach (var red in Redovi)
        {
            if (red.Materijal == null) continue;

            foreach (var celija in red.Celije.Where(c => c.Izabrano))
            {
                var dobavljac = Suppliers.FirstOrDefault(s => s.Supplier.Id == celija.SupplierId);
                if (dobavljac == null || !celija.Cena.HasValue || celija.Cena.Value <= 0)
                {
                    neispravne++;
                    continue;
                }

                stavke.Add(new BasketItem
                {
                    MaterialId = red.Materijal.Id,
                    Draft = new StockTransaction
                    {
                        Tip = TransactionType.Ulaz,
                        Datum = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                        Dobavljac = dobavljac.Name,
                        Kategorija = Groups.FirstOrDefault(g => g.Id == red.Materijal.GroupId)?.Name ?? string.Empty,
                        Materijal = red.Materijal.Name,
                        Nijansa = red.SelektovanaNijansa?.Name ?? red.Materijal.Shade ?? string.Empty,
                        Jedinica = red.Materijal.Unit,
                        Kolicina = red.Celije.Count(c => c.Izabrano) == 1 ? red.Predlog : 0,
                        Cena = celija.Cena.Value,
                        CenaPoJedinici = celija.Cena.Value
                    }
                });
            }
        }

        if (stavke.Count == 0)
        {
            StatusMessage = "Označite bar jednu ponudu sa izabranim materijalom i unetom cenom.";
            return;
        }

        StatusMessage = neispravne > 0
            ? $"Preneto {stavke.Count} stavki. Preskočeno neispravnih ponuda: {neispravne}."
            : $"Preneto {stavke.Count} stavki u Nabavke.";
        KreirajNabavkuRequested?.Invoke(stavke);
    }

    [RelayCommand]
    private async Task SacuvajMatricuAsync()
    {
        await SaveAsync();
    }
}
