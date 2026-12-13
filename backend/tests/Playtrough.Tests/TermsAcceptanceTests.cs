using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Auth;
using Playtrough.Api.Models;
using Playtrough.Api.Services.Contracts;
using Playtrough.Api.Services.Implementations;
using Xunit;

namespace Playtrough.Tests;

public sealed class TermsAcceptanceTests
{
    [Fact]
    public async Task DefaultDocumentIsPublicAndRequiresAcceptanceForNewAccounts()
    {
        using var app = new GamesApiTestContext();
        using var guest = app.Factory.CreateClient();
        var document = await guest.GetFromJsonAsync<TermsDocument>("/api/terms");
        Assert.NotNull(document);
        Assert.Null(document.Version);
        Assert.Equal(TermsService.DefaultRegistrationVersion, document.RegistrationVersion);
        Assert.Equal("Franco Romero", document.Responsible);
        Assert.Equal("playtroughapp@gmail.com", document.Contact);
        Assert.NotEmpty(document.Terms);
        Assert.NotEmpty(document.Privacy);

        var registration = new RegisterRequestDto
        {
            Email = "terms-draft@example.invalid", Username = "terms_draft", Password = LoginApiFactory.Password,
        };
        using var missing = await guest.PostAsJsonAsync("/api/auth/register", registration);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Contains("terms_required", await missing.Content.ReadAsStringAsync());
        using var created = await guest.PostAsJsonAsync("/api/auth/register",
            registration with { AcceptedTermsVersion = document.RegistrationVersion });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        await using var scope = app.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var acceptance = await db.Set<TermsAcceptance>().SingleAsync();
        Assert.Equal(document.RegistrationVersion, acceptance.Version);
    }

    [Fact]
    public async Task RequiresThePublishedVersionForRegistrationAndProtectedRoutes()
    {
        var clock = new CatalogPersistenceClock { UtcNow = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero) };
        using var app = new GamesApiTestContext(clock: clock, configure: services =>
            services.Configure<TermsSettings>(options =>
            {
                options.Version = "v2";
                options.EffectiveOn = "2026-12-08";
                options.Responsible = "Responsable de prueba";
                options.Contact = "procedural@example.invalid";
                var sections = new[] { new TermsSection { Title = "Ejemplo", Paragraphs = ["Documento de prueba."] } };
                options.Terms = sections;
                options.Privacy = sections;
            }));

        using var guest = app.Factory.CreateClient();
        var document = await guest.GetFromJsonAsync<TermsDocument>("/api/terms");
        Assert.Equal("v2", document!.Version);
        Assert.Equal("v2", document.RegistrationVersion);
        using var anonymousAcceptance = await guest.PostAsJsonAsync("/api/terms/accept", new { version = "v2" });
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousAcceptance.StatusCode);

        var registration = new RegisterRequestDto
        {
            Email = "terms-user@example.invalid", Username = "terms_user", Password = LoginApiFactory.Password,
        };
        using var missing = await guest.PostAsJsonAsync("/api/auth/register", registration);
        using var obsolete = await guest.PostAsJsonAsync("/api/auth/register", registration with { AcceptedTermsVersion = "v1" });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, obsolete.StatusCode);
        using var created = await guest.PostAsJsonAsync("/api/auth/register", registration with { AcceptedTermsVersion = "v2" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        using var existing = await app.AuthenticatedClientAsync();
        using var layout = await existing.GetAsync("/api/reports/me/library");
        Assert.Equal(HttpStatusCode.Forbidden, layout.StatusCode);
        Assert.Contains("terms_required", await layout.Content.ReadAsStringAsync());
        using var subscription = await existing.GetAsync("/api/subscriptions/me");
        Assert.Equal(HttpStatusCode.OK, subscription.StatusCode);
        using var login = await guest.PostAsJsonAsync("/api/auth/login",
            new { identifier = "games_user_1", password = LoginApiFactory.Password });
        login.EnsureSuccessStatusCode();
        var session = (await login.Content.ReadFromJsonAsync<LoginResponseDto>())!;
        Assert.Equal("v2", session.RequiredTermsVersion);
        using var renewed = await guest.PostAsJsonAsync("/api/auth/refresh", new { session.RefreshToken });
        renewed.EnsureSuccessStatusCode();
        Assert.Equal("v2", (await renewed.Content.ReadFromJsonAsync<RefreshResponseDto>())!.RequiredTermsVersion);
        using var stale = await existing.PostAsJsonAsync("/api/terms/accept", new { version = "v1" });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var accepted = await existing.PostAsJsonAsync("/api/terms/accept", new { version = "v2" });
        using var repeated = await existing.PostAsJsonAsync("/api/terms/accept", new { version = "v2" });
        Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, repeated.StatusCode);
        using var unlocked = await existing.GetAsync("/api/reports/me/library");
        Assert.Equal(HttpStatusCode.OK, unlocked.StatusCode);

        await using var scope = app.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var saved = await db.Set<TermsAcceptance>().OrderBy(item => item.UserId).ToArrayAsync();
        Assert.Equal(2, saved.Length);
        Assert.All(saved, item =>
        {
            Assert.Equal("v2", item.Version);
            Assert.Equal(clock.UtcNow.UtcDateTime, item.AcceptedAt);
        });
    }
}
