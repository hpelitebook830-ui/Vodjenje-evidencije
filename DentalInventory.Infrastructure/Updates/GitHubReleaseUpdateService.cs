using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using DentalInventory.Application.Abstractions;

namespace DentalInventory.Infrastructure.Updates;

/// <summary>
/// Preuzima zvanična izdanja sa GitHub Releases. Paket se prihvata tek nakon
/// poređenja SHA-256 kontrolne sume objavljene uz izdanje.
/// </summary>
public sealed class GitHubReleaseUpdateService : IUpdateService
{
    private const string Repository = "hpelitebook830-ui/Vodjenje-evidencije";
    private const string ReleaseApi = "https://api.github.com/repos/" + Repository + "/releases/latest";
    private static readonly HttpClient Http = CreateHttpClient();

    public async Task<UpdateRelease?> CheckForUpdateAsync(string currentVersion, CancellationToken ct = default)
    {
        using var response = await Http.GetAsync(ReleaseApi, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new InvalidOperationException("Još nema objavljenog izdanja na GitHub-u. Provera ažuriranja biće dostupna nakon prve zvanične objave.");
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var root = document.RootElement;
        var tag = root.GetProperty("tag_name").GetString()?.TrimStart('v', 'V');
        if (!Version.TryParse(tag, out var latest) || !Version.TryParse(currentVersion, out var current))
            throw new InvalidDataException("Verzija izdanja ili instalirane aplikacije nije u ispravnom formatu.");

        if (latest <= current) return null;

        var assets = root.GetProperty("assets").EnumerateArray().ToList();
        var package = assets.FirstOrDefault(a =>
        {
            var name = a.GetProperty("name").GetString() ?? "";
            return name.StartsWith("DentalInventory-", StringComparison.OrdinalIgnoreCase)
                && name.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase);
        });
        if (package.ValueKind == JsonValueKind.Undefined)
            throw new InvalidDataException("Najnovije izdanje nema Windows x64 instalacioni paket.");

        var packageName = package.GetProperty("name").GetString()!;
        var checksumName = packageName + ".sha256";
        var checksum = assets.FirstOrDefault(a =>
            string.Equals(a.GetProperty("name").GetString(), checksumName, StringComparison.OrdinalIgnoreCase));
        if (checksum.ValueKind == JsonValueKind.Undefined)
            throw new InvalidDataException("Uz instalacioni paket nedostaje SHA-256 kontrolna suma.");

        return new UpdateRelease(
            latest.ToString(3),
            package.GetProperty("browser_download_url").GetString()!,
            checksum.GetProperty("browser_download_url").GetString()!);
    }

    public async Task<DownloadedUpdate> DownloadUpdateAsync(UpdateRelease release, CancellationToken ct = default)
    {
        var packageBytes = await Http.GetByteArrayAsync(release.PackageUrl, ct);
        var checksumText = await Http.GetStringAsync(release.ChecksumUrl, ct);
        var expectedHash = checksumText
            .Split(new[] { '\r', '\n', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault();

        if (string.IsNullOrWhiteSpace(expectedHash) || expectedHash.Length != 64
            || !expectedHash.All(Uri.IsHexDigit))
            throw new InvalidDataException("SHA-256 kontrolna suma iz izdanja nije ispravna.");

        var actualHash = Convert.ToHexString(SHA256.HashData(packageBytes));
        if (!actualHash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Preuzeti paket ne odgovara objavljenoj SHA-256 kontrolnoj sumi.");

        var updateDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DentalInventory", "updates", release.Version);
        Directory.CreateDirectory(updateDirectory);

        var packageName = Path.GetFileName(new Uri(release.PackageUrl).AbsolutePath);
        var packagePath = Path.Combine(updateDirectory, packageName);
        var temporaryPath = packagePath + ".download";
        await File.WriteAllBytesAsync(temporaryPath, packageBytes, ct);
        if (File.Exists(packagePath)) File.Delete(packagePath);
        File.Move(temporaryPath, packagePath);

        return new DownloadedUpdate(packagePath, actualHash);
    }

    public Task StartInstallerAsync(
        DownloadedUpdate update,
        string installDirectory,
        int currentProcessId,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var updaterPath = Path.Combine(AppContext.BaseDirectory, "DentalInventory.Updater.exe");
        if (!File.Exists(updaterPath))
            throw new FileNotFoundException("Program za ažuriranje nije pronađen. Preuzmite kompletnu instalacionu verziju.", updaterPath);
        if (!File.Exists(update.PackagePath))
            throw new FileNotFoundException("Preuzeti paket ažuriranja nije pronađen.", update.PackagePath);

        var startInfo = new ProcessStartInfo
        {
            FileName = updaterPath,
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        startInfo.ArgumentList.Add("--apply");
        startInfo.ArgumentList.Add(update.PackagePath);
        startInfo.ArgumentList.Add("--target");
        startInfo.ArgumentList.Add(Path.GetFullPath(installDirectory));
        startInfo.ArgumentList.Add("--sha256");
        startInfo.ArgumentList.Add(update.Sha256);
        startInfo.ArgumentList.Add("--wait-pid");
        startInfo.ArgumentList.Add(currentProcessId.ToString());
        startInfo.ArgumentList.Add("--launch-exe");
        startInfo.ArgumentList.Add("DentalInventory.WPF.exe");
        startInfo.ArgumentList.Add("--timeout-seconds");
        startInfo.ArgumentList.Add("120");

        _ = Process.Start(startInfo) ?? throw new InvalidOperationException("Ne mogu da pokrenem program za ažuriranje.");
        return Task.CompletedTask;
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DentalInventory", "5.3"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }
}