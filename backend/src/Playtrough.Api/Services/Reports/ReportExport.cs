using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Mvc;

namespace Playtrough.Api.Services.Reports;

internal static class ReportExport
{
    internal const string FormatPattern = "^(csv|pdf)$";
    internal const int MaxRows = 2000;
    internal const int MaxCellLength = 256;
    private const int MaxCharacters = 256 * 1024;

    internal static async Task<IActionResult> FromAsync<T>(Task<ActionResult<T>> read, string format,
        Func<T, ReportDocument> document, ControllerBase controller, DateTimeOffset generatedAt, CancellationToken ct)
    {
        var result = await read;
        if (result.Result is not null) return result.Result;

        ct.ThrowIfCancellationRequested();
        var report = document(result.Value!);
        if (!Fits(report))
            return controller.Problem(statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "El informe supera el tamaño disponible para exportar.",
                detail: "Reducí el alcance del informe y volvé a intentar.");

        var extension = format == "pdf" ? "pdf" : "csv";
        var mediaType = extension == "pdf" ? "application/pdf" : "text/csv; charset=utf-8";
        var bytes = extension == "pdf" ? ReportPdf.Write(report, generatedAt, ct) : WriteCsv(report, generatedAt, ct);
        return controller.File(bytes, mediaType, $"playtrough-{report.Name}.{extension}");
    }

    internal static bool Fits(ReportDocument report)
    {
        if (report.Rows.Count > MaxRows) return false;
        var characters = 0;
        foreach (var row in report.Rows)
        {
            foreach (var cell in row.Cells(CultureInfo.InvariantCulture).Prepend(row.Section))
            {
                characters += cell.Length;
                if (cell.Length > MaxCellLength || characters > MaxCharacters) return false;
            }
        }
        return true;
    }

    internal static byte[] WriteCsv(ReportDocument report, DateTimeOffset generatedAt, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        using (var writer = new StreamWriter(buffer, new UTF8Encoding(true), leaveOpen: true) { NewLine = "\r\n" })
        {
            writer.WriteLine("Sección,Detalle,Métrica,Valor,Unidad");
            Write(new("Informe", "", "Título", report.Title, ""));
            Write(new("Informe", "", "Alcance", report.Scope, ""));
            Write(new("Informe", "", "Período o filtros", report.Period, ""));
            Write(new("Informe", "", "Generado", GeneratedLabel(generatedAt), "UTC"));
            foreach (var row in report.Rows)
            {
                ct.ThrowIfCancellationRequested();
                Write(row);
            }

            void Write(ReportRow row)
            {
                var cells = row.Cells(CultureInfo.InvariantCulture);
                var value = row.Value is int or long or double or decimal ? cells[2] : QuoteText(cells[2]);
                writer.WriteLine(string.Join(',', QuoteText(row.Section), QuoteText(cells[0]),
                    QuoteText(cells[1]), value, QuoteText(cells[3])));
            }
        }
        return buffer.ToArray();
    }

    internal static string GeneratedLabel(DateTimeOffset generatedAt)
        => generatedAt.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static string QuoteText(string text)
    {
        var first = 0;
        while (first < text.Length && (char.IsWhiteSpace(text[first]) || char.IsControl(text[first])
               || char.GetUnicodeCategory(text[first]) == UnicodeCategory.Format)) first++;
        if ((text.Length > 0 && text[0] is '\r' or '\n' or '\t')
            || (first < text.Length && text[first] is '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠'))
            text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
}
