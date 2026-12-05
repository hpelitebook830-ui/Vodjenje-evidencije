using System.Text.Json;
using System.Text.Json.Serialization;

namespace DentalInventory.Infrastructure.Json;

/// <summary>
/// Ekvivalent Python <c>ucitaj_json</c> / <c>sacuvaj_json</c>.
/// Tolerantno na greške — vraća default ako fajl ne postoji ili je neispravan.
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
            if (!File.Exists(path)) return defaultValue;
            var json = File.ReadAllText(path, System.Text.Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json)) return defaultValue;
            return JsonSerializer.Deserialize<T>(json, Options) ?? defaultValue;
        }
        catch (JsonException)
        {
            return defaultValue;
        }
        catch (IOException)
        {
            return defaultValue;
        }
    }

    public static void Save<T>(string path, T data)
    {
        var json = JsonSerializer.Serialize(data, Options);
        File.WriteAllText(path, json, System.Text.Encoding.UTF8);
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