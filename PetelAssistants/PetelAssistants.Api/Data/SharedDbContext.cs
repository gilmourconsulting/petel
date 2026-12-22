using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PetelAssistants.Api.Models;

namespace PetelAssistants.Api.Data
{
    /// <summary>
    /// Read-mostly DbContext for shared_schema — global reference data with no tenant ownership.
    /// No global query filters — shared data is visible to all tenants.
    /// </summary>
    public class SharedDbContext : DbContext
    {
        private readonly string _schemaName;

        public DbSet<Entity>          Entities         { get; set; }
        public DbSet<EntityType>      EntityTypes      { get; set; }
        public DbSet<SystemAttribute> SystemAttributes { get; set; }
        public DbSet<HebrewYear>      HebrewYears      { get; set; }
        public DbSet<MenuItem>        MenuItems        { get; set; }
        public DbSet<SystemAction>    SystemActions    { get; set; }
        public DbSet<ActionType>      ActionTypes      { get; set; }
        public DbSet<UserLockReason>  UserLockReasons  { get; set; }
        public DbSet<PhoneType>       PhoneTypes       { get; set; }
        public DbSet<AssistantType>              AssistantTypes              { get; set; }
        public DbSet<AssistantLevel>             AssistantLevels             { get; set; }
        public DbSet<MinistryParticipationOption> MinistryParticipationOptions { get; set; }
        public DbSet<MeitarDataFilterValue>       MeitarDataFilterValues       { get; set; }
        public DbSet<MeitarTopic>                 MeitarTopics                 { get; set; }
        public DbSet<ApprovalTypeWording>         ApprovalTypeWordings         { get; set; }
        public DbSet<ClassClassification>         ClassClassifications         { get; set; }
        public DbSet<ClassAssistantBudgetHours>   ClassAssistantBudgetHours    { get; set; }
        public DbSet<BudgetHourValue>             BudgetHourValues             { get; set; }
        public DbSet<FullPositionHours>           FullPositionHours            { get; set; }
        public DbSet<HebrewYearMonthStudyDays>    HebrewYearMonthStudyDays     { get; set; }
        public DbSet<Status>                      Statuses                     { get; set; }

        public SharedDbContext(
            DbContextOptions<SharedDbContext> options,
            IOptions<SharedDatabaseSettings> dbSettings)
            : base(options)
        {
            _schemaName = dbSettings.Value.SchemaName;
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.HasDefaultSchema(_schemaName);

            // Prevent assist-schema types from leaking into shared_schema.
            // User and RolesAction live in AssistDbContext (assist_schema).
            modelBuilder.Ignore<User>();
            modelBuilder.Ignore<RolesAction>();

            modelBuilder.Entity<Entity>(entity =>
            {
                entity.ToTable("entities");
                entity.HasKey(e => e.Id);

                entity.HasOne(e => e.EntityType)
                    .WithMany(et => et.Entities)
                    .HasForeignKey(e => e.EntityTypeId)
                    .OnDelete(DeleteBehavior.SetNull);

                entity.HasOne(e => e.ParentEntity)
                    .WithMany(p => p.ChildEntities)
                    .HasForeignKey(e => e.ParentEntityId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<EntityType>(entity =>
            {
                entity.ToTable("entity_types");
                entity.HasKey(e => e.Id);
            });

            modelBuilder.Entity<SystemAttribute>(entity =>
            {
                entity.ToTable("system_attributes");
                entity.HasKey(e => e.Id);
            });

            modelBuilder.Entity<HebrewYear>(entity =>
            {
                entity.ToTable("hebrew_years");
                entity.HasKey(e => e.Id);
            });

            modelBuilder.Entity<MenuItem>(entity =>
            {
                entity.ToTable("menu_items");
                entity.HasKey(e => e.Id);
            });

            modelBuilder.Entity<SystemAction>(entity =>
            {
                entity.ToTable("actions");
                entity.HasKey(e => e.Id);

                entity.HasOne(a => a.ActionType)
                    .WithMany(at => at.Actions)
                    .HasForeignKey(a => a.ActionTypeId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<ActionType>(entity =>
            {
                entity.ToTable("action_types");
                entity.HasKey(e => e.Id);
            });

            modelBuilder.Entity<UserLockReason>(entity =>
            {
                entity.ToTable("user_lock_reasons");
                entity.HasKey(e => e.Id);
            });

            modelBuilder.Entity<PhoneType>(entity =>
            {
                entity.ToTable("phone_types");
                entity.HasKey(e => e.Id);
            });

            modelBuilder.Entity<AssistantType>(entity =>
            {
                entity.ToTable("assistant_types");
                entity.HasKey(e => e.Id);
            });

            modelBuilder.Entity<AssistantLevel>(entity =>
            {
                entity.ToTable("assistant_levels");
                entity.HasKey(e => e.Id);
            });

            modelBuilder.Entity<MinistryParticipationOption>(entity =>
            {
                entity.ToTable("ministry_participation_options");
                entity.HasKey(e => e.Id);
            });

            modelBuilder.Entity<MeitarDataFilterValue>(entity =>
            {
                entity.ToTable("meitar_data_filter_values");
                entity.HasKey(e => e.Id);
            });

            modelBuilder.Entity<MeitarTopic>(entity =>
            {
                entity.ToTable("meitar_topics");
                entity.HasKey(e => e.Id);
            });

            modelBuilder.Entity<ApprovalTypeWording>(entity =>
            {
                entity.ToTable("approval_type_wordings");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.Wording).IsUnique();

                entity.HasOne(e => e.AssistantType)
                    .WithMany()
                    .HasForeignKey(e => e.AssistantTypeId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<ClassClassification>(entity =>
            {
                entity.ToTable("class_classifications");
                entity.HasKey(e => e.Id);
            });

            modelBuilder.Entity<ClassAssistantBudgetHours>(entity =>
            {
                entity.ToTable("class_assistant_budget_hours");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.HebrewYearId, e.SchoolLevel, e.IsSpecialEducation, e.ClassClassificationId })
                    .IsUnique();

                entity.HasOne(e => e.HebrewYear)
                    .WithMany()
                    .HasForeignKey(e => e.HebrewYearId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(e => e.ClassClassification)
                    .WithMany()
                    .HasForeignKey(e => e.ClassClassificationId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<BudgetHourValue>(entity =>
            {
                entity.ToTable("budget_hour_values");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.HebrewYearId).IsUnique();

                entity.HasOne(e => e.HebrewYear)
                    .WithMany()
                    .HasForeignKey(e => e.HebrewYearId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<FullPositionHours>(entity =>
            {
                entity.ToTable("full_position_hours");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.HebrewYearId).IsUnique();
                entity.Property(e => e.Hours).HasPrecision(8, 2);
                entity.Property(e => e.WeeksPerMonth).HasPrecision(8, 2);
                entity.Property(e => e.KindergardenHelpSixDayExtraPct).HasPrecision(8, 2);

                entity.HasOne(e => e.HebrewYear)
                    .WithMany()
                    .HasForeignKey(e => e.HebrewYearId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<HebrewYearMonthStudyDays>(entity =>
            {
                entity.ToTable("hebrew_year_month_study_days");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.HebrewYearId, e.PeriodYear, e.PeriodMonth }).IsUnique();

                entity.HasOne(e => e.HebrewYear)
                    .WithMany()
                    .HasForeignKey(e => e.HebrewYearId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<Status>(entity =>
            {
                entity.ToTable("statuses");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.Object, e.Code }).IsUnique();
            });
        }
    }

    /// <summary>Configuration for shared_schema connection. Bound to "SharedDatabase" in appsettings.</summary>
    public class SharedDatabaseSettings
    {
        public string SchemaName { get; set; } = "shared_schema";
    }
}
