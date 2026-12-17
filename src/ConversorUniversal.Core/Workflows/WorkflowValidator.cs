using ConversorUniversal.Core.Engines;

namespace ConversorUniversal.Core.Workflows;

public sealed class WorkflowValidator
{
    public static async Task<WorkflowValidationResult> ValidateAsync(
        WorkflowDefinition workflow,
        EngineDiscoveryService discovery,
        IReadOnlyList<string>? sampleInputPaths = null,
        CancellationToken ct = default)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        var requiredEngines = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (workflow.Steps.Count == 0)
        {
            errors.Add("El flujo debe contener al menos un paso.");
            return new WorkflowValidationResult(false, errors, warnings, [], [], false);
        }

        var requiresPassword = false;
        WorkflowDataKind? previousOutputKind = null;

        // If sample inputs are given, validate compatibility with step 1
        if (sampleInputPaths is { Count: > 0 })
        {
            var firstMeta = WorkflowStepCatalog.Get(workflow.Steps[0].Kind);
            if (workflow.Steps[0].Kind == WorkflowStepKind.PdfMerge && sampleInputPaths.Count < 2)
            {
                warnings.Add("El paso 1 (Unir PDFs) requiere al menos 2 archivos PDF.");
            }

            var sampleExt = Path.GetExtension(sampleInputPaths[0]);
            var sampleKind = WorkflowStepCatalog.InferDataKindFromExtension(sampleExt);
            if (!AreDataKindsCompatible(sampleKind, firstMeta.InputKind))
            {
                errors.Add($"El archivo de entrada ({sampleExt}) no es compatible con el paso 1 «{firstMeta.DisplayName}» (espera {FormatDataKind(firstMeta.InputKind)}).");
            }
        }

        for (var i = 0; i < workflow.Steps.Count; i++)
        {
            var step = workflow.Steps[i];
            var meta = WorkflowStepCatalog.Get(step.Kind);

            if (meta.RequiresRuntimePassword)
            {
                requiresPassword = true;
            }

            if (previousOutputKind.HasValue && !AreDataKindsCompatible(previousOutputKind.Value, meta.InputKind))
            {
                var prevName = WorkflowStepCatalog.Get(workflow.Steps[i - 1].Kind).DisplayName;
                errors.Add($"Paso {i}→{i + 1} incompatible: «{prevName}» genera {FormatDataKind(previousOutputKind.Value)}, pero «{meta.DisplayName}» requiere {FormatDataKind(meta.InputKind)}.");
            }

            // Collect required engines
            foreach (var engineId in ResolveStepEngines(step, meta))
            {
                requiredEngines.Add(engineId);
            }

            // Validate step-specific required parameters
            if (step.Kind == WorkflowStepKind.UniversalConvert)
            {
                var targetExt = step.GetParam("targetExt").Trim();
                if (string.IsNullOrWhiteSpace(targetExt))
                {
                    errors.Add($"Paso {i + 1} («{meta.DisplayName}»): indica la extensión de destino (ej. .mp3, .png, .pdf).");
                }
            }
            else if (step.Kind == WorkflowStepKind.PdfRedact)
            {
                if (string.IsNullOrWhiteSpace(step.GetParam("terms")))
                {
                    warnings.Add($"Paso {i + 1} («{meta.DisplayName}»): no se han definido términos a censurar.");
                }
            }

            previousOutputKind = step.Kind == WorkflowStepKind.UniversalConvert
                ? WorkflowStepCatalog.InferDataKindFromExtension(step.GetParam("targetExt"))
                : meta.OutputKind;
        }

        // Probe required external engines
        var missingEngines = new List<string>();
        foreach (var engineId in requiredEngines)
        {
            ct.ThrowIfCancellationRequested();
            var status = await discovery.ProbeByIdAsync(engineId, ct).ConfigureAwait(false);
            if (status is null || !status.IsInstalled)
            {
                missingEngines.Add(engineId);
            }
        }

        return new WorkflowValidationResult(
            IsValid: errors.Count == 0,
            Errors: errors,
            Warnings: warnings,
            RequiredEngineIds: requiredEngines.OrderBy(e => e, StringComparer.OrdinalIgnoreCase).ToList(),
            MissingEngineIds: missingEngines.OrderBy(e => e, StringComparer.OrdinalIgnoreCase).ToList(),
            RequiresRuntimePassword: requiresPassword);
    }

    public static bool AreDataKindsCompatible(WorkflowDataKind outputKind, WorkflowDataKind nextInputKind)
    {
        if (outputKind == WorkflowDataKind.Any || nextInputKind == WorkflowDataKind.Any)
        {
            return true;
        }

        if (outputKind == nextInputKind)
        {
            return true;
        }

        // Excel (.xlsx) is also an Office document accepted by OfficeOrHtmlToPdf
        if (outputKind == WorkflowDataKind.Excel && nextInputKind == WorkflowDataKind.OfficeOrHtml)
        {
            return true;
        }

        return false;
    }

    private static IEnumerable<string> ResolveStepEngines(WorkflowStepDefinition step, WorkflowStepMetadata meta)
    {
        if (step.Kind == WorkflowStepKind.PdfOcr)
        {
            yield return "poppler";
            yield return "tesseract";
            yield break;
        }

        if (step.Kind == WorkflowStepKind.PdfRedact && step.GetBool("allowTextOnlyFallback", false))
        {
            yield break;
        }

        if (step.Kind == WorkflowStepKind.NotesToMarkdown)
        {
            var strategy = step.GetParam("pdfStrategy", "AutoHybrid");
            if (strategy.Equals("ForceOcrAllPages", StringComparison.OrdinalIgnoreCase))
            {
                yield return "poppler";
                yield return "tesseract";
            }

            yield break;
        }

        if (step.Kind == WorkflowStepKind.UniversalConvert)
        {
            var ext = step.GetParam("targetExt").Trim().TrimStart('.').ToLowerInvariant();
            if (ext is "mp4" or "mkv" or "webm" or "mov" or "avi" or "mp3" or "wav" or "flac" or "m4a" or "ogg" or "opus")
            {
                yield return "ffmpeg";
            }
            else if (ext is "zip" or "7z" or "tar" or "gz" or "bz2" or "xz" or "zst")
            {
                yield return "7z";
            }
            else if (ext is "jpg" or "jpeg" or "png" or "webp" or "avif" or "tiff" or "bmp" or "ico")
            {
                yield return "magick";
            }

            yield break;
        }

        if (meta.RequiredEngineId is not "native" and not "dynamic")
        {
            yield return meta.RequiredEngineId;
        }
    }

    private static string FormatDataKind(WorkflowDataKind kind) => kind switch
    {
        WorkflowDataKind.Pdf => "PDF",
        WorkflowDataKind.Images => "Imágenes",
        WorkflowDataKind.OfficeOrHtml => "Office / HTML",
        WorkflowDataKind.Video => "Vídeo",
        WorkflowDataKind.Audio => "Audio",
        WorkflowDataKind.Archive => "Archivo comprimido",
        WorkflowDataKind.StructuredData => "Datos estructurados",
        WorkflowDataKind.Markdown => "Markdown (.md)",
        WorkflowDataKind.Excel => "Excel (.xlsx)",
        _ => "Cualquier archivo"
    };
}
