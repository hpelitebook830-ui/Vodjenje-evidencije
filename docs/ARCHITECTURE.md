# DentalInventory architecture and release process

## Project responsibilities

- **DentalInventory.Domain** — business entities and domain types. It has no dependency on WPF or JSON persistence.
- **DentalInventory.Application** — application contracts and ViewModels. It depends on Domain and does not create infrastructure implementations.
- **DentalInventory.Infrastructure** — JSON persistence, backups, receipt archive, report export and GitHub release/update services.
- **DentalInventory.WPF** — desktop UI, dependency-injection composition, windows and theme handling.
- **DentalInventory.Updater** — standalone Windows updater. It is published beside the desktop executable and runs from a temporary per-user copy when it needs to replace its own installed executable.
- **DentalInventory.Tests** — automated persistence, receipt, catalog, price-matrix and updater regression tests.

## Dependency injection

Infrastructure services are registered by `AddDentalInventoryInfrastructure`. Desktop feature ViewModels are registered by `AddDentalInventoryDesktop`. `MainViewModel` receives the feature ViewModels through constructor injection and coordinates navigation; it does not instantiate feature ViewModels or JSON implementations itself.

## Persistence and reports

JSON serialization and atomic file replacement are centralized in `JsonStore`. Each JSON service has its own file. Excel header formatting is shared by the report exporter rather than repeated in each worksheet builder.

User data lives under the user's LocalApplicationData DentalInventory folder. The updater also protects legacy `data`, backup, receipts and logs folders if they are present beside the executable. User-created report files and unrelated files in the installation folder are not deleted during an update.

## Update lifecycle

1. The user selects **Proveri ažuriranja**. The app checks the latest public GitHub Release and compares its version with the installed assembly version.
2. If a newer version exists, the button changes to **Instaliraj [version]**. A second click downloads the ZIP and its SHA-256 checksum.
3. The package is verified before any installed files are changed.
4. The updater waits for the desktop process to exit, creates a rollback copy, replaces application-owned files and starts the new executable.
5. The new app confirms the update after its main window has rendered. Only then is the rollback copy deleted.
6. If the app does not confirm within the configured timeout or cannot start, the updater restores the previous application files and starts the previous version.

The updater preserves user data and user-created report files. It rejects ZIP entries that attempt to write outside the staging folder.

## Publishing a public update

Push a version tag such as `v5.3.1` after the release is ready. The Release workflow restores, builds and tests the solution, publishes the WPF app and updater, creates the Windows x64 ZIP, computes its SHA-256 checksum and publishes both files as GitHub Release assets. The app's update checker expects the ZIP and matching `.zip.sha256` asset.

The normal branch build remains a test artifact; it does not publish a public release.
