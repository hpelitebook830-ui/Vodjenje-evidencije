# DentalInventory 6.0 — bezbednost ažuriranja i podataka

Status: **OPEN — backup i izolovani restore provereni na 86e6fa7; automatsko ažuriranje nije omogućeno.**

## Zatečeno stanje (634ff36)

- 6.0 pokreće privatni PostgreSQL klaster u `%LOCALAPPDATA%\DentalInventory6-Preview\cluster`, port 5434; API je na 5179. Port 5433 pripada DentalEMR.
- 5.3 koristi JSON i sopstveni folder `%LOCALAPPDATA%\DentalInventory`. Njegov updater nije kompatibilan sa paketom 6.0.
- `LocalStore.Snapshot` pravi proverenu kopiju pri uvozu 5.3, uključujući račune. Ne predstavlja backup izmena koje su kasnije upisane u PostgreSQL.
- Stari updater čuva instalacione fajlove, ne PostgreSQL bazu; potvrda prikaza prozora nije dokaz uspešnog oporavka podataka. Nije menjan niti aktiviran za 6.0.
- Šema postojeće baze se proverava/nadograđuje tokom normalnog pokretanja; budući update mora obezbediti kopiju **pre** pokretanja novog koda.

## Implementirani izvorni kod u ovoj fazi

`DentalInventory.Backup` je biblioteka bez WPF i EF zavisnosti, sa odvojenim PostgreSQL alatima i skladištenjem/proverom rezervnih kopija. Zaseban režim pokretača `--backup-preview` zahteva postojeći uvezeni klaster i originalni Windows nalog, koristi postojeću session.lock zaštitu, pokreće samo privatni PostgreSQL na 5434, proverava identitet servera (data_directory), i ne pokreće API, interfejs, inicijalizaciju šeme niti uvoz. Ne menja poslovnu logiku ni 5.3.

1. `pg_dump` kreira logičku arhivu baze.
2. `pg_restore --file=-` dekodira arhivu bez izvršavanja SQL-a. Ovo je provera čitljivosti, ne dokaz uspešnog restauriranja.
3. Kopiraju se postojeće pomoćne rezervne kopije probne verzije (sa računima), marker uvoza i eventualno stanje menija. Privatni ključ i fizički klaster se ne kopiraju.
4. Svaki sadržaj dobija veličinu i SHA-256 u manifestu. Pre objavljivanja se provera ponavlja. Završena kopija dobija jedinstveni folder u `%LOCALAPPDATA%\DentalInventory6-Preview\update-backups`. Nedovršeni folder nosi prefiks `.pending-`. Ni jedna prethodna kopija se automatski ne briše.
5. Novi testovi pokrivaju prekid, nečitljivu arhivu, izmenu sadržaja, izostavljene i dodatne fajlove, otkazivanje i odvojenost od 5.3.
6. Postojeći `--preview-check` proširen je stvarnim pg_restore u drugu bazu unutar privremenog test klastera i poređenjem kompletnog sadržaja pet poslovnih tabela (arhiva, narudžbine, promet, katalog, matrica). Ovaj test nema pristup stvarnim podacima ordinacije.

## Granice

- Ovo nije samostalni produkcijski backup/restore sistem. Kopija je na istom disku, nije šifrovana i ne štiti od kvara diska, krađe ili kompromitovanog Windows naloga. Potrebna je odvojena, zaštićena destinacija i politika čuvanja.
- Hash otkriva oštećenje sadržaja u odnosu na manifest, ali nije digitalni potpis. Nije dokaz protiv namernog menjanja i manifesta i sadržaja.
- Nema automatskog vraćanja podataka u realnu bazu. Takvo ponašanje mora biti posebno projektovano uz kontrolu verzije šeme, validaciju i potvrdu da nema novih upisa koji bi bili izgubljeni.
- Logički dump nije fizička kopija celog klastera, ne uključuje globalne uloge i konfiguraciju; oporavak mora obezbediti nov namenski klaster i odgovarajuće korisničke dozvole.
- Automatsko ažuriranje 6.0 ostaje onemogućeno; stari GitHub updater nije registrovan za preview. 5.3 ostaje nepromenjen.
- Ne obećava se apsolutna zaštita od bilo kog kvara. Uvođenje update-a uslovljeno je uspešnim testovima oporavka i prekida.

## Sledeći koraci (plan, ne implementirano)

1. Windows build, 19/19 unit testova i izolovani PostgreSQL restore prošli su na 86e6fa7. Ručna regresija sidebara je otvorena (prijavljen različit oblik dugmadi).
2. Uvedena je priprema neaktivnog paketa u odvojenom programskom folderu sa potpisanim manifestom. Detalji, ograničenja i testovi: [PREVIEW-PACKAGE-STAGING.md](PREVIEW-PACKAGE-STAGING.md). Produkcijski ključ i kanal objavljivanja nisu još konfigurisani.
3. Stanje instalacije sa trajnim dnevnikom koraka; zaključavanje cele sesije, backup gate pre instalacije, priprema izvan aktivnog foldera, rollback koda bez diranja podataka.
4. Kontrolisane migracije i kompatibilnost šeme; provera zdravlja API-ja, baze i UI pre dozvole upisa. Ako se ne može bezbedno vratiti prethodni kod, zaustaviti se bez prepisivanja baze.
5. Aktivni testovi: oštećen ZIP, nestanak struje/prekid procesa, pun disk, zauzeta baza, neuspešna migracija, ponovno pokretanje, vraćanje iz odvojene kopije i verifikacija ćirilice i latinice.
