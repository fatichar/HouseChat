using HouseChat.Domain;
using Microsoft.EntityFrameworkCore;

namespace HouseChat.Data;

public class HouseChatDb(DbContextOptions<HouseChatDb> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Locality> Localities => Set<Locality>();
    public DbSet<Place> Places => Set<Place>();
    public DbSet<Builder> Builders => Set<Builder>();
    public DbSet<ProjectRegistration> ProjectRegistrations => Set<ProjectRegistration>();
    public DbSet<ProjectBuilder> ProjectBuilders => Set<ProjectBuilder>();
    public DbSet<PlaceFact> PlaceFacts => Set<PlaceFact>();
    public DbSet<PlacePhoto> PlacePhotos => Set<PlacePhoto>();
    public DbSet<PlaceAlias> PlaceAliases => Set<PlaceAlias>();
    public DbSet<ProjectUnit> ProjectUnits => Set<ProjectUnit>();
    public DbSet<UnitClaim> UnitClaims => Set<UnitClaim>();
    public DbSet<HomeNote> HomeNotes => Set<HomeNote>();
    public DbSet<HomePhoto> HomePhotos => Set<HomePhoto>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<PlaceOfficial> PlaceOfficials => Set<PlaceOfficial>();
    public DbSet<DiscussionThread> Threads => Set<DiscussionThread>();
    public DbSet<Post> Posts => Set<Post>();
    public DbSet<PostPhoto> PostPhotos => Set<PostPhoto>();
    public DbSet<Poll> Polls => Set<Poll>();
    public DbSet<PollOption> PollOptions => Set<PollOption>();
    public DbSet<PollVote> PollVotes => Set<PollVote>();
    public DbSet<Reaction> Reactions => Set<Reaction>();
    public DbSet<Report> Reports => Set<Report>();
    public DbSet<Merge> Merges => Set<Merge>();
    public DbSet<TopicPolicy> TopicPolicies => Set<TopicPolicy>();
    public DbSet<Petition> Petitions => Set<Petition>();
    public DbSet<PetitionSignature> PetitionSignatures => Set<PetitionSignature>();
    public DbSet<PetitionUpdate> PetitionUpdates => Set<PetitionUpdate>();

    /// <summary>pg_trgm <c>similarity(a, b)</c>, 0..1. Only usable inside LINQ queries.</summary>
    public static double Similarity(string a, string b) => throw new NotSupportedException("Only callable in LINQ to Entities.");

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        // Enums stored as their names ("Project", "Review") so rows read clearly in psql and in filters below.
        configurationBuilder.Properties<PlaceKind>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<PlaceStatus>().HaveConversion<string>().HaveMaxLength(30);
        configurationBuilder.Properties<PlaceSource>().HaveConversion<string>().HaveMaxLength(10);
        configurationBuilder.Properties<MembershipRole>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<OfficialKind>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<OfficialStatus>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<PostKind>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<ReactionType>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<ReportKind>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<ReportStatus>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<ClaimStatus>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<TopicAccess>().HaveConversion<string>().HaveMaxLength(10);
        configurationBuilder.Properties<PetitionStatus>().HaveConversion<string>().HaveMaxLength(20);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        var b = modelBuilder;
        b.HasPostgresExtension("pg_trgm");
        b.HasDbFunction(typeof(HouseChatDb).GetMethod(nameof(Similarity))!).HasName("similarity").IsBuiltIn();

        b.Entity<User>(e =>
        {
            e.HasIndex(x => x.FirebaseUid).IsUnique();
            e.HasIndex(x => x.Handle).IsUnique();
            e.Property(x => x.DisplayName).HasMaxLength(80);
            e.Property(x => x.Handle).HasMaxLength(30);
        });

        b.Entity<Locality>(e =>
        {
            e.HasIndex(x => x.Slug).IsUnique();
            e.Property(x => x.Name).HasMaxLength(80);
            e.Property(x => x.City).HasMaxLength(60);
            e.Property(x => x.Slug).HasMaxLength(80);
        });

        b.Entity<Place>(e =>
        {
            // The core guarantee: one place, one post.
            e.HasIndex(x => x.CanonicalKey).IsUnique();
            e.HasIndex(x => x.PublicSlug).IsUnique();
            e.HasIndex(x => x.ReraId).IsUnique().HasFilter("rera_id IS NOT NULL");
            e.HasIndex(x => x.ParentId);
            e.HasIndex(x => x.LocalityId);
            e.HasIndex(x => x.FeaturedRank).HasFilter("featured_rank IS NOT NULL");
            // Fuzzy "did you mean" while adding a place.
            e.HasIndex(x => x.Name).HasMethod("gin").HasOperators("gin_trgm_ops");

            e.Property(x => x.CanonicalKey).HasMaxLength(200);
            e.Property(x => x.PublicSlug).HasMaxLength(120);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.ReraId).HasMaxLength(30);
            e.Property(x => x.Tower).HasMaxLength(30);
            e.Property(x => x.UnitNoPrivate).HasMaxLength(30);
            e.Property(x => x.Config).HasMaxLength(40);
            e.Ignore(x => x.DisplayName);
            e.Ignore(x => x.ResidentsOpen);
            e.Property(x => x.ResidentsEnabled).HasDefaultValue(false);

            e.HasOne(x => x.Parent).WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Locality).WithMany().HasForeignKey(x => x.LocalityId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Place>().WithMany().HasForeignKey(x => x.MergedIntoId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.IsPublished).HasDefaultValue(true);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.PublishedById).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(x => x.Threads).WithOne().HasForeignKey(x => x.PlaceId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Facts).WithOne().HasForeignKey(x => x.PlaceId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Photos).WithOne().HasForeignKey(x => x.PlaceId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Builders).WithOne().HasForeignKey(x => x.PlaceId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Registrations).WithOne().HasForeignKey(x => x.PlaceId).OnDelete(DeleteBehavior.Cascade);

            e.ToTable(t => t.HasCheckConstraint("ck_places_unit_has_parent",
                "kind = 'Project' OR unit_no_private IS NULL OR parent_id IS NOT NULL"));
        });

        b.Entity<PlaceFact>(e =>
        {
            e.HasIndex(x => new { x.PlaceId, x.Group, x.Key, x.Source }).IsUnique();
            e.Property(x => x.Group).HasMaxLength(40);
            e.Property(x => x.Key).HasMaxLength(80);
        });

        b.Entity<Builder>(e =>
        {
            // One company, one page: same rule as places.
            e.HasIndex(x => x.CanonicalKey).IsUnique();
            e.HasIndex(x => x.Slug).IsUnique();
            // Builder search and the "did you mean" check when adding a project.
            e.HasIndex(x => x.Name).HasMethod("gin").HasOperators("gin_trgm_ops");
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Slug).HasMaxLength(120);
            e.Property(x => x.CanonicalKey).HasMaxLength(200);
            e.HasOne<Builder>().WithMany().HasForeignKey(x => x.MergedIntoId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ProjectRegistration>(e =>
        {
            // A RERA number belongs to one project only: the duplicate rule for phases.
            e.HasIndex(x => x.ReraId).IsUnique();
            e.HasIndex(x => x.PlaceId);
            e.Property(x => x.ReraId).HasMaxLength(30);
            e.Property(x => x.RegisteredName).HasMaxLength(300);
            e.Property(x => x.Promoter).HasMaxLength(300);
            e.Property(x => x.Pincode).HasMaxLength(10);
            e.Property(x => x.SourceUrl).HasMaxLength(500);
        });

        b.Entity<ProjectBuilder>(e =>
        {
            e.ToTable("project_builders");
            e.HasKey(x => new { x.PlaceId, x.BuilderId });
            e.HasIndex(x => x.BuilderId);
            e.Property(x => x.Role).HasMaxLength(40);
            e.HasOne(x => x.Builder).WithMany().HasForeignKey(x => x.BuilderId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<PlacePhoto>(e =>
        {
            e.HasIndex(x => new { x.PlaceId, x.Sort });
            e.Property(x => x.Url).HasMaxLength(500);
            e.Property(x => x.Caption).HasMaxLength(120);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.AddedById).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<PlaceAlias>(e =>
        {
            e.HasKey(x => x.Slug);
            e.Property(x => x.Slug).HasMaxLength(120);
            e.HasOne<Place>().WithMany().HasForeignKey(x => x.PlaceId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Membership>(e =>
        {
            e.HasKey(x => new { x.UserId, x.PlaceId });
            e.HasIndex(x => x.PlaceId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Place>().WithMany().HasForeignKey(x => x.PlaceId).OnDelete(DeleteBehavior.Cascade);
            // A tenant's own flat, kept private; losing the flat from the list just clears it.
            e.HasOne<ProjectUnit>().WithMany().HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<ProjectUnit>(e =>
        {
            e.ToTable("project_units");
            // One flat, one row: the same rule as places. Re-listing a flat resolves to the existing row.
            e.HasIndex(x => x.CanonicalKey).IsUnique();
            e.HasIndex(x => x.ProjectId);
            e.Property(x => x.CanonicalKey).HasMaxLength(200);
            e.Property(x => x.Tower).HasMaxLength(30);
            e.Property(x => x.UnitNoPrivate).HasMaxLength(30);
            e.Property(x => x.Config).HasMaxLength(40);
            e.HasOne<Place>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Place>().WithMany().HasForeignKey(x => x.HomePlaceId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<UnitClaim>(e =>
        {
            e.ToTable("unit_claims");
            e.HasKey(x => new { x.UnitId, x.UserId });
            e.HasIndex(x => x.UserId);
            e.Property(x => x.Status).HasDefaultValue(ClaimStatus.Accepted);
            e.HasOne<ProjectUnit>().WithMany().HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.DecidedById).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<HomeNote>(e =>
        {
            e.ToTable("home_notes");
            e.HasIndex(x => new { x.PlaceId, x.UserId });
            e.Property(x => x.Body).HasMaxLength(5000);
            e.HasOne<Place>().WithMany().HasForeignKey(x => x.PlaceId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<HomePhoto>(e =>
        {
            e.ToTable("home_photos");
            e.HasIndex(x => x.PlaceId);
            e.Property(x => x.Url).HasMaxLength(500);
            e.Property(x => x.Caption).HasMaxLength(120);
            e.HasOne<Place>().WithMany().HasForeignKey(x => x.PlaceId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.AddedById).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<PlaceOfficial>(e =>
        {
            e.HasIndex(x => new { x.PlaceId, x.UserId, x.Kind }).IsUnique();
            e.Property(x => x.EvidenceRef).HasMaxLength(300);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.VerifiedById).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Place>().WithMany().HasForeignKey(x => x.PlaceId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<DiscussionThread>(e =>
        {
            e.ToTable("threads");
            e.HasIndex(x => new { x.PlaceId, x.Key }).IsUnique();
            e.Property(x => x.Key).HasMaxLength(30);
            e.Property(x => x.Title).HasMaxLength(80);
            e.Property(x => x.Blurb).HasMaxLength(200);
        });

        b.Entity<Post>(e =>
        {
            e.HasIndex(x => new { x.ThreadId, x.CreatedAt });
            e.HasIndex(x => new { x.PlaceId, x.CreatedAt });
            // One top-level review per person per place: they edit it, not stack them.
            e.HasIndex(x => new { x.PlaceId, x.UserId }).IsUnique()
                .HasFilter("kind = 'Review' AND parent_id IS NULL AND deleted_at IS NULL")
                .HasDatabaseName("ux_posts_one_review_per_user");
            e.Property(x => x.Body).HasMaxLength(5000);
            e.HasOne<DiscussionThread>().WithMany().HasForeignKey(x => x.ThreadId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Place>().WithMany().HasForeignKey(x => x.PlaceId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Post>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Photos).WithOne().HasForeignKey(x => x.PostId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_posts_rating_range", "rating IS NULL OR rating BETWEEN 1 AND 5");
                t.HasCheckConstraint("ck_posts_rating_only_reviews", "rating IS NULL OR kind = 'Review'");
            });
        });

        b.Entity<PostPhoto>(e =>
        {
            e.HasIndex(x => new { x.PostId, x.Sort });
            e.Property(x => x.Url).HasMaxLength(500);
            e.Property(x => x.Caption).HasMaxLength(120);
        });

        b.Entity<Poll>(e =>
        {
            e.ToTable("polls");
            e.HasKey(x => x.PostId);
            e.HasOne<Post>().WithOne(p => p.Poll).HasForeignKey<Poll>(x => x.PostId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Options).WithOne().HasForeignKey(x => x.PollId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<PollOption>(e =>
        {
            e.ToTable("poll_options");
            e.HasIndex(x => new { x.PollId, x.Sort });
            e.Property(x => x.Text).HasMaxLength(120);
        });

        b.Entity<PollVote>(e =>
        {
            e.ToTable("poll_votes");
            // One row per (poll, person, option): a single-choice poll allows one row per person, enforced in PollService.
            e.HasKey(x => new { x.PollId, x.UserId, x.OptionId });
            e.HasIndex(x => x.OptionId);
            e.HasOne<Poll>().WithMany().HasForeignKey(x => x.PollId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<PollOption>().WithMany().HasForeignKey(x => x.OptionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Reaction>(e =>
        {
            e.HasKey(x => new { x.PostId, x.UserId, x.Type });
            e.HasOne<Post>().WithMany().HasForeignKey(x => x.PostId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Report>(e =>
        {
            e.HasIndex(x => new { x.Status, x.CreatedAt });
            e.Property(x => x.Note).HasMaxLength(1000);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ReporterId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.HandledById).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Place>().WithMany().HasForeignKey(x => x.PlaceId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Place>().WithMany().HasForeignKey(x => x.OtherPlaceId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Post>().WithMany().HasForeignKey(x => x.PostId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Merge>(e =>
        {
            e.Property(x => x.SummaryJson).HasColumnType("jsonb");
            e.HasOne<Place>().WithMany().HasForeignKey(x => x.FromPlaceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Place>().WithMany().HasForeignKey(x => x.IntoPlaceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ModeratorId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<TopicPolicy>(e =>
        {
            e.ToTable("topic_policies");
            // One cell per (project, topic, role); the global policy has no project, and NULLs must collide too.
            e.HasIndex(x => new { x.ProjectId, x.TopicKey, x.Role }).IsUnique().AreNullsDistinct(false);
            e.Property(x => x.TopicKey).HasMaxLength(30);
            e.HasOne<Place>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Petition>(e =>
        {
            e.ToTable("petitions");
            e.HasIndex(x => new { x.PlaceId, x.Status, x.ClosesAt });
            e.HasIndex(x => x.PostId).IsUnique();
            e.Property(x => x.Title).HasMaxLength(120);
            e.Property(x => x.Body).HasMaxLength(4000);
            e.Property(x => x.AddressedTo).HasMaxLength(120);
            e.Property(x => x.Outcome).HasMaxLength(200);
            // No database default: Draft is the CLR default, so a default of Open would silently turn a Draft into Open (EF sentinel).
            // Stored as "Buyer,Tenant": a short fixed list, so a column beats a join table.
            var roles = e.Property(x => x.AllowedRoles).HasMaxLength(100);
            roles.HasConversion(
                v => string.Join(',', v),
                s => s.Length == 0 ? new List<MembershipRole>() : s.Split(',', StringSplitOptions.None).Select(Enum.Parse<MembershipRole>).ToList(),
                new Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<List<MembershipRole>>(
                    (a, c) => a != null && c != null && a.SequenceEqual(c),
                    v => v.Aggregate(0, (h, r) => HashCode.Combine(h, (int)r)),
                    v => v.ToList()));
            e.HasOne<Place>().WithMany().HasForeignKey(x => x.PlaceId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<DiscussionThread>().WithMany().HasForeignKey(x => x.ThreadId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Post>().WithMany().HasForeignKey(x => x.PostId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.OrganiserId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<PetitionSignature>(e =>
        {
            e.ToTable("petition_signatures");
            e.HasKey(x => new { x.PetitionId, x.UserId });
            e.HasIndex(x => x.UserId);
            e.Property(x => x.SignedName).HasMaxLength(80);
            e.HasOne<Petition>().WithMany().HasForeignKey(x => x.PetitionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ProjectUnit>().WithMany().HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<PetitionUpdate>(e =>
        {
            e.ToTable("petition_updates");
            e.HasIndex(x => new { x.PetitionId, x.CreatedAt });
            e.Property(x => x.Body).HasMaxLength(500);
            e.HasOne<Petition>().WithMany().HasForeignKey(x => x.PetitionId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
