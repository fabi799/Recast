using System.Text.Json;
using System.Text.Json.Serialization;

namespace ConversorUniversal.Core.Settings;

public sealed class JsonSettingsStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    public string SettingsFilePath { get; }

    public JsonSettingsStore(string? customFilePath = null)
    {
        if (!string.IsNullOrWhiteSpace(customFilePath))
        {
            SettingsFilePath = customFilePath;
            return;
        }

        var portableFlag = Path.Combine(AppContext.BaseDirectory, "portable.flag");
        if (File.Exists(portableFlag))
        {
            SettingsFilePath = Path.Combine(AppContext.BaseDirectory, "config", "settings.json");
            return;
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        SettingsFilePath = Path.Combine(localAppData, "ConversorUniversal", "settings.json");
    }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsFilePath))
            {
                return new AppSettings();
            }

            var json = File.ReadAllText(SettingsFilePath);
            var loaded = JsonSerializer.Deserialize<AppSettings>(json, SerializerOptions);
            if (loaded is null)
            {
                return new AppSettings();
            }

            loaded.GitUpdate ??= new GitUpdateSettings();
            if (loaded.MaxConcurrency < 1)
            {
                loaded.MaxConcurrency = 1;
            }

            return loaded;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var directory = Path.GetDirectoryName(SettingsFilePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempFile = SettingsFilePath + ".tmp";
        var json = JsonSerializer.Serialize(settings, SerializerOptions);
        File.WriteAllText(tempFile, json);
        File.Move(tempFile, SettingsFilePath, overwrite: true);
    }
}
