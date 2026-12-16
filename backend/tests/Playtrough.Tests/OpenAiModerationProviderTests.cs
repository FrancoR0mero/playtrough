using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Playtrough.Api.Moderation;
using Xunit;

namespace Playtrough.Tests;

public sealed class OpenAiModerationProviderTests
{
    private const string Key = "test-secret-not-a-real-api-key";
    private const string Text = "La misión final del juego 🎮";
    private const string Response = """
        {"id":"modr-fixture","model":"omni-moderation-2024-09-26","results":[
          {"flagged":true,"categories":{"harassment":false,"violence/graphic":true},
          "category_scores":{"harassment":0.05,"violence/graphic":0.8}}]}
        """;

    [Fact]
    public async Task SendsOnlyTheTextAndModelAndMapsCategorySignals()
    {
        using var fixture = new Fixture(async (request, ct) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://api.openai.com/v1/moderations", request.RequestUri!.AbsoluteUri);
            Assert.Equal(new AuthenticationHeaderValue("Bearer", Key), request.Headers.Authorization);
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            Assert.Equal(new[] { "input", "model" }, json.RootElement.EnumerateObject().Select(field => field.Name).Order());
            Assert.Equal(Text, json.RootElement.GetProperty("input").GetString());
            Assert.Equal("omni-moderation-latest", json.RootElement.GetProperty("model").GetString());
            return Json(Response);
        });
        var result = await fixture.Provider.AnalyzeAsync(Text);
        Assert.Equal("omni-moderation-2024-09-26", result.Model);
        Assert.True(result.Flagged);
        Assert.Equal(new ModerationSignal(false, 0.05), result.Categories["harassment"]);
        Assert.Equal(new ModerationSignal(true, 0.8), result.Categories["violence/graphic"]);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("""{"model":"moderation","results":[{"flagged":false,"categories":{"hate":false},"category_scores":{}}]}""")]
    [InlineData("""{"model":"moderation","results":[{"flagged":false,"categories":{"hate":false},"category_scores":{"hate":1.2}}]}""")]
    [InlineData("""{"model":"moderation","results":[{"categories":{"hate":false},"category_scores":{"hate":0}}]}""")]
    public async Task OpaqueOrIncompleteResponsesCannotBeTreatedAsAnApproval(string body)
    {
        using var fixture = new Fixture((_, _) => Task.FromResult(Json(body)));
        await Failure(fixture, TextModerationFailure.InvalidResponse);
    }

    [Fact]
    public async Task StopsReadingAResponseOverTheLimitEvenWithUnknownLength()
    {
        using var fixture = new Fixture((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamingContent((stream, ct) => stream.WriteAsync(new byte[32_769], ct).AsTask()),
        }));
        await Failure(fixture, TextModerationFailure.InvalidResponse);
    }

    [Fact]
    public async Task ClassifiesQuotaRespectingRetryAfterWithoutRetainingTheErrorBody()
    {
        using var fixture = new Fixture((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests)
            {
                Content = new StringContent($"{Text} {Key}"),
            };
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(12));
            return Task.FromResult(response);
        });
        var error = await Failure(fixture, TextModerationFailure.RateLimited);
        Assert.Equal(TimeSpan.FromSeconds(12), error.RetryAfter);
        Assert.Null(error.InnerException);
        Assert.DoesNotContain(Text, error.ToString());
        Assert.DoesNotContain(Key, error.ToString());
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, "Temporary")]
    [InlineData(HttpStatusCode.Unauthorized, "Rejected")]
    [InlineData(HttpStatusCode.TemporaryRedirect, "Rejected")]
    public async Task ClassifiesServerAndCredentialFailures(HttpStatusCode status, string failure)
    {
        using var fixture = new Fixture((_, _) => Task.FromResult(new HttpResponseMessage(status)));
        await Failure(fixture, Enum.Parse<TextModerationFailure>(failure));
    }

    [Fact]
    public async Task DeadlineIncludesReadingTheBodyAndPreservesCallerCancellation()
    {
        using var fixture = new Fixture((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamingContent((_, ct) => Task.Delay(Timeout.InfiniteTimeSpan, ct)),
        }), settings => settings.TimeoutSeconds = 1);
        await Failure(fixture, TextModerationFailure.Timeout);
        using var caller = new CancellationTokenSource();
        var pending = fixture.Provider.AnalyzeAsync(Text, caller.Token);
        caller.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }

    [Fact]
    public async Task DisabledInvalidAndOverBudgetRequestsStayLocal()
    {
        using var disabled = new Fixture((_, _) => Task.FromResult(Json(Response)), settings => settings.Enabled = false);
        await Failure(disabled, TextModerationFailure.Disabled);
        Assert.Equal(0, disabled.Calls);

        using var enabled = new Fixture((_, _) => Task.FromResult(Json(Response)), settings =>
        {
            settings.RequestsPerMinute = 1;
            settings.MaxInputCharacters = 2;
        });
        var invalid = await Assert.ThrowsAsync<TextModerationException>(() => enabled.Provider.AnalyzeAsync("🎮🎮🎮"));
        Assert.Equal(TextModerationFailure.InvalidInput, invalid.Failure);
        Assert.Equal(0, enabled.Calls);
        await enabled.Provider.AnalyzeAsync("🎮🎮");
        var limited = await Assert.ThrowsAsync<TextModerationException>(() => enabled.Provider.AnalyzeAsync("a"));
        Assert.Equal(TextModerationFailure.RateLimited, limited.Failure);
        Assert.NotNull(limited.RetryAfter);
        Assert.Equal(1, enabled.Calls);
    }

    [Fact]
    public void OptionsOnlyAcceptTheKeyFromASecretProvider()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["TextModeration:Enabled"] = "true",
            ["TextModeration:ApiKey"] = "public-config-value",
        }).Build();
        using var invalid = new ServiceCollection().AddTextModeration(configuration).BuildServiceProvider();
        var error = Assert.Throws<OptionsValidationException>(() =>
            invalid.GetRequiredService<IOptions<TextModerationOptions>>().Value);
        Assert.Contains("TextModeration:ApiKey", error.Message);
        Assert.DoesNotContain("public-config-value", error.Message);

        var privateConfiguration = new ConfigurationBuilder().AddConfiguration(configuration)
            .AddEnvironmentVariables("PLAYTROUGHT_TEST_ISOLATED_").Build();
        privateConfiguration.Providers.OfType<EnvironmentVariablesConfigurationProvider>().Single().Set("TextModeration:ApiKey", Key);
        using var valid = new ServiceCollection().AddTextModeration(privateConfiguration).BuildServiceProvider();
        Assert.Equal(Key, valid.GetRequiredService<IOptions<TextModerationOptions>>().Value.ApiKey);
        Assert.IsType<OpenAiModerationProvider>(valid.GetRequiredService<ITextModerationProvider>());
    }

    private static async Task<TextModerationException> Failure(Fixture fixture, TextModerationFailure expected)
    {
        var error = await Assert.ThrowsAsync<TextModerationException>(() => fixture.Provider.AnalyzeAsync(Text));
        Assert.Equal(expected, error.Failure);
        return error;
    }

    private static HttpResponseMessage Json(string body)
        => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class Fixture : IDisposable
    {
        private readonly HttpClient client;
        private readonly TextModerationBudget budget;

        internal Fixture(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond,
            Action<TextModerationOptions>? configure = null)
        {
            var settings = new TextModerationOptions { Enabled = true, ApiKey = Key };
            configure?.Invoke(settings);
            var configured = Options.Create(settings);
            budget = new TextModerationBudget(configured);
            client = new HttpClient(new FixtureTransport((request, ct) =>
            {
                Calls++;
                return respond(request, ct);
            })) { Timeout = Timeout.InfiniteTimeSpan };
            Provider = new OpenAiModerationProvider(client, configured, budget, TimeProvider.System);
        }

        internal int Calls { get; private set; }
        internal ITextModerationProvider Provider { get; }

        public void Dispose()
        {
            client.Dispose();
            budget.Dispose();
        }
    }

    private sealed class FixtureTransport(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => send(request, ct);
    }

    private sealed class StreamingContent(Func<Stream, CancellationToken, Task> write) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => write(stream, CancellationToken.None);

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken ct) => write(stream, ct);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
