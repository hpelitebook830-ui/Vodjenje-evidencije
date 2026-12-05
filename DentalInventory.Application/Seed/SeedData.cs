using DentalInventory.Domain;

namespace DentalInventory.Application.Seed;

/// <summary>
/// Svi podrazumevani podaci — direktan prevod Python konstanti.
/// Koristi se samo pri prvom pokretanju (kada JSON fajlovi ne postoje).
/// </summary>
public static class SeedData
{
    // ── Prevod PODRAZUME_VANE_KATEGORIJE ──
    public static readonly (string Name, string Unit)[] DefaultGroups =
    {
        ("Anestetici", "ampula"),
        ("Fiziološki rastvor / irigansi", "ml"),
        ("Kompoziti", "g"),
        ("Amalgami", "g"),
        ("Konci / šavni materijal", "kom"),
        ("Endodontski materijal", "kom"),
        ("Potrošni materijal", "kom"),
        ("Instrumenti", "kom"),
        ("Ostalo", "kom"),
    };

    // ── Prevod KATEGORIJE_SA_NIJANSAMA ──
    public static readonly HashSet<string> GroupsWithShades =
        new(StringComparer.OrdinalIgnoreCase) { "Kompoziti", "Amalgami" };

    // ── Prevod PODRAZUME_VANE_NIJANSE ──
    public static readonly string[] DefaultShades =
    {
        "A1", "A2", "A3", "A3.5", "A4",
        "B1", "B2", "B3", "B4",
        "C1", "C2", "C3", "C4",
        "D2", "D3", "D4"
    };

    // ── Prevod PODRAZUME_VANI_KATALOG ──
    // (Naziv, Kategorija, Jedinica, MinZaliha)
    public static readonly (string Name, string Group, string Unit, decimal MinStock)[] DefaultMaterials =
    {
        ("Ultracain DS 4%",          "Anestetici",                       "ampula", 20),
        ("Ultracain DS Forte",       "Anestetici",                       "ampula", 10),
        ("Septanest 4%",             "Anestetici",                       "ampula", 20),
        ("Scandonest 3%",            "Anestetici",                       "ampula", 10),
        ("Xylonor 2%",               "Anestetici",                       "ampula", 10),
        ("Fiziološki rastvor 0.9%",  "Fiziološki rastvor / irigansi",    "ml",     500),
        ("NaOCl 3%",                 "Fiziološki rastvor / irigansi",    "ml",     200),
        ("NaOCl 5.25%",              "Fiziološki rastvor / irigansi",    "ml",     200),
        ("EDTA 17%",                 "Fiziološki rastvor / irigansi",    "ml",     100),
        ("Hlorheksidin 2%",          "Fiziološki rastvor / irigansi",    "ml",     100),
        ("GC Gradia",                "Kompoziti",                        "g",      5),
        ("Filtek Z250",              "Kompoziti",                        "g",      5),
        ("Filtek Z350 XT",           "Kompoziti",                        "g",      5),
        ("Tetric EvoCeram",          "Kompoziti",                        "g",      5),
        ("Tokuyama Sigma",           "Kompoziti",                        "g",      5),
        ("Charisma",                 "Kompoziti",                        "g",      5),
        ("Amalgam Dispersalloy",     "Amalgami",                         "g",      10),
        ("Amalgam Tytin",            "Amalgami",                         "g",      10),
        ("Resorpcioni konac 4-0",    "Konci / šavni materijal",          "kom",    5),
        ("Neresorpcioni konac 3-0",  "Konci / šavni materijal",          "kom",    5),
        ("Neresorpcioni konac 5-0",  "Konci / šavni materijal",          "kom",    5),
        ("Gutaperka 25",             "Endodontski materijal",            "kom",    20),
        ("Gutaperka 30",             "Endodontski materijal",            "kom",    20),
        ("Endo papirni 25",          "Endodontski materijal",            "kom",    20),
        ("Endo papirni 30",          "Endodontski materijal",            "kom",    20),
        ("AH Plus",                  "Endodontski materijal",            "g",      2),
        ("Rukavice (M)",             "Potrošni materijal",               "kom",    200),
        ("Rukavice (L)",             "Potrošni materijal",               "kom",    200),
        ("Maske",                    "Potrošni materijal",               "kom",    100),
        ("Vata",                     "Potrošni materijal",               "kom",    100),
        ("Salivete",                 "Potrošni materijal",               "kom",    100),
        ("Igle za anesteziju",       "Potrošni materijal",               "kom",    50),
    };
}