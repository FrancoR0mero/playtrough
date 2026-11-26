using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Models;
using Playtrough.Api.Services.Reports;
using Xunit;

namespace Playtrough.Tests;

public sealed class ReportExportTests
{
    [Fact]
    public async Task PersonalExportsKeepLibraryFiltersAndUseTheAuthenticatedOwner()
    {
        using var context = new GamesApiTestContext(clock: Clock());
        using var member = await context.AuthenticatedClientAsync();
        using var other = await context.AuthenticatedClientAsync();
        using var guest = context.Factory.CreateClient();
        await using var scope = context.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var owners = await db.Users.OrderBy(item => item.Id).Select(item => item.Id).ToArrayAsync();
        var included = Game(1, 2020, "=1+1");
        var excluded = Game(2, 2019, "Fuera del filtro");
        var privateGame = Game(3, 2020, "Otra cuenta");
        db.Games.AddRange(included, excluded, privateGame);
        await db.SaveChangesAsync();
        db.LibraryEntries.AddRange(Entry(owners[0], included), Entry(owners[0], excluded), Entry(owners[1], privateGame));
        await db.SaveChangesAsync();

        const string filter = "status=backlog&fromYear=2020&toYear=2020";
        const string route = "/api/reports/me/library";
        var data = (await member.GetFromJsonAsync<LibraryReportDto>($"{route}?{filter}"))!;
        using var file = await member.GetAsync($"{route}/export?format=csv&{filter}&userId={owners[1]}");
        var csv = await ReadCsv(file, "library");
        Assert.Equal(1, data.TotalGames);
        Assert.Contains($"\"Resumen\",\"\",\"Total de juegos\",{data.TotalGames},\"juegos\"", csv);
        Assert.Contains("\"Género\",\"'=1+1\",\"Cantidad\",1,\"juegos\"", csv);
        Assert.Contains("Por jugar. Lanzamientos de 2020 a 2020.", csv);
        Assert.DoesNotContain("Fuera del filtro", csv);
        Assert.DoesNotContain("Otra cuenta", csv);
        using var pdf = await member.GetAsync($"{route}/export?{filter}&format=pdf");
        await CheckPdf(pdf, "library");
        using var denied = await guest.GetAsync($"{route}/export?format=csv");
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        using var invalidYear = await member.GetAsync($"{route}/export?format=csv&fromYear=2021&toYear=2020");
        using var invalidFormat = await member.GetAsync($"{route}/export?format=xlsx");
        using var missingFormat = await member.GetAsync($"{route}/export");
        Assert.Equal(HttpStatusCode.BadRequest, invalidYear.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalidFormat.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missingFormat.StatusCode);

        const string activity = "/api/reports/me/activity/export?from=2026-02-01&to=2026-02-01";
        using var activityCsv = await member.GetAsync(activity + "&format=csv");
        Assert.Contains("\"Por mes\",\"2026-02\",\"Reseñas publicadas\",0,\"reseñas\"", await ReadCsv(activityCsv, "activity"));
        using var activityPdf = await member.GetAsync(activity + "&format=pdf");
        await CheckPdf(activityPdf, "activity");

        static Game Game(int id, int year, string genre) => new()
        {
            ExternalId = id, Provider = "fixture", Name = $"Juego {id}",
            FirstReleaseDate = new DateOnly(year, 1, 1), Genres = [genre],
        };
        static LibraryEntry Entry(int owner, Game game) => new()
        {
            UserId = owner, GameId = game.Id, Status = LibraryStatus.Backlog,
            AddedAt = new(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), StatusChangedOn = new(2025, 1, 1),
        };
    }

    [Fact]
    public async Task AdministrativeFilesRequireAdminAndRetainEmptyMetricsWithoutPersonalDetails()
    {
        using var context = new GamesApiTestContext(clock: Clock());
        using var admin = await context.AuthenticatedClientAsync("Admin");
        using var moderator = await context.AuthenticatedClientAsync("Moderator");
        using var member = await context.AuthenticatedClientAsync();
        using var guest = context.Factory.CreateClient();
        foreach (var (name, emptyMetric) in new[]
        {
            ("users", "\"Usuarios activos únicos\",0,\"cuentas\""),
            ("moderation", "\"Promedio hasta el primer cierre\",\"\",\"horas\""),
            ("subscriptions", "\"Activas al corte\",0,\"contratos\""),
        })
        {
            var route = $"/api/admin/reports/{name}/export";
            var csvUrl = route + "?format=csv&from=2026-02-01&to=2026-02-01";
            using var unauthorized = await guest.GetAsync(csvUrl);
            using var userDenied = await member.GetAsync(csvUrl);
            using var moderatorDenied = await moderator.GetAsync(route + "?format=pdf");
            Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, userDenied.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, moderatorDenied.StatusCode);
            using var file = await admin.GetAsync(csvUrl);
            var csv = await ReadCsv(file, name);
            Assert.Contains(emptyMetric, csv);
            Assert.Contains("2026-02-01 a 2026-02-01 UTC", csv);
            Assert.DoesNotContain("games_user", csv);
            using var pdf = await admin.GetAsync(route + "?format=pdf&from=2026-02-01&to=2026-02-01");
            await CheckPdf(pdf, name);
            using var invalid = await admin.GetAsync(route + "?format=pdf&from=2024-01-01&to=2026-02-01");
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
    }

    [Fact]
    public void CsvEscapesTextAndKeepsNumericNegativesAndPdfPaginatesRows()
    {
        var data = new ReportDocument("sample", "Título", "Alcance", "Período",
        [
            new("Importes", "  \u200b@fixture", "Métrica \"citada\"", -12.5m, "ARS"),
            new("Género", "Nombre, con coma\r\ny salto", "Cantidad", 1, "juegos"),
            new("Género", "\t＋1", "Cantidad", 2, "juegos"),
        ]);
        var bytes = ReportExport.WriteCsv(data, Clock().GetUtcNow(), default);
        Assert.True(bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble));
        var csv = Encoding.UTF8.GetString(bytes);
        Assert.Contains("\"'  \u200b@fixture\",\"Métrica \"\"citada\"\"\",-12.5,\"ARS\"", csv);
        Assert.Contains("\"Nombre, con coma\r\ny salto\"", csv);
        Assert.Contains("\"'\t＋1\"", csv);
        var row = data.Rows[0];
        Assert.False(ReportExport.Fits(data with { Rows = Enumerable.Repeat(row, ReportExport.MaxRows + 1).ToArray() }));
        Assert.False(ReportExport.Fits(data with { Rows = [row with { Detail = new string('x', 257) }] }));
        var many = data with { Rows = Enumerable.Repeat(row, 80).ToArray() };
        var pdf = Encoding.Latin1.GetString(ReportPdf.Write(many, Clock().GetUtcNow(), default));
        Assert.True(Regex.Matches(pdf, @"/Type\s*/Page\b").Count >= 3);
    }

    private static CatalogPersistenceClock Clock() => new() { UtcNow = new(2026, 2, 5, 12, 0, 0, TimeSpan.Zero) };

    private static async Task<string> ReadCsv(HttpResponseMessage response, string name)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains($"playtrough-{name}.csv", response.Content.Headers.ContentDisposition?.ToString());
        return await response.Content.ReadAsStringAsync();
    }

    private static async Task CheckPdf(HttpResponseMessage response, string name)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains($"playtrough-{name}.pdf", response.Content.Headers.ContentDisposition?.ToString());
        Assert.StartsWith("%PDF-", Encoding.Latin1.GetString(await response.Content.ReadAsByteArrayAsync()));
    }
}
