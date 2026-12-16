using System.Collections.ObjectModel;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Playtrough.Api.Moderation;

internal sealed class OpenAiModerationProvider(HttpClient http, IOptions<TextModerationOptions> options,
    TextModerationBudget budget, TimeProvider clock) : ITextModerationProvider
{
    private static readonly Uri Endpoint = new("https://api.openai.com/v1/moderations");
    private const int MaxResponseBytes = 32_768;

    public async Task<TextModerationResult> AnalyzeAsync(string text, CancellationToken ct = default, string? model = null)
    {
        ct.ThrowIfCancellationRequested();
        var settings = options.Value;
        if (!settings.Enabled) throw new TextModerationException(TextModerationFailure.Disabled);
        if (string.IsNullOrWhiteSpace(text) || text.Length > settings.MaxInputCharacters * 2
            || text.EnumerateRunes().Count() > settings.MaxInputCharacters)
            throw new TextModerationException(TextModerationFailure.InvalidInput);
        model ??= settings.Model;
        if (!TextModerationOptions.IsModelIdentifier(model)) throw new TextModerationException(TextModerationFailure.InvalidInput);
        budget.Acquire();

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(settings.TimeoutSeconds), clock);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
        {
            Content = JsonContent.Create(new { model, input = text }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiKey);
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, operation.Token);
            if (!response.IsSuccessStatusCode) throw Failure(response);
            if (response.Content.Headers.ContentLength > MaxResponseBytes) throw InvalidResponse();
            await response.Content.LoadIntoBufferAsync(MaxResponseBytes, operation.Token);
            await using var body = await response.Content.ReadAsStreamAsync(operation.Token);
            using var json = await JsonDocument.ParseAsync(body, cancellationToken: operation.Token);
            return Parse(json.RootElement);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TextModerationException(TextModerationFailure.Timeout);
        }
        catch (JsonException)
        {
            throw InvalidResponse();
        }
        catch (HttpRequestException error) when (error.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            throw InvalidResponse();
        }
        catch (Exception error) when (error is HttpRequestException or IOException)
        {
            throw new TextModerationException(TextModerationFailure.Temporary);
        }
    }

    private TextModerationException Failure(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var header = response.Headers.RetryAfter;
            var retry = header?.Delta ?? (header?.Date is { } date ? date - clock.GetUtcNow() : null);
            return new(TextModerationFailure.RateLimited, retry > TimeSpan.Zero ? retry : null);
        }

        return new(response.StatusCode == HttpStatusCode.RequestTimeout || (int)response.StatusCode >= 500
            ? TextModerationFailure.Temporary : TextModerationFailure.Rejected);
    }

    private static TextModerationResult Parse(JsonElement root)
    {
        if (!Field(root, "model", JsonValueKind.String, out var model)
            || !TextModerationOptions.IsModelIdentifier(model.GetString())
            || !Field(root, "results", JsonValueKind.Array, out var results) || results.GetArrayLength() != 1)
            throw InvalidResponse();

        var item = results[0];
        if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("flagged", out var flagged)
            || !IsBoolean(flagged)
            || !Field(item, "categories", JsonValueKind.Object, out var categories)
            || !Field(item, "category_scores", JsonValueKind.Object, out var scores))
            throw InvalidResponse();

        var values = new Dictionary<string, ModerationSignal>(StringComparer.Ordinal);
        foreach (var category in categories.EnumerateObject())
        {
            if (!TextModerationOptions.IsModelIdentifier(category.Name.Replace('/', '-')) || !IsBoolean(category.Value)
                || !Field(scores, category.Name, JsonValueKind.Number, out var score)
                || !score.TryGetDouble(out var value) || !double.IsFinite(value) || value is < 0 or > 1
                || !values.TryAdd(category.Name, new ModerationSignal(category.Value.GetBoolean(), value)))
                throw InvalidResponse();
        }
        if (values.Count == 0 || values.Count != scores.EnumerateObject().Count())
            throw InvalidResponse();

        return new(model.GetString()!, flagged.GetBoolean(), new ReadOnlyDictionary<string, ModerationSignal>(values));
    }

    private static bool IsBoolean(JsonElement field) => field.ValueKind is JsonValueKind.True or JsonValueKind.False;

    private static bool Field(JsonElement element, string name, JsonValueKind kind, out JsonElement value)
    {
        value = default;
        return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out value) && value.ValueKind == kind;
    }

    private static TextModerationException InvalidResponse() => new(TextModerationFailure.InvalidResponse);
}
