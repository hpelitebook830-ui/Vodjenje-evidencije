# DentalInventory 6.0 — audit arhitekture i priprema paketa

Polazna tačka: GitHub feature/dentalinventory-5.3, 86e6fa71a7774e2c9ce73ae78c87e7624d2f0082. Bez izmena main ili release tagova. Ovo je faza **IMPLEMENTED / OPEN** nakon tehničke provere; nema aktivacije novog updater-a.

## Audit postojećeg koda

Pregled stabla, projektnih referenci, ViewModel-a, Windows launchera, oba mehanizma skladištenja, backup režima i postojeće infrastrukture za update i workflow-ova:

| Modul | Zatečeno stanje i odluka |
|---|---|
| Domain / Application | Odvojeni projekti; već postoje posebni ViewModel-i za početnu, katalog, matricu cena, nabavku, prijem, trošenje, stanje i istoriju. Ne menjati poslovnu logiku radi prepakivanja. |
| Shell / UI | MainWindow i dalje koordinira prikaz, sidebar i više funkcionalnih celina. Sidebar akcije i hover motion već su izdvojeni. Ujednačiti geometriju pre novih izdvajanja. |
| Themes | ThemeManager i dinamički resursi; menijske površine izuzete sa NoTheme. |
| Database | API i launcher dele Program.cs; u Preview režimu koriste privatni klaster na 5434, API 5179. 5433 rezervisan. Launcher pokreće WPF klijent i klaster. |
| Warehouse / Catalog | Postojeći API, ServerCatalog, PreviewStock i WarehousePage; ne uvoditi paralelne modele niti menjati poslovni tok. Dalje izdvajanje velikih klasa planirati uz postojeće regresione testove. |
| Reports | Postoji 5.3 Excel exporter. Nije dokaz da je kompletna izveštajna funkcionalnost preneta u 6.0. |
| Backup | DentalInventory.Backup; PostgreSQL dump, provera, manifest, izolovani restore prošli na 86e6fa7. Produkcijski restore i odvojena zaštićena kopija nisu završeni. |
| Legacy updater | GitHubReleaseUpdateService koristi /releases/latest i generičku oznaku paketa. SHA-256 objavljen uz ZIP ne dokazuje autentičnost sam po sebi. UpdateInstaller prepisuje fajlove na mestu, rollback kopira stare fajlove, potvrda se zasniva na prikazu prozora, ne na kompatibilnosti PostgreSQL šeme. Legacy CLI i release workflow ostaju nepromenjeni. |
| Preview updater | PreviewUpdateUnavailable i dalje blokira 5.3 tok. Nova priprema paketa je samostalan, testiran API, nije pozivljiva iz menija ili postojećeg CLI-ja. |

## Nova komponenta (neaktivna)

PreviewReleaseManifest proverava originalne UTF-8 bajtove detached RSA-PSS/SHA-256 potpisom sa najmanje 3072-bitnim poverljivim javnim ključem koji se prosleđuje iz buduće lokalne trust konfiguracije. Manifest nije samopouzdani ključ. Striktna polja: schema=1, product=DentalInventory6, channel=preview, architecture=win-x64, version=6.x.y (tri komponente), packageBytes, sha256. Poređenje sa prosleđenom verifikovanom instaliranom verzijom odbija istu i nižu verziju. Za buduće aktiviranje treba obezbediti pouzdan izvor instalirane verzije, rotaciju ključa i anti-rollback politiku.

PreviewPackageStager:
- Produkcijska fabrika bira %LOCALAPPDATA%/DentalInventory6-Program/Application, ne folder izmene koji bira korisnik; test seam ima izolovane korene.
- Odbija preklapanje korena sa DentalInventory6-Preview i DentalInventory, reparse tačke, postojeću ciljnu verziju. Verzija je broj, ne proizvoljna putanja.
- Zadržava potpisani manifest, potpis i kopiju originalnog ZIP-a. Proverava veličinu i SHA-256 tokom kopiranja; raspakuje iz iste otvorene proverene kopije.
- Odbija putanje van programskog rasporeda, duplikate bez obzira na velika/mala slova, konflikte folder/fajl, Windows posebna imena, linkove/reparse, korisničke podatke, prekoračeni broj i veličinu stavki. Zahteva server/DentalInventory6.exe, server/desktop/DentalInventory.WPF.exe i POKRENI-TRAJNU-PROBU.cmd.
- Piše nove fajlove sa CreateNew, flush; završeni kandidat objavljuje preimenovanjem unutar istog direktorijuma. Ne briše stare verzije ni nedovršene .pending-* transakcije.
- Ne postoji aktivni pokazivač, start procesa, migracija, backup gate, niti rollback aktivirane verzije u ovoj fazi. Nema izmene originalnih programa ili korisničkih fajlova.

Očekivani raspored kandidata:

```
%LOCALAPPDATA%/DentalInventory6-Program/
  Application/
    .pending-<id>/               privremeno, nije spremno
    6.0.1/
      package.zip
      release-manifest.json
      release-manifest.sig
      payload/
        POKRENI-TRAJNU-PROBU.cmd
        server/
          DentalInventory6.exe
          desktop/DentalInventory.WPF.exe
%LOCALAPPDATA%/DentalInventory6-Preview/   postojeći podaci, netaknuti
%LOCALAPPDATA%/DentalInventory/            postojeći 5.3 podaci, netaknuti
```

## Verifikacija

Novi regresioni testovi koriste isključivo privremene direktorijume i testni RSA ključ. Pokrivaju verifikaciju potpisa, ispravnu pripremu, odvojenost korisničkih podataka, odbijanje postojeće verzije, pogrešnog kanala/verzije/arhitekture i hash-a, ZIP traversal, rezervisana imena, sukob putanja, nedostajući launcher, otkazivanje i preklapanje korena. WPF izolovani katalog-check meri kompaktne krugove 48x48 i 208x48 pri hover-u, proverava reset i nepromenjene ostale stavke.

## Pre aktiviranja (obavezno)

1. Nezavisan trust root i potpisivanje stvarnog Preview release-a (bez privatnog ključa u repozitorijumu), tačno verzionisanje launcher-a, kanala i kompatibilnih modula. Pre aktiviranja ponovo verifikovati potpis, ZIP i svaki raspakovani fajl u odnosu na potpisanu arhivu; ne oslanjati se na sam naziv foldera.
2. Trajni transakcioni dnevnik i aktivni pokazivač sa crash recovery testovima; ne uklanjati prethodni kandidat automatski. Postojeći ZIP launcher ostaje način ručnog pokretanja dok se migracija na verzionisani launcher posebno ne odobri.
3. Jedna ekskluzivna sesija koja obuhvata zaustavljanje aplikacije i PostgreSQL-a, provereni backup pre aktivacije i proveru da ne postoji nov upis između kopije i prebacivanja.
4. Politika kompatibilnosti verzije šeme, verifikacija baze, kontrolisane migracije i health check pre prihvatanja upisa. Rollback koda samo kad je kompatibilan sa šemom; ne vraćati staru bazu preko novih upisa.
5. Testirati nestanak struje, pun disk, zauzeti servis, oštećenje sadržaja posle staging-a, prekid i oporavak. Ova faza nije dokaz zaštite od kvara diska ili kompromitovanog istog korisničkog naloga; reparse provere nisu zamena za OS dozvole i izolovani izvršni proces. Obezbediti nezavisnu kopiju i test restauriranja u nov klaster.
6. Tek posle potvrde integrisati status verzije i dostupnost update-a u UI; ne koristiti postojeći 5.3 GitHub release kanal.
