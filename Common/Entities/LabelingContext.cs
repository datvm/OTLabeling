namespace Common.Entities;

public class LabelingContext(DbContextOptions<LabelingContext> options) : DbContext(options)
{
    public DbSet<BibleBook> BibleBooks { get; set; }
    public DbSet<BibleVerse> BibleVerses { get; set; }
    public DbSet<BookLabel> BookLabels { get; set; }
    public DbSet<BookLabelMapping> BookLabelMappings { get; set; }
    public DbSet<BookOrder> BookOrders { get; set; }
    public DbSet<BookOrderItem> BookOrderItems { get; set; }
    public DbSet<VerseTag> VerseTags { get; set; }
    public DbSet<VerseTagParent> VerseTagParents { get; set; }
    public DbSet<VerseTagMapping> VerseTagMappings { get; set; }
    public DbSet<ChapterContext> ChapterContexts { get; set; }
    public DbSet<Topic> Topics { get; set; }
    public DbSet<TopicOption> TopicOptions { get; set; }
    public DbSet<VerseTopicAnswer> VerseTopicAnswers { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<VerseTag>(entity =>
        {
            entity.Property(tag => tag.Name).UseCollation("NOCASE");
            entity.Property(tag => tag.Subclassifier).UseCollation("NOCASE");
            entity.Property(tag => tag.Subclassifier).HasDefaultValue("");
        });

        modelBuilder.Entity<VerseTagParent>(entity =>
        {
            entity.HasOne<VerseTag>()
                .WithMany()
                .HasForeignKey(link => link.TagId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<VerseTag>()
                .WithMany()
                .HasForeignKey(link => link.ParentTagId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<VerseTagMapping>(entity =>
        {
            entity.HasOne<BibleVerse>()
                .WithMany()
                .HasForeignKey(mapping => mapping.VerseId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<VerseTag>()
                .WithMany()
                .HasForeignKey(mapping => mapping.VerseTagId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ChapterContext>(entity =>
        {
            entity.HasOne<BibleBook>()
                .WithMany()
                .HasForeignKey(row => row.BookId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.Property(row => row.SummarySoFar).HasDefaultValue("");
            entity.Property(row => row.ImmediateContext).HasDefaultValue("");
        });

        modelBuilder.Entity<Topic>(entity =>
        {
            entity.Property(topic => topic.Code).UseCollation("NOCASE");
            entity.HasIndex(topic => topic.Code).IsUnique();
            entity.Property(topic => topic.Kind)
                .HasConversion<string>()
                .HasDefaultValue(TopicKind.Noul);
            entity.Property(topic => topic.Note).HasDefaultValue("");
        });

        modelBuilder.Entity<TopicOption>(entity =>
        {
            entity.ToTable("TopicOptions");
            entity.Property(option => option.Text).UseCollation("NOCASE");
            entity.HasIndex(option => new { option.TopicId, option.SortOrder }).IsUnique();
            entity.HasIndex(option => new { option.TopicId, option.Text }).IsUnique();
            entity.HasOne<Topic>()
                .WithMany()
                .HasForeignKey(option => option.TopicId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<VerseTopicAnswer>(entity =>
        {
            entity.ToTable("VerseTopicAnswers");
            entity.Property(answer => answer.Probability).HasColumnType("TEXT");
            // Noul: one row per verse+topic (OptionId null). Score and Choice: one row per option.
            // Query and UI pick the Choice winner. Unique (VerseId, TopicId, OptionId) covers both.
            entity.HasIndex(answer => new { answer.VerseId, answer.TopicId }, "IX_VerseTopicAnswers_VerseId_TopicId_Noul")
                .IsUnique()
                .HasFilter("\"OptionId\" IS NULL");
            entity.HasIndex(answer => new { answer.VerseId, answer.TopicId, answer.OptionId }, "IX_VerseTopicAnswers_VerseId_TopicId_OptionId")
                .IsUnique()
                .HasFilter("\"OptionId\" IS NOT NULL");
            entity.HasIndex(answer => new { answer.TopicId, answer.Probability }, "IX_VerseTopicAnswers_TopicId_Probability_Noul")
                .HasFilter("\"OptionId\" IS NULL");
            entity.HasIndex(answer => new { answer.TopicId, answer.OptionId, answer.Probability }, "IX_VerseTopicAnswers_TopicId_OptionId_Probability");
            entity.HasIndex(answer => new { answer.TopicId, answer.VerseId, answer.Probability }, "IX_VerseTopicAnswers_TopicId_VerseId_Probability");
            entity.HasIndex(answer => new { answer.VerseId, answer.TopicId }, "IX_VerseTopicAnswers_VerseId_TopicId");
            entity.HasOne<BibleVerse>()
                .WithMany()
                .HasForeignKey(answer => answer.VerseId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Topic>()
                .WithMany()
                .HasForeignKey(answer => answer.TopicId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<TopicOption>()
                .WithMany()
                .HasForeignKey(answer => answer.OptionId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    public async Task InitializeAsync()
    {
        await Database.MigrateAsync();
    }

    public static string GetDbPath(ConfigProvider configProvider)
    {
        var path = Path.GetFullPath(Path.Combine(configProvider.AppConfigPath, configProvider.AppConfig.DbPath));

        // Ensure the folder is created
        var folder = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(folder);

        return path;
    }

    public static void Configure(DbContextOptionsBuilder options, ConfigProvider configProvider)
    {
        var connString = $"Data Source={GetDbPath(configProvider)}";

        options
            .UseSqlite(connString, opts => opts
                .UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery))
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
    }

}
