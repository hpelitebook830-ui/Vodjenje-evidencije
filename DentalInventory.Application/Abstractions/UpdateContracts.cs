namespace DentalInventory.Application.Abstractions;

public sealed record UpdateRelease(string Version, string PackageUrl, string ChecksumUrl);

public sealed record DownloadedUpdate(string PackagePath, string Sha256);

public interface IUpdateService
{
    Task<UpdateRelease?> CheckForUpdateAsync(string currentVersion, CancellationToken ct = default);
    Task<DownloadedUpdate> DownloadUpdateAsync(UpdateRelease release, CancellationToken ct = default);
    Task StartInstallerAsync(DownloadedUpdate update, string installDirectory, int currentProcessId, CancellationToken ct = default);
}