using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Playtrough.Api.Data;
using Playtrough.Api.Models;

namespace Playtrough.Api.Recommendations;

public sealed record RecommendedGame(int GameId, string Name, string? CoverUrl, string GameDetailsUrl, string Reason,
    bool? IsHelpful = null);

public sealed record RecommendationGenerationView(long Id, DateTime CreatedAt, DateTime ExpiresAt, bool LimitedContext,
    bool IsStale, IReadOnlyList<RecommendedGame> Items);

internal enum RecommendationGenerationFailure { NoCandidates, NoNewCandidates, NoSuggestions, ContextChanged }

internal sealed class RecommendationGenerationException(RecommendationGenerationFailure failure)
    : Exception($"Recommendation generation failure: {failure}.")
{
    internal RecommendationGenerationFailure Failure { get; } = failure;
}

internal sealed class RecommendationGenerationService(AppDbContext db, RecommendationContextBuilder contexts,
    IRecommendationProvider provider, IOptions<RecommendationOptions> options, TimeProvider clock)
{
    private const string ProviderName = GeminiRecommendationProvider.ProviderName;
    private const int RotationWindow = 3;
    private static readonly Regex Link = new(@"//|\bwww\.|\]\s*\(|\b(?:javascript|data|mailto):",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private readonly string promptVersion = Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(GeminiRecommendationProvider.SystemInstructions(options.Value))));

    internal async Task<RecommendationGenerationView> GenerateAsync(int userId, Guid operationId, CancellationToken ct = default,
        Func<CancellationToken, Task>? consumeReservation = null)
    {
        if (operationId == Guid.Empty) throw new ArgumentException("An operation ID is required.", nameof(operationId));
        var existing = await ByOperationAsync(userId, operationId, ct);
        if (existing is not null) return existing;

        var recent = await FindRecentAsync(userId, ct);
        var initial = await contexts.BuildAsync(userId, ct, ExcludedGames(recent));
        if (initial.CandidateIds.Count == 0) throw new RecommendationGenerationException(RecommendationGenerationFailure.NoCandidates);
        var (payload, candidates) = initial.GenerationInput!;
        if (candidates.Count == 0) throw new RecommendationGenerationException(RecommendationGenerationFailure.NoNewCandidates);
        var result = await provider.GenerateAsync(payload, ct);
        Validate(result, candidates);
        if (result.Items.Count == 0) throw new RecommendationGenerationException(RecommendationGenerationFailure.NoSuggestions);

        try { return await PersistAsync(userId, operationId, initial, result, consumeReservation, recent, ct); }
        catch (Exception error) when (!ct.IsCancellationRequested && error is
            (DbUpdateException or RecommendationGenerationException { Failure: RecommendationGenerationFailure.ContextChanged }))
        {
            // Another request may have committed the same operation while Gemini was responding.
            var winner = await FindOperationAsync(userId, operationId, ct);
            if (winner is null) throw;
            return await DescribeAsync(winner, await contexts.BuildAsync(userId, ct), ct);
        }
    }

    internal async Task<RecommendationGenerationView?> ByOperationAsync(int userId, Guid operationId, CancellationToken ct)
    {
        var existing = await FindOperationAsync(userId, operationId, ct);
        return existing is null ? null : await DescribeAsync(existing, await contexts.BuildAsync(userId, ct), ct);
    }

    internal async Task<RecommendationGenerationView?> LatestAsync(int userId, CancellationToken ct = default)
    {
        var generation = await FindLatestAsync(userId, ct);
        return generation is null ? null : await DescribeAsync(generation, await contexts.BuildAsync(userId, ct), ct);
    }

    internal async Task<RecommendationGenerationView?> CompatibleAsync(int userId, CancellationToken ct)
    {
        var latest = await LatestAsync(userId, ct);
        return latest is { IsStale: false } ? latest : null;
    }

    internal async Task<bool> SetFeedbackAsync(int userId, long generationId, int gameId, bool? isHelpful, CancellationToken ct)
    {
        var item = db.Set<RecommendationItem>().Where(item => item.GenerationId == generationId && item.GameId == gameId
            && db.RecommendationGenerations.Any(generation => generation.Id == item.GenerationId && generation.UserId == userId));
        var matched = await item.ExecuteUpdateAsync(set => set.SetProperty(item => item.IsHelpful, isHelpful), ct);
        // A provider may report only changed rows when a request repeats the saved value.
        return matched > 0 || await item.AnyAsync(ct);
    }

    private IQueryable<RecommendationGeneration> Owned(int userId)
        => db.RecommendationGenerations.AsNoTracking().Where(item => item.UserId == userId).Include(item => item.Items);

    private Task<RecommendationGeneration?> FindOperationAsync(int userId, Guid operationId, CancellationToken ct)
        => Owned(userId).SingleOrDefaultAsync(item => item.OperationId == operationId, ct);

    private Task<RecommendationGeneration?> FindLatestAsync(int userId, CancellationToken ct)
        => NewestFirst(userId).FirstOrDefaultAsync(ct);

    private Task<RecommendationGeneration[]> FindRecentAsync(int userId, CancellationToken ct)
        => NewestFirst(userId).Take(RotationWindow).ToArrayAsync(ct);

    private IOrderedQueryable<RecommendationGeneration> NewestFirst(int userId)
        => Owned(userId).OrderByDescending(item => item.CreatedAt).ThenByDescending(item => item.Id);

    private static HashSet<int> ExcludedGames(IEnumerable<RecommendationGeneration> generations)
        => generations.SelectMany(generation => generation.Items).Select(item => item.GameId).ToHashSet();

    private async Task<RecommendationGenerationView> PersistAsync(int userId, Guid operationId, RecommendationContext initial,
        RecommendationResult result, Func<CancellationToken, Task>? consumeReservation, RecommendationGeneration[] recent,
        CancellationToken ct)
    {
        // Gemini never runs inside this transaction. Protect the final catalogue and player snapshot through the insert.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (consumeReservation is not null) await consumeReservation(ct);
        var currentRecent = await FindRecentAsync(userId, ct);
        var current = await contexts.BuildAsync(userId, ct, ExcludedGames(currentRecent));
        if (initial.Version != current.Version || initial.Hash != current.Hash
            || !recent.Select(item => item.Id).SequenceEqual(currentRecent.Select(item => item.Id))
            || initial.GenerationInput!.Payload.GetRawText() != current.GenerationInput!.Payload.GetRawText())
            throw new RecommendationGenerationException(RecommendationGenerationFailure.ContextChanged);

        var now = clock.GetUtcNow().UtcDateTime;
        var generation = new RecommendationGeneration
        {
            UserId = userId, OperationId = operationId, ContextVersion = current.Version, ContextHash = current.Hash,
            Provider = ProviderName, Model = result.Model, PromptVersion = promptVersion,
            LimitedContext = current.LimitedContext, CreatedAt = now, ExpiresAt = now.AddHours(24),
        };
        for (var index = 0; index < result.Items.Count; index++)
        {
            var item = result.Items[index];
            generation.Items.Add(new RecommendationItem { GameId = item.GameId, Position = index, Reason = item.Reason.Trim() });
        }
        db.RecommendationGenerations.Add(generation);
        try
        {
            await db.SaveChangesAsync(ct);
            var view = await DescribeAsync(generation, current, ct);
            await transaction.CommitAsync(ct);
            return view;
        }
        finally
        {
            foreach (var item in generation.Items.ToArray()) db.Entry(item).State = EntityState.Detached;
            db.Entry(generation).State = EntityState.Detached;
        }
    }

    private async Task<RecommendationGenerationView> DescribeAsync(RecommendationGeneration generation,
        RecommendationContext context, CancellationToken ct)
    {
        var ids = generation.Items.Select(item => item.GameId).Where(context.AvailableGameIds.Contains).ToArray();
        var games = ids.Length == 0 ? [] : await db.Games.AsNoTracking().Where(game => ids.Contains(game.Id))
            .Select(game => new { game.Id, game.Name, game.CoverImageUrl }).ToArrayAsync(ct);
        var items = (from item in generation.Items
                     join game in games on item.GameId equals game.Id
                     orderby item.Position
                     select new RecommendedGame(game.Id, game.Name, CoverUrl(game.CoverImageUrl),
                         FormattableString.Invariant($"/api/games/local/{game.Id}"), item.Reason, item.IsHelpful)).ToArray();
        var isStale = generation.ExpiresAt <= clock.GetUtcNow().UtcDateTime || generation.ContextHash != context.Hash
            || generation.ContextVersion != context.Version || generation.Provider != ProviderName
            || generation.Model != options.Value.Model || generation.PromptVersion != promptVersion || items.Length != generation.Items.Count;
        return new(generation.Id, generation.CreatedAt, generation.ExpiresAt, generation.LimitedContext, isStale, items);
    }

    private static string? CoverUrl(string? url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.UserInfo.Length == 0
            ? url : null;

    private void Validate(RecommendationResult result, IReadOnlyList<int> candidates)
    {
        if (result.Model != options.Value.Model || result.Items.Count > GeminiRecommendationProvider.MaxItems)
            throw new RecommendationProviderException(RecommendationFailure.InvalidResponse);
        var seen = new HashSet<int>();
        foreach (var item in result.Items)
        {
            if (item is null || !candidates.Contains(item.GameId) || !seen.Add(item.GameId) || string.IsNullOrWhiteSpace(item.Reason)
                || item.Reason.Length > 480 || item.Reason.EnumerateRunes().Count() > 240
                || item.Reason.Any(character => char.IsControl(character) || character is '<' or '>')
                || Link.IsMatch(item.Reason))
                throw new RecommendationProviderException(RecommendationFailure.InvalidResponse);
        }
    }
}
