using System.Globalization;
using System.Text;
using SkiaSharp;

namespace Playtrough.Api.Services.Reports;

internal static class ReportPdf
{
    private const float Width = 595;
    private const float Height = 842;
    private const float Left = 38;
    private const float Right = Width - Left;
    private const float TableBottom = 781;
    private const float LineHeight = 12;
    private static readonly float[] Columns = [Left, 183, 411, 482, Right];
    private static readonly string[] Headers = ["Detalle", "Métrica", "Valor", "Unidad"];
    private static readonly SKColor Ink = new(27, 31, 44);
    private static readonly SKColor Muted = new(80, 86, 104);
    private static readonly SKColor Accent = new(90, 66, 160);
    private static readonly SKColor Rule = new(221, 225, 233);
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-AR");
    private static readonly Lazy<SKTypeface> Typeface = new(LoadTypeface);

    internal static byte[] Write(ReportDocument report, DateTimeOffset generatedAt, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        using var pdf = SKDocument.CreatePdf(buffer, new SKDocumentPdfMetadata
        {
            Title = report.Title,
            Author = "Playtrough",
            Subject = report.Scope,
            Creation = generatedAt.UtcDateTime,
        });
        using var text = new SKFont(Typeface.Value, 9);
        using var heading = new SKFont(Typeface.Value, 11) { Embolden = true };
        using var title = new SKFont(Typeface.Value, 21) { Embolden = true };
        using var paint = new SKPaint { IsAntialias = true };
        var page = 0;
        SKCanvas canvas = null!;
        var y = 0f;
        StartPage();
        foreach (var section in report.Rows.GroupBy(row => row.Section))
        {
            var needsHeading = true;
            foreach (var row in section)
            {
                ct.ThrowIfCancellationRequested();
                var display = row.Value is double hours ? row with { Value = Math.Round(hours, 2) } : row;
                var cells = display.Cells(Spanish);
                if (row.Value is null) cells[2] = "Sin datos";
                var lines = cells.Select((cell, index) =>
                    Wrap(cell, text, Columns[index + 1] - Columns[index] - 13)).ToArray();
                var height = lines.Max(cell => cell.Count) * LineHeight + 10;
                if (y + height + (needsHeading ? 40 : 0) > TableBottom)
                {
                    EndPage();
                    StartPage();
                    needsHeading = true;
                }
                if (needsHeading)
                {
                    DrawTableHeading(section.Key);
                    needsHeading = false;
                }
                for (var column = 0; column < lines.Length; column++)
                {
                    var alignRight = column == 2 && row.Value is int or double or decimal;
                    var x = alignRight ? Columns[column + 1] - 7 : Columns[column] + 7;
                    for (var line = 0; line < lines[column].Count; line++)
                        Draw(lines[column][line], x, y + 13 + LineHeight * line, text, Ink,
                            alignRight ? SKTextAlign.Right : SKTextAlign.Left);
                }
                y += height;
                Horizontal(y);
            }
            y += 10;
        }
        EndPage();
        pdf.Close();
        return buffer.ToArray();

        void StartPage()
        {
            canvas = pdf.BeginPage(Width, Height);
            page++;
            Draw("Playtrough  /  Reportes", Left, 41, heading, Accent);
            Horizontal(51);
            Draw(report.Title, Left, 82, title, Ink);
            y = 103;
            foreach (var line in Wrap(report.Scope, text, Right - Left))
            {
                Draw(line, Left, y, text, Muted);
                y += LineHeight;
            }
            Draw(report.Period, Left, y, text, Muted);
            Draw($"Generado {ReportExport.GeneratedLabel(generatedAt)} UTC", Left, y + LineHeight, text, Muted);
            y += 2 * LineHeight + 6;
        }

        void DrawTableHeading(string section)
        {
            Draw(section, Left, y + 12, heading, Ink);
            y += 20;
            paint.Color = new SKColor(239, 236, 249);
            canvas.DrawRect(Left, y, Right - Left, 20, paint);
            for (var index = 0; index < Headers.Length; index++)
                Draw(Headers[index], Columns[index] + 7, y + 13, text, Ink);
            y += 20;
        }

        void EndPage()
        {
            Horizontal(800);
            Draw("Playtrough", Left, 816, text, Muted);
            Draw($"Página {page}", Right, 816, text, Muted, SKTextAlign.Right);
            pdf.EndPage();
        }

        void Horizontal(float top)
        {
            paint.Color = Rule;
            paint.StrokeWidth = 0.5f;
            canvas.DrawLine(Left, top, Right, top, paint);
        }

        void Draw(string value, float x, float top, SKFont font, SKColor color, SKTextAlign alignment = SKTextAlign.Left)
        {
            paint.Color = color;
            canvas.DrawText(value, x, top, alignment, font, paint);
        }
    }

    private static List<string> Wrap(string value, SKFont font, float width)
    {
        var normalized = new StringBuilder();
        foreach (var rune in value.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune)) normalized.Append(' ');
            else if (Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Control or UnicodeCategory.Format))
                normalized.Append(font.ContainsGlyph(rune.Value) ? rune.ToString() : $"[U+{rune.Value:X4}]");
        }
        var remaining = normalized.ToString().Trim();
        var lines = new List<string>();
        while (font.MeasureText(remaining) > width)
        {
            var boundaries = StringInfo.ParseCombiningCharacters(remaining);
            if (boundaries.Length < 2) break;
            var end = boundaries[1];
            foreach (var boundary in boundaries.AsSpan(2))
            {
                if (font.MeasureText(remaining.AsSpan(0, boundary)) > width) break;
                end = boundary;
            }
            var space = remaining.LastIndexOf(' ', end);
            if (space > 0) end = space;
            lines.Add(remaining[..end].TrimEnd());
            remaining = remaining[end..].TrimStart();
        }
        lines.Add(remaining);
        return lines;
    }

    private static SKTypeface LoadTypeface()
    {
        using var stream = typeof(ReportPdf).Assembly.GetManifestResourceStream("Playtrough.Reports.DejaVuSans.ttf")
            ?? throw new InvalidOperationException("The embedded PDF typeface is missing.");
        return SKTypeface.FromStream(stream) ?? throw new InvalidOperationException("The PDF typeface could not be loaded.");
    }
}
