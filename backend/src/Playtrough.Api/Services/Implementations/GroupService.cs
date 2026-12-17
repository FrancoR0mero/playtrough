using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Groups;
using Playtrough.Api.Hubs;
using Playtrough.Api.Models;
using Playtrough.Api.Services.Interfaces;

namespace Playtrough.Api.Services.Implementations;

public sealed class GroupService(AppDbContext db, GroupAccess access, TimeProvider clock, ChatConnections chat,
    AvatarImageProcessor photos, IAvatarStorage storage, ILogger<GroupService> logger)
{
    internal async Task<GroupDto> CreateAsync(int ownerId, string name, string description,
        GroupPrivacy privacy, GroupClassificationSelection classification, CancellationToken ct, IFormFile? photo)
    {
        var key = await SavePhotoAsync(photo, ct);
        try { return await CreateCoreAsync(ownerId, name, description, privacy, classification, key, ct); }
        catch
        {
            await CleanupPhotoAsync(key);
            throw;
        }
    }

    private async Task<GroupDto> CreateCoreAsync(int ownerId, string name, string description,
        GroupPrivacy privacy, GroupClassificationSelection classification, string? photoKey, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var group = new SocialGroup
        {
            OwnerId = ownerId, Name = name, Description = description,
            PhotoFileName = photoKey,
            GenreId = classification.GenreId!, Privacy = privacy, CreatedAt = now, ConcurrencyToken = Guid.NewGuid(),
        };
        group.Subgenres.AddRange(classification.SubgenreIds.Select(id => new GroupSubgenreAssignment { SubgenreId = id }));
        group.Tags.AddRange(classification.TagIds.Select(id => new GroupTagAssignment { TagId = id }));
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        db.GroupMembers.Add(new GroupMember { Group = group, UserId = ownerId, JoinedAt = now });
        await db.SaveChangesAsync(ct);
        var created = await WithClassification(db.SocialGroups.AsNoTracking()).SingleAsync(item => item.Id == group.Id, ct);
        ct.ThrowIfCancellationRequested();
        await transaction.CommitAsync(CancellationToken.None);
        return ToDto(created);
    }

    internal async Task<GroupPageDto> ListAsync(string? text, GroupClassificationSelection classification,
        int? cursor, int limit, CancellationToken ct)
    {
        var groups = access.ActiveGroups();
        if (text is not null)
        {
            var pattern = "%" + LikePattern.Escape(text.ToUpperInvariant()) + "%";
            groups = groups.Where(group =>
                EF.Functions.Like(group.Name.ToUpper(), pattern, LikePattern.EscapeCharacter) ||
                EF.Functions.Like(group.Description.ToUpper(), pattern, LikePattern.EscapeCharacter));
        }
        if (classification.GenreId is { } genre) groups = groups.Where(group => group.GenreId == genre);
        foreach (var subgenre in classification.SubgenreIds)
            groups = groups.Where(group => group.Subgenres.Any(link => link.SubgenreId == subgenre));
        foreach (var tag in classification.TagIds)
            groups = groups.Where(group => group.Tags.Any(link => link.TagId == tag));
        if (cursor is { } before) groups = groups.Where(group => group.Id < before);

        var page = await WithClassification(groups.OrderByDescending(group => group.Id).Take(limit + 1)).ToListAsync(ct);
        var items = page.Take(limit).Select(ToDto).ToArray();
        return new GroupPageDto(items, page.Count > limit ? items[^1].Id : null);
    }

    public async Task<(GroupProfileDto Profile, Guid? Version)?> FindAsync(int id, int viewer, CancellationToken ct)
    {
        var row = await WithClassification(access.ActiveGroups()).Where(group => group.Id == id).Select(group => new
        {
            Group = group,
            Active = access.ActiveMembers().Any(member => member.GroupId == group.Id && member.UserId == viewer),
            Removed = db.GroupMembers.Any(member => member.GroupId == group.Id && member.UserId == viewer && member.RemovedAt != null),
            Request = db.GroupJoinRequests.Where(request => request.GroupId == group.Id && request.UserId == viewer)
                .OrderByDescending(request => request.Id).Select(request => (GroupJoinRequestStatus?)request.Status).FirstOrDefault(),
        }).SingleOrDefaultAsync(ct);
        if (row is null) return null;
        var group = ToDto(row.Group);
        var status = row.Group.OwnerId == viewer ? "owner" : row.Active ? "member" :
            row.Request == GroupJoinRequestStatus.Pending ? "pending" :
            row.Request == GroupJoinRequestStatus.Rejected ? "rejected" : row.Removed ? "removed" : "none";
        var profile = new GroupProfileDto(group.Id, group.Name, group.Description, group.Privacy,
            group.Genre, group.Subgenres, group.Tags, status) { PhotoUrl = group.PhotoUrl };
        return (profile, status == "owner" ? row.Group.ConcurrencyToken : null);
    }

    public Task<SocialGroup?> FindOwnedAsync(int id, int owner, CancellationToken ct)
        => access.OwnedGroups(owner).SingleOrDefaultAsync(group => group.Id == id, ct);

    internal Task<bool> HasSubgenresAsync(int id, CancellationToken ct)
        => db.GroupSubgenreAssignments.AnyAsync(link => link.GroupId == id, ct);

    internal async Task<bool> UpdateAsync(SocialGroup current, Guid version, string name, string description,
        GroupPrivacy privacy, GroupClassificationSelection classification, CancellationToken ct,
        IFormFile? photo, bool removePhoto)
    {
        var key = await SavePhotoAsync(photo, ct);
        var nextPhoto = photo is not null || removePhoto ? key : current.PhotoFileName;
        var updated = false;
        try
        {
            updated = await UpdateCoreAsync(current.Id, current.OwnerId, version, name, description,
                privacy, classification, nextPhoto, ct);
            return updated;
        }
        finally
        {
            if (!updated) await CleanupPhotoAsync(key);
            else if (nextPhoto != current.PhotoFileName) await CleanupPhotoAsync(current.PhotoFileName);
        }
    }

    private async Task<bool> UpdateCoreAsync(int id, int owner, Guid version, string name, string description,
        GroupPrivacy privacy, GroupClassificationSelection classification, string? photoKey, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var next = Guid.NewGuid();
        var changed = await CurrentVersion(id, owner, version).ExecuteUpdateAsync(update => update
            .SetProperty(group => group.Name, name)
            .SetProperty(group => group.Description, description)
            .SetProperty(group => group.PhotoFileName, photoKey)
            .SetProperty(group => group.GenreId, classification.GenreId!)
            .SetProperty(group => group.Privacy, privacy)
            .SetProperty(group => group.ConcurrencyToken, next), ct);
        if (changed != 1) return false;

        await db.GroupSubgenreAssignments.Where(link => link.GroupId == id).ExecuteDeleteAsync(ct);
        await db.GroupTagAssignments.Where(link => link.GroupId == id).ExecuteDeleteAsync(ct);
        db.GroupSubgenreAssignments.AddRange(classification.SubgenreIds.Select(subgenreId =>
            new GroupSubgenreAssignment { GroupId = id, SubgenreId = subgenreId }));
        db.GroupTagAssignments.AddRange(classification.TagIds.Select(tagId =>
            new GroupTagAssignment { GroupId = id, TagId = tagId }));
        await db.SaveChangesAsync(ct);
        ct.ThrowIfCancellationRequested();
        await transaction.CommitAsync(CancellationToken.None);
        return true;
    }

    public Task<bool> DeleteAsync(SocialGroup current, Guid version, CancellationToken ct)
        => chat.InGroupAsync(current.Id, async () =>
        {
            var now = clock.GetUtcNow().UtcDateTime;
            var next = Guid.NewGuid();
            if (await CurrentVersion(current.Id, current.OwnerId, version).ExecuteUpdateAsync(update => update
                .SetProperty(group => group.DeletedAt, now)
                .SetProperty(group => group.PhotoFileName, (string?)null)
                .SetProperty(group => group.ConcurrencyToken, next), ct) != 1) return false;
            await CleanupPhotoAsync(current.PhotoFileName);
            await chat.RevokeAsync(current.Id);
            return true;
        }, ct);

    private IQueryable<SocialGroup> CurrentVersion(int id, int owner, Guid version)
        => access.OwnedGroups(owner).Where(group => group.Id == id && group.ConcurrencyToken == version);

    public async Task<GroupReviewPageDto?> ListReviewsAsync(int id, int viewer, int? cursor, int limit, CancellationToken ct)
    {
        var reviews = db.Reviews.AsNoTracking().Where(review => !review.HiddenByModeration);
        if (cursor is { } before) reviews = reviews.Where(review => review.Id < before);

        var eligible = from member in access.ActiveMembers()
                       join author in PrivacyService.VisibleUsers(db, viewer) on member.UserId equals author.Id
                       join review in reviews on member.UserId equals review.UserId
                       join game in db.Games.AsNoTracking() on review.GameId equals game.Id
                       where member.GroupId == id
                       orderby review.Id descending
                       select new { member.GroupId, review.Id, review.GameId, GameName = game.Name, game.CoverImageUrl,
                           AuthorId = author.Id, author.UserName, AvatarFileName = author.HiddenByModeration ? null : author.AvatarFileName,
                           review.Rating, review.Text, review.CreatedAt, review.EditedAt };

        // A left join preserves an empty page for a member. Membership, review visibility
        // and pagination are evaluated in the same SQL statement.
        var page = await (from visible in access.MemberGroups(viewer).Where(item => item.Id == id)
                          join review in eligible.Take(limit + 1) on visible.Id equals review.GroupId into items
                          from review in items.DefaultIfEmpty()
                          orderby review.Id descending
                          select new { Id = (int?)review.Id, GameId = (int?)review.GameId, review.GameName, review.CoverImageUrl,
                              AuthorId = (int?)review.AuthorId, review.UserName, review.AvatarFileName, Rating = (decimal?)review.Rating, review.Text,
                              CreatedAt = (DateTime?)review.CreatedAt, review.EditedAt }).ToListAsync(ct);
        if (page.Count == 0) return null;
        var selected = page.Where(row => row.Id.HasValue).Take(limit).ToArray();
        var themes = await EntitlementService.ReadPremiumThemesAsync(db, clock, selected.Select(row => row.AuthorId!.Value), ct);
        var result = selected
            .Select(row => new GroupReviewDto(row.Id!.Value, row.GameId!.Value, row.GameName!, row.UserName!,
                row.Rating!.Value, row.Text, row.CreatedAt!.Value, row.EditedAt)
            {
                CoverUrl = row.CoverImageUrl,
                AvatarUrl = AvatarUrls.FromFile(row.AvatarFileName),
                PremiumTheme = themes.GetValueOrDefault(row.AuthorId!.Value),
            }).ToArray();
        return new GroupReviewPageDto(result, page.Count > limit ? result[^1].Id : null);
    }

    private static IQueryable<SocialGroup> WithClassification(IQueryable<SocialGroup> groups)
        => groups.Include(group => group.Genre)
            .Include(group => group.Subgenres).ThenInclude(link => link.Subgenre)
            .Include(group => group.Tags).ThenInclude(link => link.Tag)
            .AsSingleQuery();

    private static GroupDto ToDto(SocialGroup group)
        => new(group.Id, group.Name, group.Description,
            group.Privacy == GroupPrivacy.Private ? "private" : "public",
            new(group.Genre.Id, group.Genre.Name),
            group.Subgenres.Select(link => link.Subgenre).OrderBy(item => item.Name, StringComparer.Ordinal)
                .Select(item => new GroupSubgenreDto(item.Id, item.Name, item.GenreId, item.Alias)).ToArray(),
            group.Tags.Select(link => link.Tag).OrderBy(item => item.Name, StringComparer.Ordinal)
                .Select(item => new GroupTagDto(item.Id, item.Name, item.Category)).ToArray())
        { PhotoUrl = AvatarUrls.FromFile(group.PhotoFileName) };

    private async Task<string?> SavePhotoAsync(IFormFile? photo, CancellationToken ct)
        => photo is null ? null : await storage.SaveAsync(await photos.ProcessAsync(photo, ct), ct);

    private async Task CleanupPhotoAsync(string? key)
    {
        if (key is null) return;
        try { await storage.DeleteAsync(key, CancellationToken.None); }
        catch (IOException) { logger.LogWarning("Group photo cleanup failed for {PhotoKey}", key); }
        catch (UnauthorizedAccessException) { logger.LogWarning("Group photo cleanup denied for {PhotoKey}", key); }
    }
}
