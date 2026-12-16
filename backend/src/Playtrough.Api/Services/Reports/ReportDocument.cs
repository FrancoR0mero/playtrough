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

    internal static ReportDocument LibraryProgress(LibraryProgressReportDto data)
    {
        var rows = new List<ReportRow>
        {
            new("Resumen", "", "Juegos agregados que siguen en la biblioteca", data.AddedGames, "juegos"),
            new("Por jugar al corte", Day(data.BacklogAsOf), "Total actual", data.BacklogCount, "juegos"),
        };
        foreach (var item in data.AddedByStatus)
        {
            var label = LibraryStatus(item.Status);
            rows.Add(new("Estado actual de los juegos agregados", label, "Cantidad", item.Count, "juegos"));
            rows.Add(new("Estado actual de los juegos agregados", label, "Proporción",
                Percentage(item.Count, data.AddedGames), "%"));
        }
        foreach (var item in data.OldestBacklog)
        {
            rows.Add(new("Pendientes más antiguos", item.Game, "Agregado el", Day(item.AddedOn), ""));
            rows.Add(new("Pendientes más antiguos", item.Game, "En biblioteca", item.DaysWaiting, "días"));
        }
        return new("library-progress", "Progreso de tu biblioteca",
            $"Estado al {Day(data.BacklogAsOf)} de los juegos agregados en el período que siguen en la biblioteca. " +
            "Terminado incluye Completado. La lista de pendientes abarca la biblioteca actual.",
            PeriodLabel(data.From, data.To), rows);
    }

    internal static ReportDocument PremiumFunnel(PremiumFunnelReportDto data)
    {
        ReportRow[] rows =
        [
            new("Etapas de conversión y renovación", "", "Checkouts iniciados", data.CheckoutsStarted, "contratos"),
            new("Etapas de conversión y renovación", "", "Confirmados por el proveedor", data.CheckoutsReady, "contratos"),
            new("Etapas de conversión y renovación", "", "Primer cobro aprobado", data.FirstPayments, "contratos"),
            new("Etapas de conversión y renovación", "", "Elegibles para renovar", data.EligibleForRenewal, "contratos"),
            new("Etapas de conversión y renovación", "", "Renovación aprobada", data.Renewed, "contratos"),
            new("Conversión", "", "Primer cobro sobre iniciados", Percentage(data.FirstPayments, data.CheckoutsStarted), "%"),
            new("Conversión", "", "Renovaron entre los elegibles", Percentage(data.Renewed, data.EligibleForRenewal), "%"),
            new("Renovaciones", "", "Períodos con rechazo registrado", data.RejectedRenewalPeriods, "períodos"),
            new("Renovaciones", "", "Períodos con aprobación posterior al rechazo", data.RecoveredRenewalPeriods, "períodos"),
        ];
        return new("premium-funnel", "Conversión y renovación Premium",
            "Contratos que iniciaron checkout durante el período. Son elegibles si finalizó su primer ciclo pagado o ya se registró un cobro de un ciclo posterior.",
            FormattableString.Invariant($"{PeriodLabel(data.From, data.To)} Corte {data.AsOf:yyyy-MM-dd HH:mm:ss} UTC."), rows);
    }

    internal static ReportDocument RecommendationUsefulness(RecommendationUsefulnessReportDto data)
    {
        var rows = new List<ReportRow>();
        AddRows("Resumen", "", data.Generations, data.Suggested, data.Helpful, data.Unhelpful, data.Unrated);
        foreach (var item in data.Months)
            AddRows("Por mes", Month(item.Month), item.Generations, item.Suggested, item.Helpful, item.Unhelpful, item.Unrated);
        return new("recommendations", "Utilidad de las recomendaciones",
            "Resultados agrupados por fecha de generación con la valoración actual de cada sugerencia.",
            PeriodLabel(data.From, data.To), rows);

        void AddRows(string section, string detail, int generations, int suggested, int helpful, int unhelpful, int unrated)
        {
            rows.Add(new(section, detail, "Generaciones", generations, "listas"));
            rows.Add(new(section, detail, "Juegos sugeridos", suggested, "sugerencias"));
            rows.Add(new(section, detail, "Valoradas como útiles", helpful, "sugerencias"));
            rows.Add(new(section, detail, "Valoradas como no útiles", unhelpful, "sugerencias"));
            rows.Add(new(section, detail, "Sin valoración", unrated, "sugerencias"));
            rows.Add(new(section, detail, "Utilidad entre las valoradas", Percentage(helpful, helpful + unhelpful), "%"));
            rows.Add(new(section, detail, "Sugerencias valoradas", Percentage(helpful + unhelpful, suggested), "%"));
        }
    }

    internal static ReportDocument ReviewEngagement(ReviewEngagementReportDto data, bool global)
    {
        var rows = new List<ReportRow>();
        if (!global) rows.AddRange(
        [
            new("Resumen", "", "Reseñas", data.Totals.Reviews, "reseñas"),
            new("Resumen", "", "Likes", data.Totals.Likes, "reacciones"),
            new("Resumen", "", "Dislikes", data.Totals.Dislikes, "reacciones"),
            new("Resumen", "", "Comentarios", data.Totals.Comments, "comentarios"),
            new("Resumen", "", "Likes entre las reacciones", Percentage(data.Totals.Likes, data.Totals.Likes + data.Totals.Dislikes), "%"),
        ]);
        AddRanking("Más likes", data.ByLikes);
        AddRanking("Más dislikes", data.ByDislikes);
        AddRanking("Más comentarios", data.ByComments);
        var scope = global ? "Reseñas públicas visibles para la cuenta autenticada." : "Reseñas vigentes de la cuenta autenticada.";
        var metrics = global ? "Reacciones de la reseña y de su publicación visible, más los comentarios de esa publicación."
            : "Reacciones directas y comentarios de la publicación asociada.";
        return new(global ? "reviews-global" : "reviews-personal", global ? "Ranking de reseñas de juegos" : "Impacto de mis reseñas",
            $"{scope} {metrics} Valores actuales.",
            data.From is { } from && data.To is { } to ? PeriodLabel(from, to) : "Todo el historial.", rows);

        void AddRanking(string section, IReadOnlyList<ReviewEngagementRow> ranking)
        {
            for (var index = 0; index < ranking.Count; index++)
            {
                var item = ranking[index];
                var position = (index + 1).ToString(CultureInfo.InvariantCulture);
                rows.Add(new(section, position, "Juego", GameLabel(item.Game), ""));
                rows.Add(new(section, position, "ID de reseña", item.ReviewId, ""));
                if (global) rows.Add(new(section, position, "Autor", item.Username, ""));
                rows.Add(new(section, position, "Publicada el", Day(DateOnly.FromDateTime(item.PublishedAt)), ""));
                rows.Add(new(section, position, "Likes", item.Likes, "reacciones"));
                rows.Add(new(section, position, "Dislikes", item.Dislikes, "reacciones"));
                rows.Add(new(section, position, "Comentarios", item.Comments, "comentarios"));
            }
        }
    }

    internal static ReportDocument GameTrends(GameTrendsReportDto data)
    {
        var rows = new List<ReportRow>();
        for (var index = 0; index < data.Games.Count; index++)
        {
            var item = data.Games[index];
            var place = (index + 1).ToString(CultureInfo.InvariantCulture);
            rows.Add(new("Ranking", place, "Juego", GameLabel(item.Game), ""));
            rows.Add(new("Ranking", place, "Período seleccionado", item.CurrentAdds, "personas"));
            rows.Add(new("Ranking", place, "Período anterior", item.PreviousAdds, "personas"));
            rows.Add(new("Ranking", place, "Variación", item.CurrentAdds - item.PreviousAdds, "personas"));
        }
        return new("games-trending", "Juegos en tendencia",
            "Altas registradas en bibliotecas públicas visibles para la cuenta autenticada. Cada persona cuenta una vez por juego y período.",
            $"Seleccionado del {PeriodLabel(data.From, data.To)} Anterior del {PeriodLabel(data.PreviousFrom, data.PreviousTo)}", rows);
    }

    private static string GameLabel(string game)
    {
        if (game.Length <= ReportExport.MaxCellLength) return game;
        var length = ReportExport.MaxCellLength - 1;
        if (char.IsHighSurrogate(game[length - 1])) length--;
        return game[..length] + "…";
    }

    private static string PeriodLabel(DateOnly from, DateOnly to) => FormattableString.Invariant($"{from:yyyy-MM-dd} a {to:yyyy-MM-dd} UTC.");
    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Month(DateOnly month) => month.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    private static decimal? Percentage(long count, long total) => total == 0 ? null : Math.Round(100m * count / total, 1);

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
