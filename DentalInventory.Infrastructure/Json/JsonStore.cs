using System.Text.Json;
using System.Text.Json.Serialization;

namespace DentalInventory.Infrastructure.Json;

/// <summary>
/// Ekvivalent Python <c>ucitaj_json</c> / <c>sacuvaj_json</c>.
/// Početna vrednost važi samo kada datoteka ne postoji.
/// </summary>
public static class JsonStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static T Load<T>(string path, T defaultValue)
    {
        try
        {
            var json = File.ReadAllText(path, System.Text.Encoding.UTF8);
            return JsonSerializer.Deserialize<T>(json, Options)
                ?? throw new JsonException("Neočekivana null vrednost.");
        }
        catch (FileNotFoundException) { return defaultValue; }
        catch (DirectoryNotFoundException) { return defaultValue; }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException(
                $"Ne mogu da učitam {path}. Proverite datoteku i rezervnu kopiju. Original je sačuvan.", ex);
        }
    }

    public static void Save<T>(string path, T data)
    {
        SaveAtomic(path, data);
    }

    /// <summary>Atomsko pisanje — piše u .tmp pa premešta, da ne ostane polovičan fajl ako padne struja.</summary>
    public static void SaveAtomic<T>(string path, T data)
    {
        var tmp = path + ".tmp";
        var json = JsonSerializer.Serialize(data, Options);
        File.WriteAllText(tmp, json, System.Text.Encoding.UTF8);
        if (File.Exists(path)) File.Replace(tmp, path, null);
        else File.Move(tmp, path);
    }
}
