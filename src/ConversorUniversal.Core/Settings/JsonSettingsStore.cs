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
    public AppRuntimeEnvironment RuntimeEnvironment { get; }

    public JsonSettingsStore(string? customFilePath = null, AppRuntimeEnvironment? runtimeEnv = null)
    {
        RuntimeEnvironment = runtimeEnv ?? AppRuntimeEnvironment.CreateDefault();
        SettingsFilePath = !string.IsNullOrWhiteSpace(customFilePath)
            ? customFilePath
            : RuntimeEnvironment.SettingsFilePath;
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
