using System.Text.Json;
using System.Text.Json.Serialization;
using ConversorUniversal.Core.Paths;
using ConversorUniversal.Core.Settings;

namespace ConversorUniversal.Core.Workflows;

public sealed class WorkflowStore
{
    private static readonly string[] ForbiddenSecretKeyTokens =
    [
        "password", "passwd", "secret", "clave", "pfxpass", "passphrase", "token", "apikey", "api_key", "visionapikey"
    ];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _workflowsDirectory;

    public WorkflowStore(string? workflowsDirectoryOverride = null, AppRuntimeEnvironment? runtimeEnv = null)
    {
        var env = runtimeEnv ?? AppRuntimeEnvironment.CreateDefault();
        _workflowsDirectory = string.IsNullOrWhiteSpace(workflowsDirectoryOverride)
            ? env.WorkflowsDirectory
            : workflowsDirectoryOverride;
    }

    public string WorkflowsDirectory => _workflowsDirectory;

    public static IReadOnlyList<WorkflowDefinition> GetBuiltInTemplates()
    {
        return
        [
            new WorkflowDefinition
            {
                Id = "tpl-entrega-profesional",
                Name = "Entrega profesional PDF",
                Description = "Une varios PDF, comprime en calidad equilibrada y numera todas las páginas.",
                IsBuiltInTemplate = true,
                Steps =
                [
                    WorkflowStepCatalog.CreateDefaultStep(WorkflowStepKind.PdfMerge),
                    WorkflowStepCatalog.CreateDefaultStep(WorkflowStepKind.PdfCompress),
                    WorkflowStepCatalog.CreateDefaultStep(WorkflowStepKind.PdfPageNumbers)
                ]
            },
            new WorkflowDefinition
            {
                Id = "tpl-documento-confidencial",
                Name = "Documento confidencial",
                Description = "Censura permanentemente términos sensibles y cifra el resultado con AES-256 (clave pedida al ejecutar).",
                IsBuiltInTemplate = true,
                Steps =
                [
                    WorkflowStepCatalog.CreateDefaultStep(WorkflowStepKind.PdfRedact),
                    WorkflowStepCatalog.CreateDefaultStep(WorkflowStepKind.PdfProtectAes256)
                ]
            },
            new WorkflowDefinition
            {
                Id = "tpl-digitalizacion-buscable",
                Name = "Digitalización buscable",
                Description = "Convierte fotos o escaneos a PDF, aplica OCR local y comprime el archivo final.",
                IsBuiltInTemplate = true,
                Steps =
                [
                    WorkflowStepCatalog.CreateDefaultStep(WorkflowStepKind.ScanToPdf),
                    WorkflowStepCatalog.CreateDefaultStep(WorkflowStepKind.PdfOcr),
                    WorkflowStepCatalog.CreateDefaultStep(WorkflowStepKind.PdfCompress)
                ]
            },
            new WorkflowDefinition
            {
                Id = "tpl-archivado-oficial",
                Name = "Archivado oficial PDF/A",
                Description = "Convierte documentos Office o HTML a PDF y los archiva en estándar PDF/A-2b.",
                IsBuiltInTemplate = true,
                Steps =
                [
                    WorkflowStepCatalog.CreateDefaultStep(WorkflowStepKind.OfficeOrHtmlToPdf),
                    WorkflowStepCatalog.CreateDefaultStep(WorkflowStepKind.PdfToPdfA)
                ]
            }
        ];
    }

    public IReadOnlyList<WorkflowDefinition> LoadUserWorkflows()
    {
        if (!Directory.Exists(_workflowsDirectory))
        {
            return [];
        }

        var results = new List<WorkflowDefinition>();
        foreach (var file in Directory.EnumerateFiles(_workflowsDirectory, "*.json", SearchOption.TopDirectoryOnly)
                     .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var json = File.ReadAllText(WindowsPathHelper.ToExtendedPath(file));
                var wf = JsonSerializer.Deserialize<WorkflowDefinition>(json, JsonOptions);
                if (wf is not null && !string.IsNullOrWhiteSpace(wf.Id))
                {
                    wf.IsBuiltInTemplate = false;
                    results.Add(SanitizeForPersistence(wf));
                }
            }
            catch
            {
                // Ignore corrupted workflow JSON files gracefully.
            }
        }

        return results;
    }

    public string Save(WorkflowDefinition workflow)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        Directory.CreateDirectory(_workflowsDirectory);

        var safe = SanitizeForPersistence(workflow);
        safe.IsBuiltInTemplate = false;
        if (string.IsNullOrWhiteSpace(safe.Id) || safe.Id.StartsWith("tpl-", StringComparison.OrdinalIgnoreCase))
        {
            safe.Id = "wf-" + Guid.NewGuid().ToString("N")[..10];
        }

        var fileName = WindowsPathHelper.SanitizeFileName(safe.Id) + ".json";
        var fullPath = Path.Combine(_workflowsDirectory, fileName);
        var json = JsonSerializer.Serialize(safe, JsonOptions);
        File.WriteAllText(WindowsPathHelper.ToExtendedPath(fullPath), json);
        return fullPath;
    }

    public bool Delete(string workflowId)
    {
        if (string.IsNullOrWhiteSpace(workflowId) || !Directory.Exists(_workflowsDirectory))
        {
            return false;
        }

        var fileName = WindowsPathHelper.SanitizeFileName(workflowId) + ".json";
        var fullPath = Path.Combine(_workflowsDirectory, fileName);
        if (File.Exists(fullPath))
        {
            File.Delete(fullPath);
            return true;
        }

        return false;
    }

    public void ExportToFile(WorkflowDefinition workflow, string destinationJsonPath)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        var safe = SanitizeForPersistence(workflow);
        safe.IsBuiltInTemplate = false;

        var dir = Path.GetDirectoryName(destinationJsonPath);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);

        var json = JsonSerializer.Serialize(safe, JsonOptions);
        File.WriteAllText(WindowsPathHelper.ToExtendedPath(destinationJsonPath), json);
    }

    public WorkflowDefinition ImportFromFile(string sourceJsonPath)
    {
        var json = File.ReadAllText(WindowsPathHelper.ToExtendedPath(sourceJsonPath));
        var wf = JsonSerializer.Deserialize<WorkflowDefinition>(json, JsonOptions)
            ?? throw new InvalidOperationException("El archivo JSON no contiene un flujo válido.");

        var safe = SanitizeForPersistence(wf);
        safe.IsBuiltInTemplate = false;
        if (string.IsNullOrWhiteSpace(safe.Id) || safe.Id.StartsWith("tpl-", StringComparison.OrdinalIgnoreCase))
        {
            safe.Id = "wf-" + Guid.NewGuid().ToString("N")[..10];
        }

        return safe;
    }

    /// <summary>
    /// Clones a workflow and strictly strips any password/secret parameter keys so
    /// NO credential can ever be written to a workflow JSON file.
    /// </summary>
    public static WorkflowDefinition SanitizeForPersistence(WorkflowDefinition source)
    {
        var clean = new WorkflowDefinition
        {
            Id = source.Id,
            Name = string.IsNullOrWhiteSpace(source.Name) ? "Flujo sin nombre" : source.Name.Trim(),
            Description = source.Description?.Trim() ?? string.Empty,
            IsBuiltInTemplate = source.IsBuiltInTemplate,
            Steps = []
        };

        foreach (var step in source.Steps ?? [])
        {
            var cleanStep = new WorkflowStepDefinition
            {
                Id = string.IsNullOrWhiteSpace(step.Id) ? Guid.NewGuid().ToString("N")[..8] : step.Id,
                Kind = step.Kind,
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            };

            if (step.Parameters is not null)
            {
                foreach (var (k, v) in step.Parameters)
                {
                    if (IsSecretKey(k)) continue;
                    cleanStep.Parameters[k] = v ?? string.Empty;
                }
            }

            clean.Steps.Add(cleanStep);
        }

        return clean;
    }

    public static bool IsSecretKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        foreach (var token in ForbiddenSecretKeyTokens)
        {
            if (key.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
