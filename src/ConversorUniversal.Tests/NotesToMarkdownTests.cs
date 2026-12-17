using ConversorUniversal.Core.Detection;
using ConversorUniversal.Core.Engines;
using ConversorUniversal.Core.NotesToMarkdown;
using ConversorUniversal.Core.Workflows;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using SkiaSharp;
using Xunit;

namespace ConversorUniversal.Tests;

public sealed class NotesToMarkdownTests : IDisposable
{
    private readonly string _tempDir;

    static NotesToMarkdownTests()
    {
        GlobalFontSettings.UseWindowsFontsUnderWindows = true;
    }

    public NotesToMarkdownTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "recast_notes_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    // 1. NaturalStringComparer
    [Fact]
    public void NaturalStringComparer_SortsNumberedFilesAndTopicsNaturally()
    {
        var files = new[] { "pag10.jpg", "pag2.jpg", "pag1.jpg" };
        var sortedFiles = files.OrderBy(x => x, NaturalStringComparer.Instance).ToArray();
        Assert.Equal(["pag1.jpg", "pag2.jpg", "pag10.jpg"], sortedFiles);

        var topics = new[] { "Tema 10", "Tema 2", "Tema 1", "Tema 20" };
        var sortedTopics = topics.OrderBy(x => x, NaturalStringComparer.Instance).ToArray();
        Assert.Equal(["Tema 1", "Tema 2", "Tema 10", "Tema 20"], sortedTopics);
    }

    // 2A. MarkdownAiCleaner — hyphenation + preserving code fences, tables, lists
    [Fact]
    public void MarkdownAiCleaner_FixesHyphenatedLineBreaks_WhilePreservingCodeTablesAndLists()
    {
        var input = string.Join('\n',
        [
            "La molé-",
            "cula de glucosa participa en la glucó-",
            "lisis celular.",
            "",
            "```csharp",
            "var mole-",
            "cula = 42;",
            "```",
            "",
            "| Compuesto | Fórmula |",
            "| --- | --- |",
            "| Glucosa | C6H12O6 |",
            "",
            "- primer elemento",
            "- segundo elemento"
        ]);

        var opts = new NotesToMarkdownOptions(
            IncludePageMarkers: false,
            IncludeYamlFrontmatter: false,
            RemoveRepeatedHeadersAndFooters: false,
            FixHyphenatedLineBreaks: true,
            ReflowBrokenParagraphs: true);

        var cleaned = MarkdownAiCleaner.CleanRawMarkdown(input, opts);

        Assert.Contains("La molécula de glucosa participa en la glucólisis celular.", cleaned);
        // Inside fenced code block, hyphen MUST remain untouched
        Assert.Contains("var mole-\ncula = 42;", cleaned);
        // Table and list preserved intact
        Assert.Contains("| Compuesto | Fórmula |\n| --- | --- |\n| Glucosa | C6H12O6 |", cleaned);
        Assert.Contains("- primer elemento\n- segundo elemento", cleaned);
    }

    // 2B. MarkdownAiCleaner — repeated headers/footers across 4 pages
    [Fact]
    public void MarkdownAiCleaner_RemovesRepeatedHeadersAndFootersAcrossFourPages_WithoutDeletingBody()
    {
        var pages = new List<NotePageExtraction>
        {
            new(1, "Biología - Pág. 1\n\nContenido único de la primera página.\n\n1 / 4", NotePageSource.Native),
            new(2, "Biología - Pág. 2\n\nContenido único de la segunda página.\n\n2 / 4", NotePageSource.Native),
            new(3, "Biología - Pág. 3\n\nContenido único de la tercera página.\n\n3 / 4", NotePageSource.Native),
            new(4, "Biología - Pág. 4\n\nContenido único de la cuarta página.\n\n4 / 4", NotePageSource.Native)
        };

        var opts = new NotesToMarkdownOptions(
            RemoveRepeatedHeadersAndFooters: true,
            IncludePageMarkers: true,
            IncludeYamlFrontmatter: true);

        var md = MarkdownAiCleaner.CleanDocument(pages, "biologia.pdf", opts, DateTimeOffset.Parse("2026-12-17T03:00:00Z"));

        Assert.DoesNotContain("Biología - Pág.", md);
        Assert.DoesNotContain("1 / 4", md);
        Assert.DoesNotContain("4 / 4", md);
        Assert.Contains("Contenido único de la primera página.", md);
        Assert.Contains("Contenido único de la cuarta página.", md);
        Assert.Contains("<!-- Página 1 -->", md);
        Assert.Contains("source: \"biologia.pdf\"", md);
        Assert.Contains("pages: 4", md);
    }

    // 2C. MarkdownAiCleaner — paragraph reflow without merging separate paragraphs or bullets
    [Fact]
    public void MarkdownAiCleaner_ReflowsBrokenParagraphs_WithoutMergingParagraphsOrBullets()
    {
        var input = string.Join('\n',
        [
            "Este párrafo quedó partido",
            "en dos líneas sin punto final",
            "pero debe reconstruirse bien.",
            "",
            "Este es un segundo párrafo independiente.",
            "• Viñeta OCR uno",
            "◦ Viñeta OCR dos"
        ]);

        var opts = new NotesToMarkdownOptions(
            IncludePageMarkers: false,
            IncludeYamlFrontmatter: false,
            FixHyphenatedLineBreaks: true,
            ReflowBrokenParagraphs: true);

        var cleaned = MarkdownAiCleaner.CleanRawMarkdown(input, opts);

        Assert.Contains("Este párrafo quedó partido en dos líneas sin punto final pero debe reconstruirse bien.", cleaned);
        Assert.Contains("bien.\n\nEste es un segundo párrafo independiente.", cleaned);
        Assert.Contains("- Viñeta OCR uno\n- Viñeta OCR dos", cleaned);
    }

    // 3. PdfColumnLayoutExtractor — real 2-column PDF generated with PDFsharp
    [Fact]
    public void PdfColumnLayoutExtractor_ReadsFullLeftColumnBeforeRightColumn_OnTwoColumnPdf()
    {
        var pdfPath = Path.Combine(_tempDir, "dos_columnas.pdf");
        using (var doc = new PdfDocument())
        {
            var page = doc.AddPage();
            page.Width = XUnit.FromPoint(595);
            page.Height = XUnit.FromPoint(842);

            using var gfx = XGraphics.FromPdfPage(page);
            var titleFont = new XFont("Arial", 18, XFontStyleEx.Bold);
            var bodyFont = new XFont("Arial", 10, XFontStyleEx.Regular);

            // Centered full-width title above both columns
            gfx.DrawString("Apuntes de Bioquímica Molecular — Tema 3", titleFont, XBrushes.Black, new XPoint(80, 60));

            // 5 lines in Left Column (x = 45..250) and 5 lines in Right Column (x = 325..540) at the same Y coordinates
            for (var row = 0; row < 5; row++)
            {
                var y = 120 + (row * 22);
                gfx.DrawString($"IZQUIERDA_L{row + 1} texto columna izquierda", bodyFont, XBrushes.Black, new XPoint(45, y));
                gfx.DrawString($"DERECHA_L{row + 1} texto columna derecha", bodyFont, XBrushes.Black, new XPoint(325, y));
            }

            doc.Save(pdfPath);
        }

        var pages = PdfColumnLayoutExtractor.ExtractDocument(pdfPath);
        Assert.Single(pages);
        Assert.True(pages[0].HasTwoColumnLayout, "Debería detectar diseño de 2 columnas.");

        var md = pages[0].Markdown;
        var idxTitle = md.IndexOf("Apuntes de Bioquímica Molecular", StringComparison.Ordinal);
        var idxLeft1 = md.IndexOf("IZQUIERDA_L1", StringComparison.Ordinal);
        var idxLeft5 = md.IndexOf("IZQUIERDA_L5", StringComparison.Ordinal);
        var idxRight1 = md.IndexOf("DERECHA_L1", StringComparison.Ordinal);
        var idxRight5 = md.IndexOf("DERECHA_L5", StringComparison.Ordinal);

        Assert.True(idxTitle >= 0 && idxLeft1 > idxTitle, "El título debe aparecer antes de la columna izquierda.");
        Assert.True(idxLeft5 > idxLeft1, "La columna izquierda debe leerse de arriba abajo.");
        Assert.True(idxRight1 > idxLeft5, "Toda la columna izquierda debe leerse antes que la primera línea de la columna derecha.");
        Assert.True(idxRight5 > idxRight1, "La columna derecha debe leerse de arriba abajo.");
    }

    // 4. AutoHybrid detection — 2-page PDF (page 1 native text > 40 chars, page 2 image-only & 0 text)
    [Fact]
    public void PdfColumnLayoutExtractor_AutoHybrid_ClassifiesNativePageAndScannedImagePageCorrectly()
    {
        var pngPath = Path.Combine(_tempDir, "slide_img.png");
        using (var bmp = new SKBitmap(200, 120))
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(SKColors.White);
            using var paint = new SKPaint { Color = SKColors.Black };
            canvas.DrawRect(20, 20, 160, 80, paint);
            using var img = SKImage.FromBitmap(bmp);
            using var data = img.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(pngPath, data.ToArray());
        }

        var pdfPath = Path.Combine(_tempDir, "hibrido.pdf");
        using (var doc = new PdfDocument())
        {
            // Page 1: > 40 alphanumeric chars of native text
            var p1 = doc.AddPage();
            using (var gfx1 = XGraphics.FromPdfPage(p1))
            {
                var font = new XFont("Arial", 11, XFontStyleEx.Regular);
                gfx1.DrawString("La respiración celular comprende glucólisis, ciclo de Krebs y fosforilación oxidativa.", font, XBrushes.Black, new XPoint(40, 80));
            }

            // Page 2: 0 text + embedded image
            var p2 = doc.AddPage();
            using (var gfx2 = XGraphics.FromPdfPage(p2))
            using (var xImg = XImage.FromFile(pngPath))
            {
                gfx2.DrawImage(xImg, 50, 50, 200, 120);
            }

            doc.Save(pdfPath);
        }

        var pages = PdfColumnLayoutExtractor.ExtractDocument(pdfPath);
        Assert.Equal(2, pages.Count);

        Assert.True(pages[0].AlphanumericCharCount >= PdfColumnLayoutExtractor.AutoHybridAlphanumericThreshold);
        Assert.False(PdfColumnLayoutExtractor.ShouldUseOcr(pages[0]));

        Assert.Equal(0, pages[1].AlphanumericCharCount);
        Assert.True(pages[1].HasEmbeddedImages);
        Assert.True(PdfColumnLayoutExtractor.ShouldUseOcr(pages[1]));
    }

    // 5. MarkdownChunker — never splits inside fenced code block or Markdown table
    [Fact]
    public void MarkdownChunker_NeverSplitsInsideCodeBlockOrTable_AndNumbersPartsCorrectly()
    {
        var codeBlock = "```python\n" + string.Join('\n', Enumerable.Range(1, 10).Select(i => $"def paso_{i}(x): return x * {i}")) + "\n```";
        var tableBlock = "| Ruta | ATP | Localización |\n| --- | --- | --- |\n" +
                         string.Join('\n', Enumerable.Range(1, 8).Select(i => $"| Reacción {i} | {i * 2} | Mitocondria {i} |"));

        var doc = string.Join("\n\n",
        [
            "<!-- Página 1 -->",
            "## Introducción metabólica",
            new string('a', 320) + " fin del primer bloque.",
            codeBlock,
            "<!-- Página 2 -->",
            "## Tabla comparativa",
            tableBlock,
            new string('b', 320) + " fin del último bloque."
        ]);

        var chunks = MarkdownChunker.Split(doc, maxTokensPerChunk: 140, sourceName: "tema3.pdf");

        Assert.True(chunks.Count >= 2, $"Se esperaban al menos 2 partes, se generaron {chunks.Count}.");

        for (var i = 0; i < chunks.Count; i++)
        {
            Assert.Equal(i + 1, chunks[i].PartNumber);
            Assert.Equal(chunks.Count, chunks[i].TotalParts);
            Assert.StartsWith($"<!-- Parte {i + 1} de {chunks.Count} · Origen: tema3.pdf -->", chunks[i].Content);
        }

        // Verify the entire fenced code block is intact inside a single chunk
        Assert.Contains(chunks, c => c.Content.Contains(codeBlock, StringComparison.Ordinal));
        // Verify the entire Markdown table is intact inside a single chunk
        Assert.Contains(chunks, c => c.Content.Contains(tableBlock, StringComparison.Ordinal));
    }

    // 6. LocalVisionClient strict localhost-only security (anti-SSRF)
    [Theory]
    [InlineData("http://localhost:1234/v1")]
    [InlineData("http://127.0.0.1:11434/v1")]
    [InlineData("http://[::1]:8080/v1")]
    public void LocalVisionClient_AllowsStrictLocalhostUrls(string validUrl)
    {
        var uri = LocalVisionClient.ValidateLocalhostBaseUrl(validUrl);
        Assert.NotNull(uri);
    }

    [Theory]
    [InlineData("https://api.openai.com/v1")]
    [InlineData("http://localhost.evil.com/v1")]
    [InlineData("http://192.168.1.50:1234/v1")]
    [InlineData("http://0.0.0.0:1234/v1")]
    [InlineData("http://user:pass@localhost:1234/v1")]
    [InlineData("file:///C:/Windows/win.ini")]
    public void LocalVisionClient_RejectsNonLocalhostOrUnsafeUrls(string blockedUrl)
    {
        Assert.Throws<InvalidOperationException>(() => LocalVisionClient.ValidateLocalhostBaseUrl(blockedUrl));
    }

    // Bonus: Universal Converter image -> .md compatibility & Workflow API Key sanitization
    [Theory]
    [InlineData("jpg", ".jpg", "image/jpeg")]
    [InlineData("png", ".png", "image/png")]
    [InlineData("webp", ".webp", "image/webp")]
    [InlineData("heic", ".heic", "image/heic")]
    [InlineData("tiff", ".tiff", "image/tiff")]
    [InlineData("bmp", ".bmp", "image/bmp")]
    public void FormatCompatibilityRegistry_AllowsImagesToMarkdownRoute(string id, string ext, string mime)
    {
        var source = new DetectedFileInfo($"C:\\apuntes\\foto{ext}", id, ext, mime, MediaCategory.Image, true, false, id.ToUpperInvariant());
        var check = FormatCompatibilityRegistry.ValidateConversion(source, ".md");
        Assert.True(check.IsCompatible);
        Assert.Equal(ConversionRoute.NotesToMarkdown, check.Route);
    }

    [Fact]
    public void WorkflowStore_SanitizeForPersistence_StripsVisionApiKeys()
    {
        var wf = new WorkflowDefinition
        {
            Name = "Apuntes",
            Steps =
            [
                new WorkflowStepDefinition
                {
                    Kind = WorkflowStepKind.NotesToMarkdown,
                    Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["language"] = "spa",
                        ["apiKey"] = "sk-secret-local-key",
                        ["visionApiKey"] = "another-secret"
                    }
                }
            ]
        };

        var sanitized = WorkflowStore.SanitizeForPersistence(wf);
        Assert.True(sanitized.Steps[0].Parameters.ContainsKey("language"));
        Assert.False(sanitized.Steps[0].Parameters.ContainsKey("apiKey"));
        Assert.False(sanitized.Steps[0].Parameters.ContainsKey("visionApiKey"));
    }

    [Fact]
    public void MarkdownAiCleaner_CleanOcrNoise_RemovesGarbageLinesAndFixesDirtyBullets_PreservingFormulasAndCode()
    {
        var input = string.Join('\n',
        [
            "# Metabolisme cel·lular",
            "",
            "2 ¡2 2 S z z",
            "7 7 7",
            "Y",
            "A",
            "*_",
            "=_",
            "_ ~ * =",
            "*_ Control de la glucòlisi",
            "=_ Enzims al·lostèrics",
            "¡ Regulació hormonal",
            "¡Ácido pirúvico en España!",
            "",
            "ATP",
            "NAD+",
            "Ca2+",
            "pH",
            "pH = 7.4",
            "ΔG = -30.5 kJ/mol",
            "NAD+ + H+ -> NADH",
            "",
            "| Sigla | Significat |",
            "| --- | --- |",
            "| ATP | Adenosina trifosfat |",
            "",
            "```text",
            "7 7 7",
            "Y",
            "*_",
            "```"
        ]);

        var cleaned = MarkdownAiCleaner.CleanRawMarkdown(input, new NotesToMarkdownOptions(
            IncludePageMarkers: false,
            IncludeYamlFrontmatter: false,
            CleanOcrNoise: true,
            ReflowBrokenParagraphs: false));

        // Garbage lines removed outside code blocks
        Assert.DoesNotContain("2 ¡2 2 S z z", cleaned);
        Assert.DoesNotContain("\nA\n", cleaned);
        Assert.DoesNotContain("\n=_\n", cleaned);
        Assert.DoesNotContain("_ ~ * =", cleaned);

        // Dirty bullet prefixes normalized cleanly
        Assert.Contains("- Control de la glucòlisi", cleaned);
        Assert.Contains("- Enzims al·lostèrics", cleaned);
        Assert.Contains("- Regulació hormonal", cleaned);

        // Real Spanish exclamation preserved
        Assert.Contains("¡Ácido pirúvico en España!", cleaned);

        // Technical acronyms, ions, and formulas preserved intact
        Assert.Contains("ATP", cleaned);
        Assert.Contains("NAD+", cleaned);
        Assert.Contains("Ca2+", cleaned);
        Assert.Contains("pH\n", cleaned);
        Assert.Contains("pH = 7.4", cleaned);
        Assert.Contains("ΔG = -30.5 kJ/mol", cleaned);
        Assert.Contains("NAD+ + H+ -> NADH", cleaned);

        // Table & fenced code block preserved untouched
        Assert.Contains("| ATP | Adenosina trifosfat |", cleaned);
        Assert.Contains("```text\n7 7 7\nY\n*_\n```", cleaned);

        // When CleanOcrNoise = false, noise lines remain untouched
        var uncleaned = MarkdownAiCleaner.CleanRawMarkdown("7 7 7\n2 ¡2 2 S z z\n*_ Control", new NotesToMarkdownOptions(
            IncludePageMarkers: false,
            IncludeYamlFrontmatter: false,
            CleanOcrNoise: false,
            ReflowBrokenParagraphs: false));
        Assert.Contains("7 7 7", uncleaned);
        Assert.Contains("2 ¡2 2 S z z", uncleaned);
        Assert.Contains("*_ Control", uncleaned);
    }

    [Fact]
    public void MarkdownAiCleaner_FixesCatalanHyphenatedWords()
    {
        var input = "La prote-\nïna regula la glucò-\nlisi i la regula-\nció cel·lular.";
        var cleaned = MarkdownAiCleaner.CleanRawMarkdown(input, new NotesToMarkdownOptions(
            IncludePageMarkers: false,
            IncludeYamlFrontmatter: false,
            FixHyphenatedLineBreaks: true,
            ReflowBrokenParagraphs: true));

        Assert.Contains("La proteïna regula la glucòlisi i la regulació cel·lular.", cleaned);
    }

    [Fact]
    public void TessdataHelper_FindMissingLanguages_DetectsExactMissingFilesForSpaCatCombos()
    {
        var tessDir = Path.Combine(_tempDir, "tessdata");
        Directory.CreateDirectory(tessDir);
        File.WriteAllBytes(Path.Combine(tessDir, "spa.traineddata"), [1, 2, 3]);

        var missingForCombo = TessdataHelper.FindMissingLanguages("spa+cat", tessDir);
        Assert.Equal(["cat"], missingForCombo);

        File.WriteAllBytes(Path.Combine(tessDir, "cat.traineddata"), [1, 2, 3]);
        Assert.Empty(TessdataHelper.FindMissingLanguages("spa+cat", tessDir));
        Assert.Empty(TessdataHelper.FindMissingLanguages("cat", tessDir));

        var resolved = TessdataHelper.ResolveTessdataDirectory(_tempDir, null, "spa+cat");
        Assert.Equal(tessDir, resolved);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
        }
    }
}
