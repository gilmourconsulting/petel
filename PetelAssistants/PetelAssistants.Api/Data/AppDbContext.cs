using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Petel.Core.Session;
using PetelAssistants.Api.Models;
using PetelAssistants.Api.Tenancy;

namespace PetelAssistants.Api.Data
{
    /// <summary>
    /// Tenant-scoped DbContext for assist_schema.
    /// Every DbSet here maps to a table with a mandatory entity_id column.
    /// A global query filter (WHERE entity_id = &lt;current tenant&gt;) is applied to every
    /// tenant-scoped entity via ITenantContext. The filter is a no-op (returns nothing)
    /// when EntityId is 0 — use IgnoreQueryFilters() in those endpoints.
    /// </summary>
    public class AssistDbContext : DbContext
    {
        private readonly string _schemaName;
        private readonly ITenantContext _tenantContext;
        private readonly DataEncryptionService _encryptionService;

        public DbSet<User>           Users          { get; set; }
        public DbSet<Role>           Roles          { get; set; }
        public DbSet<UserRole>       UserRoles      { get; set; }
        public DbSet<RolesAction>    RolesActions   { get; set; }
        public DbSet<ActionAuditLog> ActionAuditLogs { get; set; }
        public DbSet<Person>         Persons        { get; set; }
        public DbSet<PersonDetail>   PersonDetails  { get; set; }
        public DbSet<PersonAddress>  PersonAddresses { get; set; }
        public DbSet<PersonPhone>     PersonPhones   { get; set; }
        public DbSet<Institution>            Institutions           { get; set; }
        public DbSet<InstitutionYearSettings> InstitutionYearSettings { get; set; }
        public DbSet<Entitlement>            Entitlements           { get; set; }
        public DbSet<EntitlementAllocation>  EntitlementAllocations { get; set; }
        public DbSet<SalaryUploadProcess>    SalaryUploadProcesses  { get; set; }
        public DbSet<SalaryUploadFileLog>    SalaryUploadFileLogs   { get; set; }
        public DbSet<Salary>                 Salaries               { get; set; }
        public DbSet<SalaryUploadWarning>    SalaryUploadWarnings   { get; set; }
        public DbSet<SalaryFieldMapping>     SalaryFieldMappings    { get; set; }
        public DbSet<SalaryDepartmentMapping> SalaryDepartmentMappings { get; set; }
        public DbSet<SalaryDepartmentMappingType> SalaryDepartmentMappingTypes { get; set; }
        public DbSet<LocalityComparisonSplit> LocalityComparisonSplits { get; set; }
        public DbSet<SalaryMonthSummary>     SalaryMonthSummaries   { get; set; }
        public DbSet<SalaryAnomaly>          SalaryAnomalies        { get; set; }
        public DbSet<DataMismatch>           DataMismatches         { get; set; }
        public DbSet<EntitlementFieldMapping>   EntitlementFieldMappings   { get; set; }
        public DbSet<PersonalEntitlementFieldMapping> PersonalEntitlementFieldMappings { get; set; }
        public DbSet<EntitlementUploadProcess>  EntitlementUploadProcesses { get; set; }
        public DbSet<MeitarRetrieveProcess>  MeitarRetrieveProcesses { get; set; }
        public DbSet<MeitarMutavim>          MeitarMutavim          { get; set; }
        public DbSet<MeitarMucarim>          MeitarMucarim          { get; set; }
        public DbSet<MeitarSharatim>         MeitarSharatim         { get; set; }
        public DbSet<MeitarCheshbonit>       MeitarCheshbonit       { get; set; }
        public DbSet<MeitarGy003>            MeitarGy003            { get; set; }
        public DbSet<MeitarGy019>            MeitarGy019            { get; set; }
        public DbSet<MeitarGy033>            MeitarGy033            { get; set; }
        public DbSet<MeitarMonthSummary>     MeitarMonthSummaries   { get; set; }
        public DbSet<MeitarEntitlementMatchProcess> MeitarEntitlementMatchProcesses { get; set; }
        public DbSet<MeitarMucarimEntitlementMatch> MeitarMucarimEntitlementMatches { get; set; }
        public DbSet<MeitarEntitlementShareMatch> MeitarEntitlementShareMatches { get; set; }
        public DbSet<YearlyBudget>             YearlyBudgets            { get; set; }
        public DbSet<YearlyBudgetDetail>       YearlyBudgetDetails      { get; set; }
        public DbSet<YearlyBudgetMonthDetail>  YearlyBudgetMonthDetails { get; set; }
        public DbSet<YearlyBudgetComparison>   YearlyBudgetComparisons  { get; set; }
        public DbSet<UserScreenPref>           UserScreenPrefs          { get; set; }
        public DbSet<EntityFullPositionHours>  EntityFullPositionHours  { get; set; }

        public AssistDbContext(
            DbContextOptions<AssistDbContext> options,
            IOptions<DatabaseSettings> dbSettings,
            ITenantContext tenantContext,
            DataEncryptionService encryptionService)
            : base(options)
        {
            _schemaName = dbSettings.Value.SchemaName;
            _tenantContext = tenantContext;
            _encryptionService = encryptionService;
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.HasDefaultSchema(_schemaName);

            // Prevent shared-schema types from leaking into assist_schema.
            modelBuilder.Ignore<UserLockReason>();
            modelBuilder.Ignore<SystemAction>();
            modelBuilder.Ignore<PhoneType>();
            modelBuilder.Ignore<AssistantType>();
            modelBuilder.Ignore<HebrewYear>();
            modelBuilder.Ignore<Status>();
            modelBuilder.Ignore<MeitarTopic>();
            modelBuilder.Ignore<ApprovalTypeWording>();

            modelBuilder.Entity<User>(entity =>
            {
                entity.ToTable("users");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.EntityId, e.Username }).IsUnique();

                entity.HasMany(u => u.UserRoles)
                    .WithOne(ur => ur.User)
                    .HasForeignKey(ur => ur.UserId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasQueryFilter(u => _tenantContext.EntityId != 0 && u.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<Role>(entity =>
            {
                entity.ToTable("roles");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.EntityId, e.Name }).IsUnique();

                entity.HasMany(r => r.UserRoles)
                    .WithOne(ur => ur.Role)
                    .HasForeignKey(ur => ur.RoleId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasMany(r => r.RolesActions)
                    .WithOne(ra => ra.Role)
                    .HasForeignKey(ra => ra.RoleId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasQueryFilter(r => _tenantContext.EntityId != 0 && r.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<UserRole>(entity =>
            {
                entity.ToTable("user_roles");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.UserId, e.RoleId }).IsUnique();

                entity.HasQueryFilter(ur => _tenantContext.EntityId != 0 && ur.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<RolesAction>(entity =>
            {
                entity.ToTable("roles_actions");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.RoleId, e.ActionId }).IsUnique();

                entity.HasQueryFilter(ra => _tenantContext.EntityId != 0 && ra.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<ActionAuditLog>(entity =>
            {
                entity.ToTable("action_audit_logs");
                entity.HasKey(e => e.Id);

                entity.HasQueryFilter(a => _tenantContext.EntityId != 0 && a.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<Person>(entity =>
            {
                entity.ToTable("persons");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.EntityId, e.IdNumber }).IsUnique();

                entity.Property(e => e.IdNumber)
                    .HasConversion(
                        v => _encryptionService.EncryptDeterministic(v),
                        v => _encryptionService.DecryptDeterministic(v));

                entity.HasMany(p => p.Details)
                    .WithOne(d => d.Person)
                    .HasForeignKey(d => d.PersonId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasMany(p => p.Addresses)
                    .WithOne(a => a.Person)
                    .HasForeignKey(a => a.PersonId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasMany(p => p.Phones)
                    .WithOne(ph => ph.Person)
                    .HasForeignKey(ph => ph.PersonId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasQueryFilter(p => _tenantContext.EntityId != 0 && p.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<PersonDetail>(entity =>
            {
                entity.ToTable("person_details");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.PersonId);

                entity.Property(e => e.Email)
                    .HasConversion(
                        v => v != null ? _encryptionService.Encrypt(v) : null,
                        v => v != null ? _encryptionService.Decrypt(v) : null);

                entity.HasQueryFilter(d => _tenantContext.EntityId != 0 && d.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<PersonAddress>(entity =>
            {
                entity.ToTable("person_addresses");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.PersonId);

                entity.Property(e => e.Street)
                    .HasConversion(
                        v => v != null ? _encryptionService.Encrypt(v) : null,
                        v => v != null ? _encryptionService.Decrypt(v) : null);

                entity.HasQueryFilter(a => _tenantContext.EntityId != 0 && a.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<PersonPhone>(entity =>
            {
                entity.ToTable("person_phones");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.PersonId);

                entity.Property(e => e.PhoneNumber)
                    .HasConversion(
                        v => v != null ? _encryptionService.Encrypt(v) : null,
                        v => v != null ? _encryptionService.Decrypt(v) : null);

                entity.HasQueryFilter(p => _tenantContext.EntityId != 0 && p.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<Institution>(entity =>
            {
                entity.ToTable("institutions");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.EntityId, e.Name }).IsUnique();
                entity.HasIndex(e => new { e.EntityId, e.InstitutionType });
                entity.HasIndex(e => new { e.EntityId, e.Symbol })
                    .IsUnique()
                    .HasFilter("symbol IS NOT NULL");

                entity.HasQueryFilter(e => _tenantContext.EntityId != 0 && e.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<InstitutionYearSettings>(entity =>
            {
                entity.ToTable("institution_year_settings");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.EntityId, e.InstitutionId, e.HebrewYearId }).IsUnique();
                entity.HasIndex(e => new { e.EntityId, e.HebrewYearId });
                entity.HasIndex(e => new { e.EntityId, e.HebrewYearId, e.Name }).IsUnique();
                entity.HasIndex(e => new { e.EntityId, e.HebrewYearId, e.Symbol })
                    .IsUnique()
                    .HasFilter("symbol IS NOT NULL");

                entity.HasOne(e => e.Institution)
                    .WithMany()
                    .HasForeignKey(e => e.InstitutionId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasQueryFilter(e => _tenantContext.EntityId != 0 && e.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<EntitlementFieldMapping>(entity =>
            {
                entity.ToTable("entitlement_field_mappings");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.EntityId).IsUnique();

                entity.HasQueryFilter(e => _tenantContext.EntityId != 0 && e.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<PersonalEntitlementFieldMapping>(entity =>
            {
                entity.ToTable("personal_entitlement_field_mappings");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.EntityId).IsUnique();

                entity.HasQueryFilter(e => _tenantContext.EntityId != 0 && e.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<EntitlementUploadProcess>(entity =>
            {
                entity.ToTable("entitlement_upload_processes");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.EntityId, e.HebrewYearId });

                entity.HasQueryFilter(e => _tenantContext.EntityId != 0 && e.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<Entitlement>(entity =>
            {
                entity.ToTable("entitlements");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.EntityId, e.HebrewYearId });

                entity.Property(e => e.PupilIdNumber)
                    .HasMaxLength(500)   // stores AES ciphertext, not raw 9-char ID
                    .HasConversion(
                        v => v == null ? null : _encryptionService.EncryptDeterministic(v),
                        v => v == null ? null : _encryptionService.DecryptDeterministic(v));

                entity.Property(e => e.PositionPercentage).HasPrecision(8, 4);

                entity.HasOne(e => e.Institution)
                    .WithMany()
                    .HasForeignKey(e => e.InstitutionId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasQueryFilter(e => _tenantContext.EntityId != 0 && e.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<EntitlementAllocation>(entity =>
            {
                entity.ToTable("entitlement_allocations");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.EntityId, e.EntitlementId });
                entity.HasIndex(e => e.PersonId);

                entity.HasOne(a => a.Person)
                    .WithMany()
                    .HasForeignKey(a => a.PersonId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasQueryFilter(a => _tenantContext.EntityId != 0 && a.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<SalaryUploadProcess>(entity =>
            {
                entity.ToTable("salary_upload_processes");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.EntityId, e.PeriodYear, e.PeriodMonth });

                entity.HasQueryFilter(e => _tenantContext.EntityId != 0 && e.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<Salary>(entity =>
            {
                entity.ToTable("salaries");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.EntityId, e.PeriodYear, e.PeriodMonth, e.NationalId, e.DepartmentId })
                    .IsUnique();

                entity.Property(e => e.NationalId)
                    .HasMaxLength(500)
                    .HasConversion(
                        v => _encryptionService.EncryptDeterministic(v),
                        v => _encryptionService.DecryptDeterministic(v));

                entity.HasOne(s => s.Process)
                    .WithMany(p => p.Salaries)
                    .HasForeignKey(s => s.ProcessId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(s => s.MatchedPerson)
                    .WithMany()
                    .HasForeignKey(s => s.MatchedPersonId)
                    .OnDelete(DeleteBehavior.SetNull);

                entity.HasOne(s => s.MatchedAllocation)
                    .WithMany()
                    .HasForeignKey(s => s.MatchedAllocationId)
                    .OnDelete(DeleteBehavior.SetNull);

                entity.HasQueryFilter(s => _tenantContext.EntityId != 0 && s.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<SalaryUploadWarning>(entity =>
            {
                entity.ToTable("salary_upload_warnings");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.ProcessId);
                entity.HasIndex(e => e.SalaryId);

                entity.HasOne(w => w.Process)
                    .WithMany(p => p.Warnings)
                    .HasForeignKey(w => w.ProcessId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(w => w.Salary)
                    .WithMany()
                    .HasForeignKey(w => w.SalaryId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasQueryFilter(w => _tenantContext.EntityId != 0 && w.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<SalaryUploadFileLog>(entity =>
            {
                entity.ToTable("salary_upload_file_logs");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.EntityId);
                entity.HasIndex(e => e.ProcessId);

                entity.HasOne(e => e.Process)
                    .WithMany()
                    .HasForeignKey(e => e.ProcessId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(e => e.User)
                    .WithMany()
                    .HasForeignKey(e => e.UserId)
                    .OnDelete(DeleteBehavior.SetNull);

                entity.HasQueryFilter(e => _tenantContext.EntityId != 0 && e.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<SalaryFieldMapping>(entity =>
            {
                entity.ToTable("salary_field_mappings");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.EntityId).IsUnique();

                entity.HasQueryFilter(e => _tenantContext.EntityId != 0 && e.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<SalaryDepartmentMapping>(entity =>
            {
                entity.ToTable("salary_department_mappings");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.EntityId, e.DepartmentId }).IsUnique();

                entity.HasQueryFilter(e => _tenantContext.EntityId != 0 && e.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<SalaryDepartmentMappingType>(entity =>
            {
                entity.ToTable("salary_department_mapping_types");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.SalaryDepartmentMappingId, e.AssistantTypeId }).IsUnique();

                entity.HasOne(e => e.SalaryDepartmentMapping)
                    .WithMany()
                    .HasForeignKey(e => e.SalaryDepartmentMappingId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasQueryFilter(e => _tenantContext.EntityId != 0 && e.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<LocalityComparisonSplit>(entity =>
            {
                entity.ToTable("locality_comparison_splits");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.EntityId);

                entity.HasQueryFilter(e => _tenantContext.EntityId != 0 && e.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<SalaryMonthSummary>(entity =>
            {
                entity.ToTable("salary_month_summaries");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.ProcessId);

                entity.HasOne(s => s.Process)
                    .WithMany(p => p.Summaries)
                    .HasForeignKey(s => s.ProcessId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(s => s.YearlyBudget)
                    .WithMany()
                    .HasForeignKey(s => s.YearlyBudgetId)
                    .OnDelete(DeleteBehavior.SetNull);

                entity.HasQueryFilter(e => _tenantContext.EntityId != 0 && e.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<SalaryAnomaly>(entity =>
            {
                entity.ToTable("salary_anomalies");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.ProcessId);
                entity.HasIndex(e => e.SalaryId);

                entity.Property(e => e.NationalId)
                    .HasMaxLength(500)
                    .HasConversion(
                        v => _encryptionService.EncryptDeterministic(v),
                        v => _encryptionService.DecryptDeterministic(v));

                entity.HasOne(a => a.Process)
                    .WithMany(p => p.Anomalies)
                    .HasForeignKey(a => a.ProcessId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(a => a.Salary)
                    .WithMany()
                    .HasForeignKey(a => a.SalaryId)
                    .OnDelete(DeleteBehavior.SetNull);

                entity.HasOne(a => a.MatchedPerson)
                    .WithMany()
                    .HasForeignKey(a => a.MatchedPersonId)
                    .OnDelete(DeleteBehavior.SetNull);

                entity.HasOne(a => a.MatchedAllocation)
                    .WithMany()
                    .HasForeignKey(a => a.MatchedAllocationId)
                    .OnDelete(DeleteBehavior.SetNull);

                entity.HasQueryFilter(e => _tenantContext.EntityId != 0 && e.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<DataMismatch>(entity =>
            {
                entity.ToTable("data_mismatches");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.EntityId, e.Source, e.PeriodYear, e.PeriodMonth });
                entity.HasIndex(e => new { e.EntityId, e.CheckCode });
                entity.HasIndex(e => e.SalaryId);
                entity.HasIndex(e => e.MeitarMucarimId);
                entity.HasIndex(e => e.SalaryProcessId);
                entity.HasIndex(e => new { e.SalaryId, e.CheckCode })
                    .IsUnique()
                    .HasFilter("is_current AND salary_id IS NOT NULL");
                entity.HasIndex(e => new { e.MeitarMucarimId, e.CheckCode })
                    .IsUnique()
                    .HasFilter("is_current AND meitar_mucarim_id IS NOT NULL");

                entity.Property(e => e.ActualValue).HasPrecision(14, 4);
                entity.Property(e => e.ExpectedValue).HasPrecision(14, 4);
                entity.Property(e => e.PositionPercentage).HasPrecision(8, 2);
                entity.Property(e => e.TotalSalary).HasPrecision(14, 2);
                entity.Property(e => e.NationalId)
                    .HasMaxLength(500)
                    .HasConversion(
                        v => EncryptStoredId(_encryptionService, v),
                        v => DecryptStoredId(_encryptionService, v));

                entity.HasOne(m => m.Salary)
                    .WithMany()
                    .HasForeignKey(m => m.SalaryId)
                    .OnDelete(DeleteBehavior.SetNull);

                entity.HasOne(m => m.SalaryProcess)
                    .WithMany()
                    .HasForeignKey(m => m.SalaryProcessId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(m => m.MeitarMucarim)
                    .WithMany()
                    .HasForeignKey(m => m.MeitarMucarimId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(m => m.MatchProcess)
                    .WithMany()
                    .HasForeignKey(m => m.MatchProcessId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(m => m.MatchedPerson)
                    .WithMany()
                    .HasForeignKey(m => m.MatchedPersonId)
                    .OnDelete(DeleteBehavior.SetNull);

                entity.HasOne(m => m.MatchedAllocation)
                    .WithMany()
                    .HasForeignKey(m => m.MatchedAllocationId)
                    .OnDelete(DeleteBehavior.SetNull);

                entity.HasQueryFilter(e => _tenantContext.EntityId != 0 && e.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<MeitarRetrieveProcess>(entity =>
            {
                entity.ToTable("meitar_retrieve_processes");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.EntityId, e.PeriodYear, e.PeriodMonth });

                entity.HasQueryFilter(e => _tenantContext.EntityId != 0 && e.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<MeitarMutavim>(entity =>
            {
                entity.ToTable("meitar_mutavim");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.EntityId, e.PeriodYear, e.PeriodMonth });

                entity.HasOne(m => m.Process)
                    .WithMany(p => p.Rows)
                    .HasForeignKey(m => m.ProcessId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasQueryFilter(m => _tenantContext.EntityId != 0 && m.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<MeitarMucarim>(entity =>
            {
                entity.ToTable("meitar_mucarim");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.EntityId, e.PeriodYear, e.PeriodMonth });

                entity.HasOne(m => m.Process)
                    .WithMany(p => p.MucarimRows)
                    .HasForeignKey(m => m.ProcessId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasQueryFilter(m => _tenantContext.EntityId != 0 && m.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<MeitarSharatim>(entity =>
            {
                entity.ToTable("meitar_sharatim");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.EntityId, e.PeriodYear, e.PeriodMonth });
                entity.HasIndex(e => e.InstitutionId);
                entity.HasIndex(e => e.HebrewYearId);

                entity.HasOne(m => m.Process)
                    .WithMany(p => p.SharatimRows)
                    .HasForeignKey(m => m.ProcessId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(m => m.Institution)
                    .WithMany()
                    .HasForeignKey(m => m.InstitutionId)
                    .OnDelete(DeleteBehavior.SetNull);

                entity.HasQueryFilter(m => _tenantContext.EntityId != 0 && m.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<MeitarCheshbonit>(entity =>
            {
                entity.ToTable("meitar_cheshbonit");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.EntityId, e.PeriodYear, e.PeriodMonth });

                entity.HasOne(m => m.Process)
                    .WithMany(p => p.CheshbonitRows)
                    .HasForeignKey(m => m.ProcessId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasQueryFilter(m => _tenantContext.EntityId != 0 && m.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<MeitarGy003>(entity =>
            {
                entity.ToTable("meitar_gy003");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.EntityId, e.PeriodYear, e.PeriodMonth });

                entity.HasOne(m => m.Process)
                    .WithMany(p => p.Gy003Rows)
                    .HasForeignKey(m => m.ProcessId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasQueryFilter(m => _tenantContext.EntityId != 0 && m.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<MeitarGy019>(entity =>
            {
                entity.ToTable("meitar_gy019");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.EntityId, e.PeriodYear, e.PeriodMonth });

                entity.HasOne(m => m.Process)
                    .WithMany(p => p.Gy019Rows)
                    .HasForeignKey(m => m.ProcessId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasQueryFilter(m => _tenantContext.EntityId != 0 && m.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<MeitarGy033>(entity =>
            {
                entity.ToTable("meitar_gy033");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.EntityId, e.PeriodYear, e.PeriodMonth });

                entity.HasOne(m => m.Process)
                    .WithMany(p => p.Gy033Rows)
                    .HasForeignKey(m => m.ProcessId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasQueryFilter(m => _tenantContext.EntityId != 0 && m.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<MeitarMonthSummary>(entity =>
            {
                entity.ToTable("meitar_month_summaries");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.ProcessId);

                entity.HasOne(s => s.Process)
                    .WithMany(p => p.Summaries)
                    .HasForeignKey(s => s.ProcessId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(s => s.YearlyBudget)
                    .WithMany()
                    .HasForeignKey(s => s.YearlyBudgetId)
                    .OnDelete(DeleteBehavior.SetNull);

                entity.HasQueryFilter(e => _tenantContext.EntityId != 0 && e.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<MeitarEntitlementMatchProcess>(entity =>
            {
                entity.ToTable("meitar_entitlement_match_processes");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.EntityId, e.PeriodYear, e.PeriodMonth });

                entity.HasOne(e => e.Entitlement)
                    .WithMany()
                    .HasForeignKey(e => e.EntitlementId)
                    .OnDelete(DeleteBehavior.SetNull);

                entity.HasQueryFilter(e => _tenantContext.EntityId != 0 && e.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<MeitarMucarimEntitlementMatch>(entity =>
            {
                entity.ToTable("meitar_mucarim_entitlement_matches");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.MeitarMucarimId);
                entity.HasIndex(e => e.EntitlementId);
                entity.HasIndex(e => e.MatchProcessId);

                entity.HasOne(m => m.MeitarMucarim)
                    .WithMany()
                    .HasForeignKey(m => m.MeitarMucarimId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(m => m.Entitlement)
                    .WithMany()
                    .HasForeignKey(m => m.EntitlementId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(m => m.MatchProcess)
                    .WithMany(p => p.Matches)
                    .HasForeignKey(m => m.MatchProcessId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasQueryFilter(e => _tenantContext.EntityId != 0 && e.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<MeitarEntitlementShareMatch>(entity =>
            {
                entity.ToTable("meitar_entitlement_share_matches");
                entity.HasKey(e => e.Id);

                entity.HasOne(m => m.MeitarMutavim).WithMany()
                    .HasForeignKey(m => m.MeitarMutavimId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(m => m.MeitarGy003).WithMany()
                    .HasForeignKey(m => m.MeitarGy003Id).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(m => m.MeitarGy019).WithMany()
                    .HasForeignKey(m => m.MeitarGy019Id).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(m => m.MeitarGy033).WithMany()
                    .HasForeignKey(m => m.MeitarGy033Id).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(m => m.Entitlement).WithMany()
                    .HasForeignKey(m => m.EntitlementId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(m => m.MatchProcess).WithMany()
                    .HasForeignKey(m => m.MatchProcessId).OnDelete(DeleteBehavior.Restrict);

                entity.HasQueryFilter(e => _tenantContext.EntityId != 0 && e.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<YearlyBudget>(entity =>
            {
                entity.ToTable("yearly_budgets");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.EntityId, e.HebrewYearId });
                entity.HasIndex(e => e.MasterYearlyBudgetId);

                entity.HasQueryFilter(e => _tenantContext.EntityId != 0 && e.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<YearlyBudgetDetail>(entity =>
            {
                entity.ToTable("yearly_budget_details");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.YearlyBudgetId);
                entity.HasIndex(e => new { e.YearlyBudgetId, e.AssistantTypeId }).IsUnique();
                entity.Property(e => e.Fte).HasPrecision(10, 4);

                entity.HasOne(d => d.YearlyBudget)
                    .WithMany(b => b.Details)
                    .HasForeignKey(d => d.YearlyBudgetId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasQueryFilter(e => _tenantContext.EntityId != 0 && e.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<YearlyBudgetMonthDetail>(entity =>
            {
                entity.ToTable("yearly_budget_month_details");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.YearlyBudgetId);
                entity.HasIndex(e => new { e.YearlyBudgetId, e.AssistantTypeId, e.PeriodYear, e.PeriodMonth }).IsUnique();

                entity.HasOne(m => m.YearlyBudget)
                    .WithMany(b => b.MonthDetails)
                    .HasForeignKey(m => m.YearlyBudgetId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasQueryFilter(e => _tenantContext.EntityId != 0 && e.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<YearlyBudgetComparison>(entity =>
            {
                entity.ToTable("yearly_budget_comparisons");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.YearlyBudgetId);
                entity.HasIndex(e => new { e.YearlyBudgetId, e.PeriodYear, e.PeriodMonth });
                entity.Property(e => e.BudgetFte).HasPrecision(10, 4);

                entity.HasOne(c => c.YearlyBudget)
                    .WithMany(b => b.Comparisons)
                    .HasForeignKey(c => c.YearlyBudgetId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(c => c.SalaryProcess)
                    .WithMany(p => p.BudgetComparisons)
                    .HasForeignKey(c => c.SalaryProcessId)
                    .OnDelete(DeleteBehavior.SetNull);

                entity.HasOne(c => c.MeitarProcess)
                    .WithMany(p => p.BudgetComparisons)
                    .HasForeignKey(c => c.MeitarProcessId)
                    .OnDelete(DeleteBehavior.SetNull);

                entity.HasQueryFilter(e => _tenantContext.EntityId != 0 && e.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<UserScreenPref>(entity =>
            {
                entity.ToTable("user_screen_prefs");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.EntityId, e.UserId, e.ScreenKey }).IsUnique();

                entity.HasOne(p => p.User)
                    .WithMany()
                    .HasForeignKey(p => p.UserId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasQueryFilter(e => _tenantContext.EntityId != 0 && e.EntityId == _tenantContext.EntityId);
            });

            modelBuilder.Entity<EntityFullPositionHours>(entity =>
            {
                entity.ToTable("entity_full_position_hours");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.EntityId);
                entity.HasIndex(e => new { e.EntityId, e.HebrewYearId }).IsUnique();
                entity.Property(e => e.Hours).HasPrecision(8, 2);

                entity.HasQueryFilter(e => _tenantContext.EntityId != 0 && e.EntityId == _tenantContext.EntityId);
            });
        }

        private static string? EncryptStoredId(DataEncryptionService encryption, string? value) =>
            string.IsNullOrWhiteSpace(value) ? value : encryption.EncryptDeterministic(value);

        private static string? DecryptStoredId(DataEncryptionService encryption, string? value) =>
            string.IsNullOrWhiteSpace(value) ? value : encryption.DecryptDeterministic(value);
    }

    /// <summary>Configuration for assist_schema. Bound to "Database" in appsettings.</summary>
    public class DatabaseSettings
    {
        public string SchemaName { get; set; } = "assist_schema";
    }
}
