using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Playtrough.Api.Data;
using Playtrough.Api.Models;

namespace Playtrough.Api.Recommendations;

internal sealed record RecommendationContext(int Version, string Hash, JsonElement Payload,
    bool LimitedContext, IReadOnlyList<int> CandidateIds, IReadOnlySet<int> AvailableGameIds,
    RecommendationInput? GenerationInput);

internal sealed record RecommendationInput(JsonElement Payload, IReadOnlyList<int> CandidateIds);

internal sealed class RecommendationContextBuilder(AppDbContext db, IOptions<RecommendationOptions> options, TimeProvider clock)
{
    private const int Version = 2;
    private const int LibrarySample = 30;
    private const int CatalogSample = 300;
    private const int MaxCandidates = 12;
    private const int MaxSignals = 8;
    private const int FeedbackSample = 60;
    private const int MaxGenres = 4;
    private const int MaxGenreLength = 24;
    private const int MaxTitleLength = 64;

    internal async Task<RecommendationContext> BuildAsync(int userId, CancellationToken ct = default,
        IReadOnlySet<int>? excludedFromGeneration = null)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var games = db.Games.AsNoTracking().Where(game => game.Name != "" && !game.Name.StartsWith("Juego #")
            && (game.MetadataExpiresAt == null || game.MetadataExpiresAt > now));
        var own = db.LibraryEntries.AsNoTracking().Where(entry => entry.UserId == userId);
        var visibleReviews = db.Reviews.AsNoTracking().Where(review => review.UserId == userId && !review.HiddenByModeration);
        var libraryGames = from entry in own
                           join game in games on entry.GameId equals game.Id
                           orderby entry.StatusChangedOn descending, entry.AddedAt descending, entry.GameId descending
                           select new { entry.Status, Game = new GameTitle(game.Id, game.Name, game.Genres) };
        // Keep the catalogue and library reads consistent within a build.
        var isolation = db.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite"
            ? IsolationLevel.Serializable : IsolationLevel.RepeatableRead;
        await using var snapshot = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(isolation, ct)
            : null;
        var backlog = await libraryGames.Where(item => item.Status == LibraryStatus.Backlog)
            .Select(item => item.Game).Take(LibrarySample).ToArrayAsync(ct);
        var finished = await libraryGames.Where(item => item.Status == LibraryStatus.Beaten || item.Status == LibraryStatus.Completed)
            .Select(item => item.Game).Take(MaxSignals).ToArrayAsync(ct);
        var favorites = await (from review in visibleReviews
                               join game in games on review.GameId equals game.Id
                               where review.Rating >= 4m
                               orderby (double)review.Rating descending, review.Id descending
                               select new RatedTitle(game.Id, game.Name, game.Genres, review.Rating))
            .Take(MaxSignals).ToArrayAsync(ct);
        var feedback = await (from generation in db.RecommendationGenerations.AsNoTracking()
                              join item in db.Set<RecommendationItem>() on generation.Id equals item.GenerationId
                              join game in db.Games.AsNoTracking() on item.GameId equals game.Id
                              where generation.UserId == userId && item.IsHelpful != null
                              orderby generation.CreatedAt descending, generation.Id descending, item.Position
                              select new { item.GameId, item.IsHelpful, game.Genres })
            .Take(FeedbackSample).ToArrayAsync(ct);
        var catalog = await games.Where(game => !own.Any(entry => entry.GameId == game.Id)
                && !visibleReviews.Any(review => review.GameId == game.Id))
            .OrderByDescending(game => game.RatingCount).ThenByDescending(game => game.Id)
            .Take(CatalogSample)
            .Select(game => new GameTitle(game.Id, game.Name, game.Genres)).ToArrayAsync(ct);
        if (snapshot is not null) await snapshot.CommitAsync(ct);

        backlog = backlog.Select(Normalize).Where(game => game.Name.Length > 0).ToArray();
        catalog = catalog.Select(Normalize).Where(game => game.Name.Length > 0).ToArray();
        finished = finished.Select(Normalize).Where(game => game.Name.Length > 0).ToArray();
        favorites = favorites.Select(game => game with { Name = Clean(game.Name, MaxTitleLength), Genres = Genres(game.Genres) })
            .Where(game => game.Name.Length > 0).ToArray();
        var weights = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var game in finished) AddWeight(weights, game.Genres, 2);
        foreach (var game in favorites) AddWeight(weights, game.Genres, 3);
        if (weights.Count == 0)
            foreach (var game in backlog) AddWeight(weights, game.Genres, 1);

        var helpfulGenres = new Dictionary<string, int>(StringComparer.Ordinal);
        var disliked = new HashSet<int>();
        foreach (var vote in feedback.DistinctBy(item => item.GameId))
        {
            if (vote.IsHelpful == true) AddWeight(helpfulGenres, Genres(vote.Genres), 1);
            else disliked.Add(vote.GameId);
        }

        var hasLibraryGenres = weights.Count > 0;
        foreach (var (genre, count) in helpfulGenres)
            weights[genre] = weights.GetValueOrDefault(genre) + count * 2;

        var fromBacklog = backlog.OrderByDescending(Score).ToArray();
        var fromCatalog = catalog.Where(game => !hasLibraryGenres || Score(game) > 0).OrderByDescending(Score).ToArray();
        var preferredGenres = weights.OrderByDescending(item => item.Value).ThenBy(item => item.Key, StringComparer.Ordinal)
            .Select(item => item.Key).Take(MaxGenres).ToArray();
        var maxBytes = options.Value.MaxContextBytes;
        var data = ContextFor(SelectCandidates(fromBacklog, fromCatalog));
        var bytes = Fit(data, maxBytes);
        RecommendationInput? input = null;
        if (excludedFromGeneration is not null)
        {
            var candidates = SelectCandidates(fromBacklog.Where(game => !excludedFromGeneration.Contains(game.GameId)),
                fromCatalog.Where(game => !excludedFromGeneration.Contains(game.GameId)));
            var count = Math.Max(GeminiRecommendationProvider.MaxItems, candidates.Count(candidate => !candidate.LessPreferred));
            var generation = ContextFor(candidates.Take(count).ToList());
            input = new(JsonSerializer.Deserialize<JsonElement>(Fit(generation, maxBytes)),
                generation.Candidates.Select(game => game.GameId).ToArray());
        }
        return new(Version, Convert.ToHexString(SHA256.HashData(bytes)), JsonSerializer.Deserialize<JsonElement>(bytes),
            data.LimitedContext, data.Candidates.Select(game => game.GameId).ToArray(),
            backlog.Concat(catalog).Select(game => game.GameId).ToHashSet(), input);

        int Score(GameTitle game) => game.Genres.Sum(genre => weights.GetValueOrDefault(genre));
        bool Preferred(GameTitle game) => !disliked.Contains(game.GameId);

        ContextData ContextFor(List<CandidateTitle> candidates)
            => new(Version, weights.Count == 0, preferredGenres.ToList(), finished.ToList(), favorites.ToList(), candidates);

        List<CandidateTitle> SelectCandidates(IEnumerable<GameTitle> backlogGames, IEnumerable<GameTitle> catalogGames)
        {
            var candidates = PickCandidates(backlogGames.Where(Preferred), catalogGames.Where(Preferred), MaxCandidates, false);
            if (candidates.Count < MaxCandidates)
                candidates.AddRange(PickCandidates(backlogGames.Where(game => !Preferred(game)),
                    catalogGames.Where(game => !Preferred(game)), MaxCandidates - candidates.Count, true));
            return candidates;
        }

        List<CandidateTitle> PickCandidates(IEnumerable<GameTitle> backlogGames, IEnumerable<GameTitle> catalogGames,
            int limit, bool lessPreferred)
        {
            var catalogSample = catalogGames.Take(limit).ToArray();
            var backlogLimit = Math.Max(limit / 2, limit - catalogSample.Length);
            var pickedBacklog = backlogGames.Take(backlogLimit).ToArray();
            return pickedBacklog.Select((game, index) => (Suggestion: Candidate(game, true), Index: index))
                .Concat(catalogSample.Take(limit - pickedBacklog.Length)
                    .Select((game, index) => (Suggestion: Candidate(game, false), Index: index)))
                .OrderBy(item => item.Index).Select(item => item.Suggestion).ToList();

            CandidateTitle Candidate(GameTitle game, bool inBacklog) => new(game.GameId, game.Name, game.Genres, inBacklog,
                game.Genres.Sum(genre => helpfulGenres.GetValueOrDefault(genre)), lessPreferred);
        }
    }

    private static void AddWeight(Dictionary<string, int> weights, IEnumerable<string> genres, int weight)
    {
        foreach (var genre in genres) weights[genre] = weights.GetValueOrDefault(genre) + weight;
    }

    private static byte[] Fit(ContextData data, int maxBytes)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(data, JsonSerializerOptions.Web);
        while (bytes.Length > maxBytes && (DropLast(data.Finished) || DropLast(data.Favorites)
            || (data.Candidates.Count > GeminiRecommendationProvider.MaxItems && DropLast(data.Candidates))
            || DropLast(data.PreferredGenres) || (data.Candidates.Count > 1 && DropLast(data.Candidates))))
        {
            bytes = JsonSerializer.SerializeToUtf8Bytes(data, JsonSerializerOptions.Web);
        }
        if (bytes.Length > maxBytes && data.Candidates is [var candidate])
        {
            data.Candidates[0] = candidate with { Genres = [] };
            bytes = JsonSerializer.SerializeToUtf8Bytes(data, JsonSerializerOptions.Web);
        }
        return bytes;
    }

    private static bool DropLast<T>(List<T> items)
    {
        if (items.Count == 0) return false;
        items.RemoveAt(items.Count - 1);
        return true;
    }

    private static GameTitle Normalize(GameTitle game) => game with
    {
        Name = Clean(game.Name, MaxTitleLength),
        Genres = Genres(game.Genres),
    };

    private static IReadOnlyList<string> Genres(IReadOnlyList<string> genres)
        => genres.Select(genre => Clean(genre, MaxGenreLength).ToLowerInvariant())
            .Where(genre => genre.Length > 0).Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal).Take(MaxGenres).ToArray();

    private static string Clean(string? value, int maxLength)
        => string.Concat((value ?? "").Trim().EnumerateRunes().Where(rune => !Rune.IsControl(rune))
            .Take(maxLength).Select(rune => rune.ToString())).Trim();

    private sealed record GameTitle(int GameId, string Name, IReadOnlyList<string> Genres);
    private sealed record RatedTitle(int GameId, string Name, IReadOnlyList<string> Genres, decimal Rating);
    private sealed record CandidateTitle(int GameId, string Name, IReadOnlyList<string> Genres, bool InBacklog,
        int HelpfulGenreMatches, bool LessPreferred);
    private sealed record ContextData(int Version, bool LimitedContext, List<string> PreferredGenres,
        List<GameTitle> Finished, List<RatedTitle> Favorites, List<CandidateTitle> Candidates);
}
