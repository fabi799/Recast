using System.Text.Json;
using ConversorUniversal.Core.Converters;
using ConversorUniversal.Core.Detection;
using ConversorUniversal.Core.Paths;
using ConversorUniversal.Core.Settings;
using Xunit;

namespace ConversorUniversal.Tests;

public sealed class StructuredDataConverterTests : IDisposable
{
    private readonly string _tempDir;
    private readonly UniversalConversionRouter _router = new();

    public StructuredDataConverterTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "recast_data_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public async Task Convert_JsonToYamlToTomlToXmlToJson_PreservesSpanishUnicode()
    {
        var inputJson = Path.Combine(_tempDir, "perfil.json");
        var outDir = Path.Combine(_tempDir, "out");
        await File.WriteAllTextAsync(inputJson, """
        {
          "proyecto": "Recast Español",
          "version": 3,
          "local": true,
          "autor": "Señor García"
        }
        """);

        var routing = new OutputRoutingOptions(outDir, OutputDestinationMode.FixedFolder, SubfolderMode.None, CollisionPolicy.RenameSequential);
        var opts = new ConversionOptions();

        var rYaml = await _router.ExecuteAsync(inputJson, ".yaml", routing, opts);
        Assert.True(rYaml.Success, rYaml.Message);
        Assert.True(File.Exists(rYaml.OutputPath!));

        var rToml = await _router.ExecuteAsync(rYaml.OutputPath!, ".toml", routing, opts);
        Assert.True(rToml.Success, rToml.Message);
        var tomlText = await File.ReadAllTextAsync(rToml.OutputPath!);
        Assert.Contains("Recast Español", tomlText);

        var rXml = await _router.ExecuteAsync(rToml.OutputPath!, ".xml", routing, opts);
        Assert.True(rXml.Success, rXml.Message);

        var rJson = await _router.ExecuteAsync(rXml.OutputPath!, ".json", routing, opts);
        Assert.True(rJson.Success, rJson.Message);

        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(rJson.OutputPath!));
        Assert.Equal("Recast Español", doc.RootElement.GetProperty("proyecto").GetString());
        Assert.Equal("Señor García", doc.RootElement.GetProperty("autor").GetString());
        Assert.True(doc.RootElement.GetProperty("local").GetBoolean());
    }

    [Fact]
    public async Task Convert_JsonArrayToCsvToTsvToJson_RoundTripsCleanly()
    {
        var inputJson = Path.Combine(_tempDir, "usuarios.json");
        var outDir = Path.Combine(_tempDir, "out_csv");
        await File.WriteAllTextAsync(inputJson, """
        [
          { "nombre": "Ana", "ciudad": "Málaga", "edad": 29 },
          { "nombre": "Íñigo", "ciudad": "Bilbao", "edad": 34 }
        ]
        """);

        var routing = new OutputRoutingOptions(outDir, OutputDestinationMode.FixedFolder, SubfolderMode.None, CollisionPolicy.RenameSequential);
        var opts = new ConversionOptions();

        var rCsv = await _router.ExecuteAsync(inputJson, ".csv", routing, opts);
        Assert.True(rCsv.Success, rCsv.Message);

        var rTsv = await _router.ExecuteAsync(rCsv.OutputPath!, ".tsv", routing, opts);
        Assert.True(rTsv.Success, rTsv.Message);
        var tsvContent = await File.ReadAllTextAsync(rTsv.OutputPath!);
        Assert.Contains("\t", tsvContent);
        Assert.Contains("Íñigo", tsvContent);

        var rJson = await _router.ExecuteAsync(rTsv.OutputPath!, ".json", routing, opts);
        Assert.True(rJson.Success, rJson.Message);
        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(rJson.OutputPath!));
        Assert.Equal(2, doc.RootElement.GetArrayLength());
        Assert.Equal("Málaga", doc.RootElement[0].GetProperty("ciudad").GetString());
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }
}
