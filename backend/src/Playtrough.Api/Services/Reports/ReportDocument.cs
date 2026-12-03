using System.Globalization;
using Playtrough.Api.Dtos.Reports;

namespace Playtrough.Api.Services.Reports;

internal sealed record ReportRow(string Section, string Detail, string Metric, object? Value, string Unit)
{
    internal string[] Cells(CultureInfo culture) =>
        [Detail, Metric, Value is IFormattable number ? number.ToString(null, culture) : Value as string ?? "", Unit];
}

internal sealed record ReportDocument(string Name, string Title, string Scope, string Period, IReadOnlyList<ReportRow> Rows)
{
    internal static ReportDocument Library(LibraryReportDto data, LibraryReportQuery filter)
    {
        var rows = new List<ReportRow> { new("Resumen", "", "Total de juegos", data.TotalGames, "juegos") };
        rows.AddRange(data.ByStatus.Select(item => new ReportRow("Estado", LibraryStatus(item.Status), "Cantidad", item.Count, "juegos")));
        rows.AddRange(data.ByReleaseYear.Select(item => new ReportRow("Lanzamiento", item.Year.ToString(CultureInfo.InvariantCulture), "Cantidad", item.Count, "juegos")));
        rows.Add(new("Lanzamiento", "Sin año", "Cantidad", data.WithoutReleaseYear, "juegos"));
        rows.AddRange(data.ByRating.Select(item => new ReportRow("Puntuación", item.Rating.ToString(CultureInfo.InvariantCulture), "Cantidad", item.Count, "juegos")));
        rows.Add(new("Puntuación", "Sin puntuación", "Cantidad", data.WithoutRating, "juegos"));
        rows.AddRange(data.ByGenre.Select(item => new ReportRow("Género", item.Genre, "Cantidad", item.Count, "juegos")));
        rows.Add(new("Género", "Sin género", "Cantidad", data.WithoutGenre, "juegos"));
        var status = filter.Status is { } value ? LibraryStatus(value) : "Todos los estados";
        var years = (filter.FromYear, filter.ToYear) switch
        {
            ({ } from, { } to) => $"Lanzamientos de {from} a {to}",
            ({ } from, null) => $"Lanzamientos desde {from}",
            (null, { } to) => $"Lanzamientos hasta {to}",
            _ => "Todos los años de lanzamiento",
        };
        return new("library", "Estadísticas de tu biblioteca", "Biblioteca de la cuenta autenticada. Una puntuación se mide sobre 5.",
            $"{status}. {years}.", rows);
    }

    internal static ReportDocument Activity(ActivityReportDto data)
    {
        var rows = new List<ReportRow>
        {
            new("Resumen", "", "Días con actividad", data.ActiveDays, "días"),
            new("Resumen", "", "Racha al cierre", data.EndingStreak, "días"),
            new("Resumen", "", "Racha más larga", data.LongestStreak, "días"),
        };
        foreach (var item in data.Months)
        {
            var month = Month(item.Month);
            rows.Add(new("Por mes", month, "Cambios de biblioteca", item.LibraryChanges, "acciones"));
            rows.Add(new("Por mes", month, "Reseñas publicadas", item.ReviewsPublished, "reseñas"));
        }
        return new("activity", "Tu actividad y rachas", "Actividad de la cuenta autenticada.",
            PeriodLabel(data.From, data.To), rows);
    }

    internal static ReportDocument Users(UserActivityReportDto data)
    {
        var rows = new List<ReportRow>
        {
            new("Resumen", "", "Altas", data.Registrations, "cuentas"),
            new("Resumen", "", "Usuarios activos únicos", data.ActiveUsers, "cuentas"),
        };
        foreach (var item in data.Months)
        {
            var month = Month(item.Month);
            rows.Add(new("Por mes", month, "Altas", item.Registrations, "cuentas"));
            rows.Add(new("Por mes", month, "Usuarios activos", item.ActiveUsers, "cuentas"));
        }
        return new("users", "Usuarios y actividad", "Actividad de la plataforma. Cada cuenta activa suma una vez al total del período.",
            PeriodLabel(data.From, data.To), rows);
    }

    internal static ReportDocument Moderation(ModerationMetricsReportDto data)
    {
        var rows = new List<ReportRow>
        {
            new("Resumen", "", "Casos únicos", data.TotalCases, "casos"),
            new("Resumen", "", "Casos cerrados al menos una vez", data.CasesWithFirstClosure, "casos"),
            new("Resumen", "", "Promedio hasta el primer cierre", data.AverageResolutionHours, "horas"),
            new("Resumen", "", "Casos con intervención de IA", data.AiAssistedCases, "casos"),
            new("Resumen", "", "Intervención de IA sobre el total", Percentage(data.AiAssistedCases, data.TotalCases), "%"),
            new("Resumen", "", "Ocultamientos automáticos revisados", data.ReviewedAutomaticHides, "ocultamientos"),
            new("Resumen", "", "Ocultamientos automáticos revertidos", data.ReversedAutomaticHides, "ocultamientos"),
            new("Resumen", "", "Reversiones sobre revisados", Percentage(data.ReversedAutomaticHides, data.ReviewedAutomaticHides), "%"),
        };
        rows.AddRange(data.ByStatus.Select(item => new ReportRow("Estado actual", ModerationStatus(item.Status), "Cantidad", item.Count, "casos")));
        foreach (var item in data.AutomaticHideBreakdown)
        {
            var policy = item.PolicyVersionId?.ToString(CultureInfo.InvariantCulture) ?? "Sin registro";
            var detail = $"{item.Model ?? "Sin registro"} / Política {policy} / {item.Category ?? "Sin registro"}";
            rows.Add(new("Desglose de ocultamientos automáticos", detail, "Revisados", item.Reviewed, "ocultamientos"));
            rows.Add(new("Desglose de ocultamientos automáticos", detail, "Revertidos", item.Reversed, "ocultamientos"));
            rows.Add(new("Desglose de ocultamientos automáticos", detail, "Reversiones sobre revisados",
                Percentage(item.Reversed, item.Reviewed), "%"));
        }
        return new("moderation", "Métricas de moderación",
            "Casos creados en el período. La tasa solo representa los ocultamientos automáticos que llegaron a revisión.",
            PeriodLabel(data.From, data.To), rows);
    }

    internal static ReportDocument Subscriptions(SubscriptionMetricsReportDto data)
    {
        var cutoff = data.AsOf.ToString("yyyy-MM-dd HH:mm:ss.ffffff", CultureInfo.InvariantCulture);
        var rows = new List<ReportRow>
        {
            new("Acceso Premium", "", "Activas al corte", data.ActiveSubscriptions, "contratos"),
            new("Acceso Premium", "", "Altas iniciales", data.Activations, "contratos"),
            new("Acceso Premium", "", "Bajas de acceso", data.AccessLosses, "contratos"),
        };
        foreach (var item in data.ByCurrency)
        {
            rows.Add(new("Importes", item.Currency, "Cobros brutos", item.Gross, item.Currency));
            rows.Add(new("Importes", item.Currency, "Devoluciones", item.Refunds, item.Currency));
            rows.Add(new("Importes", item.Currency, "Ingresos estimados", item.EstimatedRevenue, item.Currency));
        }
        return new("subscriptions", "Métricas de suscripciones", "Contratos Premium. Importes por moneda, antes de comisiones e impuestos.",
            $"{PeriodLabel(data.From, data.To)} Corte {cutoff} UTC.", rows);
    }

    private static string PeriodLabel(DateOnly from, DateOnly to) => FormattableString.Invariant($"{from:yyyy-MM-dd} a {to:yyyy-MM-dd} UTC.");
    private static string Month(DateOnly month) => month.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    private static decimal? Percentage(int count, int total) => total == 0 ? null : Math.Round(100m * count / total, 1);

    private static string LibraryStatus(string status) => status switch
    {
        "playing" => "Jugando",
        "backlog" => "Por jugar",
        "beaten" => "Terminado",
        "completed" => "Completado",
        "abandoned" => "Abandonado",
        _ => status,
    };

    private static string ModerationStatus(string status) => status switch
    {
        "open" => "Abierto",
        "inReview" => "En revisión",
        "resolved" => "Resuelto",
        "dismissed" => "Descartado",
        _ => status,
    };
}
