using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ConversorUniversal.Core.Paths;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace ConversorUniversal.Core.Pdf.FromPdf;

public sealed class PdfStructuredExtractor
{
    private sealed record SpatialWord(string Text, double Left, double Right, double Bottom, double Top, double FontSize);
    private sealed record SpatialLine(double BaselineY, double AvgFontSize, List<SpatialWord> Words, List<string> Columns);

    private static readonly Regex BulletRegex = new(@"^([•▪◦●○\-–—*])\s+(?<rest>.+)$", RegexOptions.Compiled);
    private static readonly Regex NumberedListRegex = new(@"^(?<num>\d{1,3})[\.\)]\s+(?<rest>.+)$", RegexOptions.Compiled);

    private readonly OutputPathResolver _outputResolver;

    public PdfStructuredExtractor(OutputPathResolver? outputResolver = null)
    {
        _outputResolver = outputResolver ?? new OutputPathResolver();
    }

    public Task<PdfOperationResult> PdfToMarkdownAsync(
        string inputPdfPath,
        OutputRoutingOptions routing,
        string? batchFolder = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var pagesLines = ExtractPagesLines(inputPdfPath, cancellationToken);
                var bodyFontSize = ComputeMedianFontSize(pagesLines);

                var sb = new StringBuilder();
                for (var pIdx = 0; pIdx < pagesLines.Count; pIdx++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (pIdx > 0 && sb.Length > 0)
                    {
                        sb.AppendLine();
                        sb.AppendLine("---");
                        sb.AppendLine();
                    }

                    var lines = pagesLines[pIdx];
                    var i = 0;
                    while (i < lines.Count)
                    {
                        var line = lines[i];

                        // Detectar bloque tabular (al menos 2 líneas consecutivas con >= 2 columnas espaciales)
                        if (line.Columns.Count >= 2 && i + 1 < lines.Count && lines[i + 1].Columns.Count >= 2)
                        {
                            var tableRows = new List<List<string>>();
                            while (i < lines.Count && lines[i].Columns.Count >= 2)
                            {
                                tableRows.Add(lines[i].Columns);
                                i++;
                            }

                            var maxCols = tableRows.Max(r => r.Count);
                            AppendMarkdownTable(sb, tableRows, maxCols);
                            sb.AppendLine();
                            continue;
                        }

                        var fullText = string.Join(" ", line.Words.Select(w => w.Text)).Trim();
                        if (!string.IsNullOrWhiteSpace(fullText))
                        {
                            var bullet = BulletRegex.Match(fullText);
                            var numbered = NumberedListRegex.Match(fullText);

                            if (bullet.Success)
                            {
                                sb.AppendLine($"- {bullet.Groups["rest"].Value.Trim()}");
                            }
                            else if (numbered.Success)
                            {
                                sb.AppendLine($"{numbered.Groups["num"].Value}. {numbered.Groups["rest"].Value.Trim()}");
                            }
                            else if (line.AvgFontSize >= bodyFontSize * 1.42 && fullText.Length <= 110)
                            {
                                if (sb.Length > 0) sb.AppendLine();
                                sb.AppendLine($"# {fullText}");
                                sb.AppendLine();
                            }
                            else if (line.AvgFontSize >= bodyFontSize * 1.18 && fullText.Length <= 110)
                            {
                                if (sb.Length > 0) sb.AppendLine();
                                sb.AppendLine($"## {fullText}");
                                sb.AppendLine();
                            }
                            else
                            {
                                sb.AppendLine(fullText);
                            }
                        }

                        i++;
                    }
                }

                var dest = _outputResolver.ResolveOutputPath(inputPdfPath, ".md", routing, batchFolder);
                EnsureParentDir(dest.OutputPath);
                var markdown = sb.ToString().TrimEnd() + Environment.NewLine;
                File.WriteAllText(dest.OutputPath, markdown, new UTF8Encoding(false));

                sw.Stop();
                return new PdfOperationResult(
                    true,
                    [dest.DisplayPath],
                    $"PDF exportado a Markdown limpio ({pagesLines.Count} página(s), 100 % nativo).",
                    $"native:pdfpig pdf-to-markdown \"{inputPdfPath}\" -> \"{dest.DisplayPath}\"",
                    $"Tamaño texto base detectado: {bodyFontSize:0.0} pt ({markdown.Length} caracteres).",
                    sw.Elapsed);
            }
            catch (Exception ex)
            {
                sw.Stop();
                return new PdfOperationResult(false, [], $"Error al convertir PDF a Markdown: {ex.Message}", string.Empty, ex.ToString(), sw.Elapsed);
            }
        }, cancellationToken);
    }

    public Task<PdfOperationResult> PdfToExcelAsync(
        string inputPdfPath,
        bool combinePagesIntoSingleSheet,
        OutputRoutingOptions routing,
        string? batchFolder = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var pagesLines = ExtractPagesLines(inputPdfPath, cancellationToken);
                var dest = _outputResolver.ResolveOutputPath(inputPdfPath, ".xlsx", routing, batchFolder);
                EnsureParentDir(dest.OutputPath);

                using (var spreadsheet = SpreadsheetDocument.Create(dest.OutputPath, SpreadsheetDocumentType.Workbook))
                {
                    var workbookPart = spreadsheet.AddWorkbookPart();
                    workbookPart.Workbook = new Workbook();
                    var sheets = workbookPart.Workbook.AppendChild(new Sheets());

                    if (combinePagesIntoSingleSheet)
                    {
                        var allRows = pagesLines
                            .SelectMany(BuildAlignedTableRows)
                            .ToList();
                        AddWorksheet(workbookPart, sheets, 1, "Datos PDF", allRows);
                    }
                    else
                    {
                        for (var p = 0; p < pagesLines.Count; p++)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            var rows = BuildAlignedTableRows(pagesLines[p]);
                            AddWorksheet(workbookPart, sheets, (uint)(p + 1), $"Pagina {p + 1}", rows);
                        }
                    }

                    workbookPart.Workbook.Save();
                }

                sw.Stop();
                var totalRows = pagesLines.Sum(p => p.Count);
                return new PdfOperationResult(
                    true,
                    [dest.DisplayPath],
                    $"Tablas y filas extraídas a Excel ({totalRows} filas en {pagesLines.Count} página(s), 100 % nativo).",
                    $"native:pdfpig+openxml pdf-to-xlsx \"{inputPdfPath}\" -> \"{dest.DisplayPath}\"",
                    $"Guardado en {dest.DisplayPath} ({sw.ElapsedMilliseconds} ms).",
                    sw.Elapsed);
            }
            catch (Exception ex)
            {
                sw.Stop();
                return new PdfOperationResult(false, [], $"Error al extraer tablas PDF a Excel: {ex.Message}", string.Empty, ex.ToString(), sw.Elapsed);
            }
        }, cancellationToken);
    }

    private static List<List<SpatialLine>> ExtractPagesLines(string inputPdfPath, CancellationToken ct)
    {
        var result = new List<List<SpatialLine>>();
        using var doc = PdfDocument.Open(WindowsPathHelper.ToExtendedPath(inputPdfPath));

        foreach (var page in doc.GetPages())
        {
            ct.ThrowIfCancellationRequested();
            var rawWords = page.GetWords()
                .Where(w => !string.IsNullOrWhiteSpace(w.Text))
                .Select(w => new SpatialWord(
                    Text: w.Text.Trim(),
                    Left: w.BoundingBox.Left,
                    Right: w.BoundingBox.Right,
                    Bottom: w.BoundingBox.Bottom,
                    Top: w.BoundingBox.Top,
                    FontSize: w.Letters.Count > 0 ? w.Letters.Average(l => l.PointSize) : 11.0))
                .OrderByDescending(w => w.Bottom)
                .ThenBy(w => w.Left)
                .ToList();

            var lines = new List<SpatialLine>();
            foreach (var word in rawWords)
            {
                var matchedLine = lines.FirstOrDefault(l => Math.Abs(l.BaselineY - word.Bottom) <= Math.Max(3.5, l.AvgFontSize * 0.55));
                if (matchedLine is null)
                {
                    lines.Add(new SpatialLine(word.Bottom, word.FontSize, [word], []));
                }
                else
                {
                    matchedLine.Words.Add(word);
                }
            }

            var finalized = new List<SpatialLine>(lines.Count);
            foreach (var line in lines.OrderByDescending(l => l.BaselineY))
            {
                var orderedWords = line.Words.OrderBy(w => w.Left).ToList();
                var avgSize = orderedWords.Average(w => w.FontSize);
                var cols = SplitLineIntoColumns(orderedWords, avgSize);
                finalized.Add(new SpatialLine(line.BaselineY, avgSize, orderedWords, cols));
            }

            result.Add(finalized);
        }

        return result;
    }

    private static List<string> SplitLineIntoColumns(List<SpatialWord> words, double avgFontSize)
    {
        var cols = new List<string>();
        if (words.Count == 0) return cols;

        var gapThreshold = Math.Max(14.0, avgFontSize * 1.65);
        var current = new StringBuilder(words[0].Text);

        for (var i = 1; i < words.Count; i++)
        {
            var gap = words[i].Left - words[i - 1].Right;
            if (gap >= gapThreshold)
            {
                cols.Add(current.ToString().Trim());
                current.Clear();
                current.Append(words[i].Text);
            }
            else
            {
                current.Append(' ').Append(words[i].Text);
            }
        }

        cols.Add(current.ToString().Trim());
        return cols;
    }

    private static List<List<string>> BuildAlignedTableRows(List<SpatialLine> lines)
    {
        var rows = new List<List<string>>(lines.Count);
        foreach (var line in lines)
        {
            if (line.Columns.Count > 0)
            {
                rows.Add(line.Columns);
            }
        }

        return rows;
    }

    private static double ComputeMedianFontSize(List<List<SpatialLine>> pagesLines)
    {
        var sizes = pagesLines
            .SelectMany(p => p)
            .Select(l => l.AvgFontSize)
            .Where(s => s > 2)
            .OrderBy(s => s)
            .ToList();

        return sizes.Count == 0 ? 11.0 : sizes[sizes.Count / 2];
    }

    private static void AppendMarkdownTable(StringBuilder sb, List<List<string>> rows, int colCount)
    {
        if (rows.Count == 0 || colCount == 0) return;

        static string EscapeCell(string cell) => cell.Replace("|", "\\|").Trim();

        var header = rows[0];
        sb.Append("| ");
        for (var c = 0; c < colCount; c++)
        {
            sb.Append(c < header.Count ? EscapeCell(header[c]) : string.Empty).Append(" | ");
        }
        sb.AppendLine();

        sb.Append("| ");
        for (var c = 0; c < colCount; c++)
        {
            sb.Append("--- | ");
        }
        sb.AppendLine();

        for (var r = 1; r < rows.Count; r++)
        {
            sb.Append("| ");
            for (var c = 0; c < colCount; c++)
            {
                sb.Append(c < rows[r].Count ? EscapeCell(rows[r][c]) : string.Empty).Append(" | ");
            }
            sb.AppendLine();
        }
    }

    private static void AddWorksheet(WorkbookPart workbookPart, Sheets sheets, uint sheetId, string name, List<List<string>> rows)
    {
        var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
        var sheetData = new SheetData();
        worksheetPart.Worksheet = new Worksheet(sheetData);

        for (var r = 0; r < rows.Count; r++)
        {
            var row = new Row { RowIndex = (uint)(r + 1) };
            for (var c = 0; c < rows[r].Count; c++)
            {
                var raw = rows[r][c];
                var cellRef = ColumnLetter(c) + (r + 1);
                var isNumeric = double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var num);

                var cell = new Cell
                {
                    CellReference = cellRef,
                    DataType = isNumeric ? CellValues.Number : CellValues.String,
                    CellValue = new CellValue(isNumeric ? num.ToString(CultureInfo.InvariantCulture) : raw)
                };
                row.Append(cell);
            }

            sheetData.Append(row);
        }

        sheets.Append(new Sheet
        {
            Id = workbookPart.GetIdOfPart(worksheetPart),
            SheetId = sheetId,
            Name = name
        });
    }

    private static string ColumnLetter(int zeroBasedIndex)
    {
        var sb = new StringBuilder();
        var n = zeroBasedIndex + 1;
        while (n > 0)
        {
            var rem = (n - 1) % 26;
            sb.Insert(0, (char)('A' + rem));
            n = (n - 1) / 26;
        }

        return sb.ToString();
    }

    private static void EnsureParentDir(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
    }
}
