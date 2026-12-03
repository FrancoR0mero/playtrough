using System.Text.Json.Serialization;

namespace Playtrough.Api.Recommendations;

public sealed record GenerateRecommendationsRequest(Guid OperationId, bool Refresh = false);
public sealed record RecommendationFeedbackRequest([property: JsonRequired] bool? IsHelpful);
public sealed record RecommendationStateView(bool Available, RecommendationGenerationView? Generation);
public sealed record RecommendationRequestView(string Source, RecommendationGenerationView Generation);

public sealed class RecommendationRequests
{
    private readonly RecommendationQuota quota;
    private readonly RecommendationGenerationService generations;
    private readonly ILogger<RecommendationRequests> logger;

    internal RecommendationRequests(RecommendationQuota quota, RecommendationGenerationService generations,
        ILogger<RecommendationRequests> logger)
    {
        this.quota = quota;
        this.generations = generations;
        this.logger = logger;
    }

    internal Task<RecommendationQuotaView> QuotaAsync(int userId, CancellationToken ct) => quota.ReadAsync(userId, ct);

    internal Task<bool> SetFeedbackAsync(int userId, long generationId, int gameId, RecommendationFeedbackRequest request,
        CancellationToken ct)
        => generations.SetFeedbackAsync(userId, generationId, gameId, request.IsHelpful, ct);

    internal async Task<RecommendationStateView> CurrentAsync(int userId, CancellationToken ct)
    {
        var usage = await quota.ReadAsync(userId, ct);
        if (!usage.Available) return new(false, null);
        var generation = await generations.LatestAsync(userId, ct);
        return new(true, generation);
    }

    internal async Task<RecommendationRequestView> GenerateAsync(int userId, GenerateRecommendationsRequest request, CancellationToken ct)
    {
        if (!(await quota.ReadAsync(userId, ct)).Available)
            throw new RecommendationQuotaException(RecommendationQuotaFailure.Disabled);
        var cached = await CachedAsync(userId, request, ct);
        if (cached is not null) return new("cache", cached);

        Guid lease;
        try { lease = await quota.ReserveAsync(userId, ct); }
        catch (RecommendationQuotaException error) when (error.Failure is RecommendationQuotaFailure.LimitReached or RecommendationQuotaFailure.AttemptsReached)
        {
            // A previous request may have filled the cache and used the last permit since the first read.
            cached = await CachedAsync(userId, request, ct);
            if (cached is not null) return new("cache", cached);
            throw;
        }
        var failed = false;
        try
        {
            cached = await CachedAsync(userId, request, ct);
            if (cached is not null) return new("cache", cached);
            failed = true;
            var generated = await generations.GenerateAsync(userId, request.OperationId, ct,
                token => quota.ConsumeAsync(userId, lease, token));
            failed = false;
            return new("generated", generated);
        }
        catch (RecommendationQuotaException)
        {
            failed = false;
            throw;
        }
        catch (RecommendationGenerationException error) when (error.Failure is
            RecommendationGenerationFailure.NoCandidates or RecommendationGenerationFailure.NoNewCandidates)
        {
            failed = false;
            throw;
        }
        finally
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try { await quota.ReleaseAsync(userId, lease, failed, deadline.Token); }
            catch (Exception error) { logger.LogWarning("Recommendation reservation cleanup failed ({FailureType}).", error.GetType().Name); }
        }
    }

    private async Task<RecommendationGenerationView?> CachedAsync(int userId, GenerateRecommendationsRequest request, CancellationToken ct)
    {
        var operation = await generations.ByOperationAsync(userId, request.OperationId, ct);
        if (operation is not null || request.Refresh) return operation;
        return await generations.CompatibleAsync(userId, ct);
    }
}
