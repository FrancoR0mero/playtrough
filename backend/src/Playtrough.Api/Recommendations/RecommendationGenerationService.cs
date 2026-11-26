using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Playtrough.Api.Data;
using Playtrough.Api.Models;

namespace Playtrough.Api.Recommendations;

internal sealed record RecommendedGame(int GameId, string Name, string? CoverUrl, string GameDetailsUrl, string Reason);

internal sealed record RecommendationGenerationView(long Id, DateTime CreatedAt, DateTime ExpiresAt, bool LimitedContext,
    bool IsStale, IReadOnlyList<RecommendedGame> Items);

internal enum RecommendationGenerationFailure { NoCandidates, NoSuggestions, ContextChanged }

internal sealed class RecommendationGenerationException(RecommendationGenerationFailure failure)
    : Exception($"Recommendation generation failure: {failure}.")
{
    internal RecommendationGenerationFailure Failure { get; } = failure;
}

internal sealed class RecommendationGenerationService(AppDbContext db, RecommendationContextBuilder contexts,
    IRecommendationProvider provider, IOptions<RecommendationOptions> options, TimeProvider clock)
{
    private const string ProviderName = GeminiRecommendationProvider.ProviderName;
    private static readonly Regex Link = new(@"//|\bwww\.|\]\s*\(|\b(?:javascript|data|mailto):",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private readonly string promptVersion = Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(GeminiRecommendationProvider.SystemInstructions(options.Value))));

    internal async Task<RecommendationGenerationView> GenerateAsync(int userId, Guid operationId, CancellationToken ct = default)
    {
        if (operationId == Guid.Empty) throw new ArgumentException("An operation ID is required.", nameof(operationId));
        var existing = await FindOperationAsync(userId, operationId, ct);
        if (existing is not null) return await DescribeAsync(existing, await contexts.BuildAsync(userId, ct), ct);

        var initial = await contexts.BuildAsync(userId, ct);
        if (initial.CandidateIds.Count == 0) throw new RecommendationGenerationException(RecommendationGenerationFailure.NoCandidates);
        var result = await provider.GenerateAsync(initial.Payload, ct);
        Validate(result, initial.CandidateIds);
        if (result.Items.Count == 0) throw new RecommendationGenerationException(RecommendationGenerationFailure.NoSuggestions);

        try { return await PersistAsync(userId, operationId, initial, result, ct); }
        catch (DbUpdateException) when (!ct.IsCancellationRequested)
        {
            // Another request may have committed the same operation while Gemini was responding.
            var winner = await FindOperationAsync(userId, operationId, ct);
            if (winner is null) throw;
            return await DescribeAsync(winner, await contexts.BuildAsync(userId, ct), ct);
        }
    }

    internal async Task<RecommendationGenerationView?> LatestAsync(int userId, CancellationToken ct = default)
    {
        var generation = await Owned(userId).OrderByDescending(item => item.CreatedAt).ThenByDescending(item => item.Id)
            .FirstOrDefaultAsync(ct);
        return generation is null ? null : await DescribeAsync(generation, await contexts.BuildAsync(userId, ct), ct);
    }

    private IQueryable<RecommendationGeneration> Owned(int userId)
        => db.RecommendationGenerations.AsNoTracking().Where(item => item.UserId == userId).Include(item => item.Items);

    private Task<RecommendationGeneration?> FindOperationAsync(int userId, Guid operationId, CancellationToken ct)
        => Owned(userId).SingleOrDefaultAsync(item => item.OperationId == operationId, ct);

    private async Task<RecommendationGenerationView> PersistAsync(int userId, Guid operationId, RecommendationContext initial,
        RecommendationResult result, CancellationToken ct)
    {
        // Gemini never runs inside this transaction. Protect the final catalogue and player snapshot through the insert.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var current = await contexts.BuildAsync(userId, ct);
        if (initial.Version != current.Version || initial.Hash != current.Hash)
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
        var ids = generation.Items.Select(item => item.GameId).Intersect(context.CandidateIds).ToArray();
        var games = ids.Length == 0 ? [] : await db.Games.AsNoTracking().Where(game => ids.Contains(game.Id))
            .Select(game => new { game.Id, game.Name, game.CoverImageUrl }).ToArrayAsync(ct);
        var items = (from item in generation.Items
                     join game in games on item.GameId equals game.Id
                     orderby item.Position
                     select new RecommendedGame(game.Id, game.Name, CoverUrl(game.CoverImageUrl),
                         FormattableString.Invariant($"/api/games/local/{game.Id}"), item.Reason)).ToArray();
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
        if (result.Model != options.Value.Model || result.Items.Count > 3)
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
