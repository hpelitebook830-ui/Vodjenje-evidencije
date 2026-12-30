using DentalInventory.Application.Abstractions;

namespace DentalInventory.WPF;

// The legacy updater targets a different installation and JSON storage model.
internal sealed class PreviewUpdateUnavailable : IUpdateService
{
    private static InvalidOperationException Unavailable() =>
        new("Automatsko ažuriranje verzije 6.0 još nije omogućeno. Prvo se proveravaju potpisani paketi, instalacija i oporavak.");

    public Task<UpdateRelease?> CheckForUpdateAsync(string currentVersion, CancellationToken ct = default) =>
        Task.FromException<UpdateRelease?>(Unavailable());
    public Task<DownloadedUpdate> DownloadUpdateAsync(UpdateRelease release, CancellationToken ct = default) =>
        Task.FromException<DownloadedUpdate>(Unavailable());
    public Task StartInstallerAsync(DownloadedUpdate update, string installDirectory, int currentProcessId,
        CancellationToken ct = default) => Task.FromException(Unavailable());
}
