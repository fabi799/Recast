using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Xml.Linq;
using ConversorUniversal.Core.Paths;
using CsvHelper;
using CsvHelper.Configuration;
using Tomlyn;
using Tomlyn.Model;
using YamlDotNet.Serialization;

namespace ConversorUniversal.Core.Converters;

public sealed class StructuredDataConverter : IFileConverter
{
    private static readonly JsonSerializerOptions JsonWriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<ConversionResult> ConvertAsync(
        ConversionRequest request,
        string? engineExecutablePath = null,
        Action<double>? onProgress = null,
        Action<string>? onLogLine = null,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var srcFormat = request.Source.FormatId.ToLowerInvariant();
        var dstFormat = request.TargetExtension.TrimStart('.').ToLowerInvariant();
        var commandDisplay = $"native:structured-data [{srcFormat} -> {dstFormat}] \"{request.Source.FilePath}\" -> \"{request.Destination.DisplayPath}\"";

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            onProgress?.Invoke(10);
            onLogLine?.Invoke($"Leyendo {srcFormat.ToUpperInvariant()} (100 % nativo)...");

            var inputPath = WindowsPathHelper.ToExtendedPath(request.Source.FilePath);
            var rawText = await File.ReadAllTextAsync(inputPath, Encoding.UTF8, cancellationToken).ConfigureAwait(false);

            onProgress?.Invoke(40);
            var model = ParseToCanonicalTree(rawText, srcFormat);

            cancellationToken.ThrowIfCancellationRequested();
            onProgress?.Invoke(70);
            onLogLine?.Invoke($"Serializando a {dstFormat.ToUpperInvariant()}...");
            var outputText = SerializeFromCanonicalTree(model, dstFormat);

            var outDir = Path.GetDirectoryName(request.Destination.OutputPath);
            if (!string.IsNullOrWhiteSpace(outDir))
            {
                Directory.CreateDirectory(outDir);
            }

            await File.WriteAllTextAsync(request.Destination.OutputPath, outputText, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
            onProgress?.Invoke(100);
            sw.Stop();

            return new ConversionResult(
                Success: true,
                Skipped: false,
                Cancelled: false,
                OutputPath: request.Destination.DisplayPath,
                Message: $"Convertido nativamente ({srcFormat.ToUpperInvariant()} → {dstFormat.ToUpperInvariant()}).",
                ExecutedCommand: commandDisplay,
                TechnicalLog: $"Conversión nativa completada en {sw.ElapsedMilliseconds} ms ({outputText.Length} caracteres).",
                Duration: sw.Elapsed);
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            return new ConversionResult(false, false, true, null, "Conversión cancelada.", commandDisplay, "Cancelado por el usuario.", sw.Elapsed);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new ConversionResult(false, false, false, null, $"Error al convertir datos estructurados: {ex.Message}", commandDisplay, ex.ToString(), sw.Elapsed);
        }
    }

    private static object? ParseToCanonicalTree(string text, string format)
    {
        return format switch
        {
            "json" => ParseJson(text),
            "yaml" or "yml" => ParseYaml(text),
            "toml" => ParseToml(text),
            "xml" => ParseXml(text),
            "csv" => ParseDelimited(text, ","),
            "tsv" => ParseDelimited(text, "\t"),
            _ => throw new NotSupportedException($"Formato de datos no soportado: {format}")
        };
    }

    private static string SerializeFromCanonicalTree(object? model, string format)
    {
        return format switch
        {
            "json" => JsonSerializer.Serialize(model, JsonWriteOptions),
            "yaml" or "yml" => SerializeYaml(model),
            "toml" => SerializeToml(model),
            "xml" => SerializeXml(model),
            "csv" => SerializeDelimited(model, ","),
            "tsv" => SerializeDelimited(model, "\t"),
            _ => throw new NotSupportedException($"Formato de salida no soportado: {format}")
        };
    }

    private static object? ParseJson(string text)
    {
        using var doc = JsonDocument.Parse(text);
        return ConvertJsonElement(doc.RootElement);
    }

    private static object? ConvertJsonElement(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.Object => el.EnumerateObject().ToDictionary(p => p.Name, p => ConvertJsonElement(p.Value), StringComparer.Ordinal),
        JsonValueKind.Array => el.EnumerateArray().Select(ConvertJsonElement).ToList(),
        JsonValueKind.String => el.GetString(),
        JsonValueKind.Number => el.TryGetInt64(out var l) ? l : el.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null
    };

    private static object? ParseYaml(string text)
    {
        var deserializer = new DeserializerBuilder().Build();
        var raw = deserializer.Deserialize<object?>(text);
        return NormalizeTree(raw);
    }

    private static string SerializeYaml(object? model)
    {
        var serializer = new SerializerBuilder().Build();
        return serializer.Serialize(model ?? new Dictionary<string, object?>());
    }

    private static object? ParseToml(string text)
    {
        var table = Toml.ToModel(text);
        return NormalizeTree(table);
    }

    private static string SerializeToml(object? model)
    {
        var tomlRoot = ToTomlTableRoot(model);
        return Toml.FromModel(tomlRoot);
    }

    private static TomlTable ToTomlTableRoot(object? model)
    {
        if (model is Dictionary<string, object?> dict)
        {
            return ToTomlTable(dict);
        }

        var wrapper = new TomlTable();
        var converted = ToTomlValue(model);
        if (converted is not null)
        {
            wrapper["items"] = converted;
        }

        return wrapper;
    }

    private static TomlTable ToTomlTable(Dictionary<string, object?> dict)
    {
        var table = new TomlTable();
        foreach (var (key, val) in dict)
        {
            var converted = ToTomlValue(val);
            if (converted is not null)
            {
                table[key] = converted;
            }
        }

        return table;
    }

    private static object? ToTomlValue(object? value)
    {
        switch (value)
        {
            case null:
                return null;
            case Dictionary<string, object?> dict:
                return ToTomlTable(dict);
            case List<object?> list:
            {
                var allTables = list.Count > 0 && list.All(x => x is Dictionary<string, object?>);
                if (allTables)
                {
                    var tableArray = new TomlTableArray();
                    foreach (var item in list.Cast<Dictionary<string, object?>>())
                    {
                        tableArray.Add(ToTomlTable(item));
                    }

                    return tableArray;
                }

                var arr = new TomlArray();
                foreach (var item in list)
                {
                    var cv = ToTomlValue(item);
                    if (cv is not null) arr.Add(cv);
                }

                return arr;
            }
            case bool or long or int or double or float or decimal or string or DateTime:
                return value;
            default:
                return value.ToString();
        }
    }

    private static object? ParseXml(string text)
    {
        var doc = XDocument.Parse(text);
        if (doc.Root is null) return new Dictionary<string, object?>();
        return ConvertXElement(doc.Root);
    }

    private static object? ConvertXElement(XElement element)
    {
        var children = element.Elements().ToList();
        var attrs = element.Attributes().ToList();

        if (children.Count == 0 && attrs.Count == 0)
        {
            return ParseScalar(element.Value);
        }

        var map = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var attr in attrs)
        {
            map["@" + attr.Name.LocalName] = ParseScalar(attr.Value);
        }

        foreach (var group in children.GroupBy(c => c.Name.LocalName))
        {
            var items = group.Select(ConvertXElement).ToList();
            map[group.Key] = items.Count == 1 ? items[0] : items;
        }

        return map;
    }

    private static string SerializeXml(object? model)
    {
        var root = new XElement("root");
        AppendXmlNode(root, model, "item");
        var doc = new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
        return doc.ToString();
    }

    private static void AppendXmlNode(XElement parent, object? value, string defaultItemName)
    {
        switch (value)
        {
            case null:
                return;
            case Dictionary<string, object?> dict:
                foreach (var (key, val) in dict)
                {
                    if (key.StartsWith('@') && key.Length > 1)
                    {
                        parent.SetAttributeValue(SanitizeXmlName(key[1..]), val?.ToString() ?? string.Empty);
                        continue;
                    }

                    var tagName = SanitizeXmlName(key);
                    if (val is List<object?> list)
                    {
                        foreach (var item in list)
                        {
                            var child = new XElement(tagName);
                            AppendXmlNode(child, item, "item");
                            parent.Add(child);
                        }
                    }
                    else
                    {
                        var child = new XElement(tagName);
                        AppendXmlNode(child, val, "item");
                        parent.Add(child);
                    }
                }
                break;

            case List<object?> list:
                foreach (var item in list)
                {
                    var child = new XElement(SanitizeXmlName(defaultItemName));
                    AppendXmlNode(child, item, "item");
                    parent.Add(child);
                }
                break;

            default:
                parent.Value = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
                break;
        }
    }

    private static object ParseDelimited(string text, string delimiter)
    {
        var config = new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            Delimiter = delimiter,
            HasHeaderRecord = true,
            BadDataFound = null,
            MissingFieldFound = null
        };

        using var reader = new StringReader(text);
        using var csv = new CsvReader(reader, config);

        var rows = new List<object?>();
        if (!csv.Read() || !csv.ReadHeader())
        {
            return rows;
        }

        var headers = csv.HeaderRecord ?? [];
        while (csv.Read())
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var header in headers)
            {
                var rawVal = csv.GetField(header);
                row[header] = ParseScalar(rawVal);
            }

            rows.Add(row);
        }

        return rows;
    }

    private static string SerializeDelimited(object? model, string delimiter)
    {
        var flatRows = new List<Dictionary<string, string>>();

        if (model is List<object?> list)
        {
            foreach (var item in list)
            {
                var flat = new Dictionary<string, string>(StringComparer.Ordinal);
                FlattenToRow(item, string.Empty, flat);
                flatRows.Add(flat);
            }
        }
        else if (model is Dictionary<string, object?> dict)
        {
            if (dict.Count == 1 && dict.Values.First() is List<object?> innerList)
            {
                foreach (var item in innerList)
                {
                    var flat = new Dictionary<string, string>(StringComparer.Ordinal);
                    FlattenToRow(item, string.Empty, flat);
                    flatRows.Add(flat);
                }
            }
            else
            {
                var flat = new Dictionary<string, string>(StringComparer.Ordinal);
                FlattenToRow(dict, string.Empty, flat);
                flatRows.Add(flat);
            }
        }

        var headers = flatRows.SelectMany(r => r.Keys).Distinct(StringComparer.Ordinal).ToList();
        var config = new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            Delimiter = delimiter
        };

        using var writer = new StringWriter();
        using var csv = new CsvWriter(writer, config);

        foreach (var h in headers)
        {
            csv.WriteField(h);
        }

        csv.NextRecord();

        foreach (var row in flatRows)
        {
            foreach (var h in headers)
            {
                csv.WriteField(row.TryGetValue(h, out var v) ? v : string.Empty);
            }

            csv.NextRecord();
        }

        return writer.ToString();
    }

    private static void FlattenToRow(object? node, string prefix, Dictionary<string, string> target)
    {
        switch (node)
        {
            case null:
                if (!string.IsNullOrEmpty(prefix)) target[prefix] = string.Empty;
                break;
            case Dictionary<string, object?> dict:
                foreach (var (k, v) in dict)
                {
                    var nextKey = string.IsNullOrEmpty(prefix) ? k : $"{prefix}.{k}";
                    FlattenToRow(v, nextKey, target);
                }
                break;
            case List<object?> list:
                var key = string.IsNullOrEmpty(prefix) ? "value" : prefix;
                target[key] = JsonSerializer.Serialize(list, JsonWriteOptions);
                break;
            default:
                var scalarKey = string.IsNullOrEmpty(prefix) ? "value" : prefix;
                target[scalarKey] = Convert.ToString(node, CultureInfo.InvariantCulture) ?? string.Empty;
                break;
        }
    }

    private static object? NormalizeTree(object? node)
    {
        switch (node)
        {
            case null:
                return null;
            case IDictionary<string, object?> genericDict:
            {
                var map = new Dictionary<string, object?>(StringComparer.Ordinal);
                foreach (var (key, val) in genericDict)
                {
                    map[key] = NormalizeTree(val);
                }

                return map;
            }
            case IDictionary dict:
            {
                var map = new Dictionary<string, object?>(StringComparer.Ordinal);
                foreach (DictionaryEntry entry in dict)
                {
                    var key = entry.Key?.ToString() ?? string.Empty;
                    map[key] = NormalizeTree(entry.Value);
                }

                return map;
            }
            case IList list:
            {
                var res = new List<object?>(list.Count);
                foreach (var item in list)
                {
                    res.Add(NormalizeTree(item));
                }

                return res;
            }
            case string s:
                return ParseScalar(s);
            default:
                return node;
        }
    }

    private static object? ParseScalar(string? raw)
    {
        if (raw is null) return null;
        if (raw.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
        if (raw.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
        if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l)) return l;
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d;
        return raw;
    }

    private static string SanitizeXmlName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "item";
        var sb = new StringBuilder(name.Length);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsLetterOrDigit(c) || c == '_' || c == '-' || (i > 0 && c == '.'))
            {
                sb.Append(c);
            }
            else
            {
                sb.Append('_');
            }
        }

        var result = sb.ToString();
        if (result.Length == 0 || (!char.IsLetter(result[0]) && result[0] != '_'))
        {
            result = "_" + result;
        }

        return result;
    }
}
