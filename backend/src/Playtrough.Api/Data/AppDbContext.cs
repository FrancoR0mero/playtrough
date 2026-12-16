using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Models;
using Playtrough.Api.Authorization;
using Playtrough.Api.Events;

namespace Playtrough.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<int>, int>(options)
{
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<RoleChangeLog> RoleChangeLogs => Set<RoleChangeLog>();
    public DbSet<Game> Games => Set<Game>();
    public DbSet<Review> Reviews => Set<Review>();
    public DbSet<ReviewPublicationEvent> ReviewPublicationEvents => Set<ReviewPublicationEvent>();
    public DbSet<ReviewReaction> ReviewReactions => Set<ReviewReaction>();
    public DbSet<FriendRequest> FriendRequests => Set<FriendRequest>();
    public DbSet<UserBlock> UserBlocks => Set<UserBlock>();
    public DbSet<Friendship> Friendships => Set<Friendship>();
    public DbSet<LibraryEntry> LibraryEntries => Set<LibraryEntry>();
    public DbSet<LibraryEvent> LibraryEvents => Set<LibraryEvent>();
    public DbSet<TimelineEntry> TimelineEntries => Set<TimelineEntry>();
    public DbSet<TimelineEntryReaction> TimelineEntryReactions => Set<TimelineEntryReaction>();
    public DbSet<TimelineEntryComment> TimelineEntryComments => Set<TimelineEntryComment>();
    public DbSet<TimelineEntryCommentReaction> TimelineEntryCommentReactions => Set<TimelineEntryCommentReaction>();
    public DbSet<SocialGroup> SocialGroups => Set<SocialGroup>();
    public DbSet<GroupGenre> GroupGenres => Set<GroupGenre>();
    public DbSet<GroupSubgenre> GroupSubgenres => Set<GroupSubgenre>();
    public DbSet<GroupTag> GroupTags => Set<GroupTag>();
    public DbSet<GroupSubgenreAssignment> GroupSubgenreAssignments => Set<GroupSubgenreAssignment>();
    public DbSet<GroupTagAssignment> GroupTagAssignments => Set<GroupTagAssignment>();
    public DbSet<GroupMember> GroupMembers => Set<GroupMember>();
    public DbSet<GroupJoinRequest> GroupJoinRequests => Set<GroupJoinRequest>();
    public DbSet<GroupMessage> GroupMessages => Set<GroupMessage>();
    public DbSet<GroupMessageReceipt> GroupMessageReceipts => Set<GroupMessageReceipt>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<NotificationPreference> NotificationPreferences => Set<NotificationPreference>();
    public DbSet<ContentReport> ContentReports => Set<ContentReport>();
    public DbSet<ModerationCase> ModerationCases => Set<ModerationCase>();
    public DbSet<ModerationPolicyVersion> ModerationPolicyVersions => Set<ModerationPolicyVersion>();
    public DbSet<ModerationAnalysis> ModerationAnalyses => Set<ModerationAnalysis>();
    public DbSet<ModerationDecision> ModerationDecisions => Set<ModerationDecision>();
    public DbSet<ModerationAppeal> ModerationAppeals => Set<ModerationAppeal>();
    public DbSet<UserSanction> UserSanctions => Set<UserSanction>();
    public DbSet<SubscriptionPlan> SubscriptionPlans => Set<SubscriptionPlan>();
    public DbSet<UserSubscription> UserSubscriptions => Set<UserSubscription>();
    public DbSet<SubscriptionOperation> SubscriptionOperations => Set<SubscriptionOperation>();
    public DbSet<PaymentWebhookReceipt> PaymentWebhookReceipts => Set<PaymentWebhookReceipt>();
    public DbSet<PaymentRecord> PaymentRecords => Set<PaymentRecord>();
    public DbSet<SubscriptionPaymentRefund> SubscriptionPaymentRefunds => Set<SubscriptionPaymentRefund>();
    public DbSet<SubscriptionStateHistory> SubscriptionStateHistory => Set<SubscriptionStateHistory>();
    public DbSet<PlanBenefit> PlanBenefits => Set<PlanBenefit>();
    public DbSet<RecommendationGeneration> RecommendationGenerations => Set<RecommendationGeneration>();
    public DbSet<RecommendationUsage> RecommendationUsage => Set<RecommendationUsage>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<TermsAcceptance>(entity =>
        {
            entity.ToTable("TermsAcceptances");
            entity.HasKey(item => new { item.UserId, item.Version });
            entity.Property(item => item.Version).HasMaxLength(64);
            entity.Property(item => item.AcceptedAt).HasConversion(LibraryConversions.Utc);
            entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.ApplyConfiguration(new ContentReportConfiguration());
        builder.ApplyConfiguration(new ModerationCaseConfiguration());
        builder.ApplyConfiguration(new ModerationAnalysisConfiguration());
        builder.ApplyConfiguration(new ModerationPolicyConfiguration());
        builder.ApplyConfiguration(new ModerationDecisionConfiguration());
        builder.ApplyConfiguration(new ModerationAppealConfiguration());
        builder.ApplyConfiguration(new UserSanctionConfiguration());
        builder.ApplyConfiguration(new SubscriptionPlanConfiguration(Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite"));
        builder.ApplyConfiguration(new PlanBenefitConfiguration());
        builder.ApplyConfiguration(new UserSubscriptionConfiguration());
        builder.ApplyConfiguration(new SubscriptionOperationConfiguration());
        builder.ApplyConfiguration(new PaymentWebhookReceiptConfiguration());
        builder.ApplyConfiguration(new PaymentRecordConfiguration());
        builder.ApplyConfiguration(new SubscriptionPaymentRefundConfiguration());
        builder.ApplyConfiguration(new SubscriptionStateHistoryConfiguration());
        builder.ApplyConfiguration(new RecommendationGenerationConfiguration());
        builder.ApplyConfiguration(new RecommendationItemConfiguration());
        builder.ApplyConfiguration(new RecommendationUsageConfiguration());
        builder.ApplyConfiguration(new GameConfiguration());
        builder.ApplyConfiguration(new ReviewConfiguration());
        builder.ApplyConfiguration(new ReviewPublicationEventConfiguration());
        builder.ApplyConfiguration(new ReviewReactionConfiguration());
        builder.ApplyConfiguration(new FriendRequestConfiguration());
        builder.ApplyConfiguration(new FriendshipConfiguration());
        builder.ApplyConfiguration(new UserBlockConfiguration());
        builder.ApplyConfiguration(new LibraryEntryConfiguration());
        builder.ApplyConfiguration(new LibraryEventConfiguration());
        builder.ApplyConfiguration(new TimelineEntryConfiguration());
        builder.ApplyConfiguration(new TimelineEntryReactionConfiguration());
        builder.ApplyConfiguration(new TimelineEntryCommentConfiguration());
        builder.ApplyConfiguration(new TimelineEntryCommentReactionConfiguration());
        builder.ApplyConfiguration(new SocialGroupConfiguration());
        GroupClassificationConfiguration.Configure(builder);
        builder.ApplyConfiguration(new GroupMemberConfiguration());
        builder.ApplyConfiguration(new GroupJoinRequestConfiguration());
        builder.ApplyConfiguration(new GroupMessageConfiguration());
        builder.ApplyConfiguration(new GroupMessageReceiptConfiguration());
        builder.ApplyConfiguration(new OutboxMessageConfiguration());
        builder.ApplyConfiguration(new NotificationConfiguration());
        builder.ApplyConfiguration(new NotificationPreferenceConfiguration());

        // Identity tables use domain names, not the framework's AspNet* prefix.
        // Data is preserved by RENAME TABLE (never recreated) in migrations.
        builder.Entity<ApplicationUser>().ToTable("Users");
        builder.Entity<IdentityRole<int>>().ToTable("Roles");
        builder.Entity<IdentityUserRole<int>>().ToTable("UserRoles");
        builder.Entity<IdentityRoleClaim<int>>().ToTable("RoleClaims");
        builder.Entity<IdentityUserClaim<int>>().ToTable("UserClaims");
        builder.Entity<IdentityUserLogin<int>>().ToTable("UserLogins");
        builder.Entity<IdentityUserToken<int>>().ToTable("UserTokens");

        builder.Entity<RefreshToken>(entity =>
        {
            entity.ToTable("RefreshTokens");
            entity.Property(t => t.TokenHash).HasMaxLength(64).IsRequired();
            entity.Property(t => t.ReplacedByToken).HasMaxLength(64);
            entity.HasIndex(t => t.TokenHash).IsUnique();
            entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(t => t.UserId);
        });

        builder.Entity<RoleChangeLog>(entity =>
        {
            entity.ToTable("RoleChangeLogs");
            entity.Property(change => change.OldRole).HasMaxLength(20).IsRequired();
            entity.Property(change => change.NewRole).HasMaxLength(20).IsRequired();
            // MySQL datetime and SQLite do not preserve DateTime.Kind; values are stored in UTC.
            entity.Property(change => change.ChangedAt).HasConversion(
                value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
            entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(change => change.ChangedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(change => change.TargetUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(change => new { change.ChangedAt, change.Id });
            entity.HasIndex(change => new { change.TargetUserId, change.ChangedAt });
        });

        // Identity makes NormalizedUserName unique but not NormalizedEmail.
        builder.Entity<ApplicationUser>(entity =>
        {
            entity.Property(u => u.AvatarFileName).HasMaxLength(37);
            entity.HasIndex(u => u.AvatarFileName);
            entity.Property(u => u.HiddenByModeration).HasDefaultValue(false);
            entity.Property(u => u.Bio).HasMaxLength(300).HasAnnotation("MySQL:Charset", "utf8mb4");
            // Always write explicit values, including Public=0 for history, rather
            // than treating enum zero as a sentinel for the database's Friends default.
            entity.Property(u => u.ProfileVisibility).HasDefaultValue(Visibility.Public).ValueGeneratedNever();
            entity.Property(u => u.HistoryVisibility).HasDefaultValue(Visibility.Friends).ValueGeneratedNever();
            entity.Property(u => u.UsernameChangedAt).HasConversion(
                value => value, value => value.HasValue ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc) : value);
            entity.Property(u => u.CreatedAt).HasConversion(
                value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
            entity.HasIndex(u => u.CreatedAt);
            entity.HasIndex(u => u.NormalizedUserName).IsUnique();
            entity.HasIndex(u => u.NormalizedEmail).IsUnique();
        });

        // Deterministic role seed: fixed ids and stamps keep the migration stable.
        builder.Entity<IdentityRole<int>>().HasData(
            new IdentityRole<int>
            {
                Id = 1,
                Name = AppRoles.User,
                NormalizedName = "USER",
                ConcurrencyStamp = "6f1e6b2a-0000-4000-8000-000000000001",
            },
            new IdentityRole<int>
            {
                Id = 2,
                Name = AppRoles.Admin,
                NormalizedName = "ADMIN",
                ConcurrencyStamp = "6f1e6b2a-0000-4000-8000-000000000002",
            });
    }
}
