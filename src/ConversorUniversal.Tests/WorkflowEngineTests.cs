using ConversorUniversal.Core.Engines;
using ConversorUniversal.Core.Paths;
using ConversorUniversal.Core.Settings;
using ConversorUniversal.Core.Workflows;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf.IO;
using Xunit;
using PdfPigDocument = UglyToad.PdfPig.PdfDocument;
using PdfSharpDocument = PdfSharp.Pdf.PdfDocument;

namespace ConversorUniversal.Tests;

public sealed class WorkflowEngineTests : IDisposable
{
    private readonly string _tempDir;

    static WorkflowEngineTests()
    {
        try { GlobalFontSettings.UseWindowsFontsUnderWindows = true; } catch { }
    }

    public WorkflowEngineTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"recast-wf-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public async Task ExecuteAsync_MultiStepNativePdfChain_ProducesFinalOutputAndCleansTempWorkspace()
    {
        var pdf1 = CreatePdf("doc1.pdf", "Documento Uno");
        var pdf2 = CreatePdf("doc2.pdf", "Documento Dos");
        var outDir = Path.Combine(_tempDir, "final-out");

        var workflow = new WorkflowDefinition
        {
            Id = "wf-native-e2e",
            Name = "Cadena PDF Nativa",
            Steps =
            [
                WorkflowStepCatalog.CreateDefaultStep(WorkflowStepKind.PdfMerge),
                WorkflowStepCatalog.CreateDefaultStep(WorkflowStepKind.PdfRotate),
                WorkflowStepCatalog.CreateDefaultStep(WorkflowStepKind.PdfPageNumbers),
                new WorkflowStepDefinition
                {
                    Kind = WorkflowStepKind.PdfWatermark,
                    Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["text"] = "APROBADO_WF",
                        ["angle"] = "-30",
                        ["opacity"] = "0.35"
                    }
                }
            ]
        };

        var discovery = new EngineDiscoveryService(portableBinDirectory: Path.Combine(_tempDir, "no-bin"), pathOverride: string.Empty);
        var engine = new WorkflowEngine(discovery);
        var routing = new OutputRoutingOptions(outDir, OutputDestinationMode.FixedFolder, SubfolderMode.None, CollisionPolicy.RenameSequential);

        var progressReports = new List<WorkflowProgressReport>();
        var res = await engine.ExecuteAsync(
            workflow,
            [pdf1, pdf2],
            routing,
            onProgress: p => progressReports.Add(p));

        Assert.True(res.Success, res.Message);
        Assert.False(res.Cancelled);
        Assert.True(res.TempWorkspaceCleaned);
        Assert.Single(res.OutputPaths);
        Assert.Equal(4, res.StepSummaries.Count);
        Assert.True(progressReports.Count >= 4);

        var finalPdf = res.OutputPaths[0];
        Assert.StartsWith(outDir, finalPdf, StringComparison.OrdinalIgnoreCase);

        // Verify ONLY the final step output exists in outDir (no intermediate files leaked there)
        Assert.Single(Directory.GetFiles(outDir, "*.pdf"));

        using (var sharp = PdfReader.Open(finalPdf, PdfDocumentOpenMode.Import))
        {
            Assert.Equal(2, sharp.PageCount);
            Assert.Equal(90, sharp.Pages[0].Rotate);
            Assert.Equal(90, sharp.Pages[1].Rotate);
        }

        using (var pig = PdfPigDocument.Open(finalPdf))
        {
            var p1Text = pig.GetPage(1).Text;
            var p2Text = pig.GetPage(2).Text;
            Assert.Contains("1 / 2", p1Text);
            Assert.Contains("2 / 2", p2Text);
            Assert.Contains("APROBADO_WF", p1Text);
        }
    }

    [Fact]
    public async Task ValidateAsync_RejectsIncompatibleStepChain_AndDetectsMissingEngines()
    {
        var discovery = new EngineDiscoveryService(portableBinDirectory: Path.Combine(_tempDir, "no-bin"), pathOverride: string.Empty);

        var badChain = new WorkflowDefinition
        {
            Name = "Cadena incompatible",
            Steps =
            [
                WorkflowStepCatalog.CreateDefaultStep(WorkflowStepKind.PdfToMarkdown),
                WorkflowStepCatalog.CreateDefaultStep(WorkflowStepKind.PdfCompress)
            ]
        };

        var badRes = await WorkflowValidator.ValidateAsync(badChain, discovery);
        Assert.False(badRes.IsValid);
        Assert.NotEmpty(badRes.Errors);

        var protectedChain = new WorkflowDefinition
        {
            Name = "Cadena segura",
            Steps =
            [
                WorkflowStepCatalog.CreateDefaultStep(WorkflowStepKind.PdfProtectAes256)
            ]
        };

        var secRes = await WorkflowValidator.ValidateAsync(protectedChain, discovery);
        Assert.True(secRes.IsValid);
        Assert.True(secRes.RequiresRuntimePassword);
        Assert.Contains("qpdf", secRes.MissingEngineIds);
    }

    [Fact]
    public async Task ExecuteAsync_CleansTempWorkspaceOnCancellationAndFailure()
    {
        var pdf1 = CreatePdf("cancel1.pdf", "Texto");
        var outDir = Path.Combine(_tempDir, "cancel-out");
        var discovery = new EngineDiscoveryService(portableBinDirectory: Path.Combine(_tempDir, "no-bin"), pathOverride: string.Empty);
        var engine = new WorkflowEngine(discovery);
        var routing = new OutputRoutingOptions(outDir, OutputDestinationMode.FixedFolder, SubfolderMode.None, CollisionPolicy.RenameSequential);

        var wf = new WorkflowDefinition
        {
            Name = "Flujo cancelable",
            Steps = [WorkflowStepCatalog.CreateDefaultStep(WorkflowStepKind.PdfRotate)]
        };

        var beforeDirs = Directory.GetDirectories(Path.GetTempPath(), "recast-wf-*").ToHashSet(StringComparer.OrdinalIgnoreCase);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var cancelRes = await engine.ExecuteAsync(wf, [pdf1], routing, ct: cts.Token);
        Assert.False(cancelRes.Success);
        Assert.True(cancelRes.Cancelled);
        Assert.True(cancelRes.TempWorkspaceCleaned);

        var afterDirs = Directory.GetDirectories(Path.GetTempPath(), "recast-wf-*").ToHashSet(StringComparer.OrdinalIgnoreCase);
        afterDirs.ExceptWith(beforeDirs);
        Assert.Empty(afterDirs);
    }

    [Fact]
    public void WorkflowStore_NeverSerializesPasswordsToJson_AndRoundTripsTemplatesAndImportExport()
    {
        var wfDir = Path.Combine(_tempDir, "workflows");
        var store = new WorkflowStore(wfDir);

        // Verify all 4 built-in templates exist
        var templates = WorkflowStore.GetBuiltInTemplates();
        Assert.Equal(4, templates.Count);

        // Attempt to smuggle secret keys into a workflow definition
        var wf = new WorkflowDefinition
        {
            Id = "wf-secret-test",
            Name = "Flujo con protección",
            Steps =
            [
                new WorkflowStepDefinition
                {
                    Kind = WorkflowStepKind.PdfProtectAes256,
                    Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["allowPrint"] = "true",
                        ["password"] = "SUPER_SECRET_PASSWORD_1",
                        ["ownerPassword"] = "SUPER_SECRET_OWNER_2",
                        ["clave"] = "CLAVE_SECRETA_3",
                        ["secret"] = "TOKEN_SECRETO_4"
                    }
                }
            ]
        };

        var savedPath = store.Save(wf);
        var savedJson = File.ReadAllText(savedPath);

        Assert.DoesNotContain("SUPER_SECRET_PASSWORD_1", savedJson);
        Assert.DoesNotContain("SUPER_SECRET_OWNER_2", savedJson);
        Assert.DoesNotContain("CLAVE_SECRETA_3", savedJson);
        Assert.DoesNotContain("TOKEN_SECRETO_4", savedJson);
        Assert.Contains("\"allowPrint\"", savedJson);

        // Export & re-import round-trip also strips secrets
        var exportPath = Path.Combine(_tempDir, "exported.json");
        store.ExportToFile(wf, exportPath);
        var exportedJson = File.ReadAllText(exportPath);
        Assert.DoesNotContain("SUPER_SECRET_PASSWORD_1", exportedJson);

        var imported = store.ImportFromFile(exportPath);
        Assert.Equal("Flujo con protección", imported.Name);
        Assert.Single(imported.Steps);
        Assert.False(imported.Steps[0].Parameters.ContainsKey("password"));
    }

    private string CreatePdf(string fileName, string text)
    {
        var path = Path.Combine(_tempDir, fileName);
        using var doc = new PdfSharpDocument();
        var page = doc.AddPage();
        using var gfx = XGraphics.FromPdfPage(page);
        gfx.DrawString(text, new XFont("Arial", 14, XFontStyleEx.Regular), XBrushes.Black, new XPoint(50, 80));
        doc.Save(path);
        return path;
    }
}
