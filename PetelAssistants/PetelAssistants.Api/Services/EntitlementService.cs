using Microsoft.EntityFrameworkCore;
using Petel.Core.Abstractions;
using PetelAssistants.Api.Data;
using PetelAssistants.Api.DTOs;
using PetelAssistants.Api.Helpers;
using PetelAssistants.Api.Models;

namespace PetelAssistants.Api.Services
{
    public class EntitlementService
    {
        private readonly AssistDbContext _context;
        private readonly SharedDbContext _sharedContext;
        private readonly OrgUnitService _orgUnitService;
        private readonly IAttributeCache _attributeCache;
        private readonly MeitarMucarimEntitlementMatchService _mucarimMatchService;
        private readonly MeitarEntitlementShareMatchService _shareMatchService;
        private readonly ILogger<EntitlementService> _logger;

        public EntitlementService(
            AssistDbContext context,
            SharedDbContext sharedContext,
            OrgUnitService orgUnitService,
            IAttributeCache attributeCache,
            MeitarMucarimEntitlementMatchService mucarimMatchService,
            MeitarEntitlementShareMatchService shareMatchService,
            ILogger<EntitlementService> logger)
        {
            _context = context;
            _sharedContext = sharedContext;
            _orgUnitService = orgUnitService;
            _attributeCache = attributeCache;
            _mucarimMatchService = mucarimMatchService;
            _shareMatchService = shareMatchService;
            _logger = logger;
        }

        /// <summary>
        /// Returns last-version entitlements for the given year. kind is optional; omit or pass null/empty to return all.
        /// </summary>
        public async Task<List<EntitlementListItemDto>> ListEntitlementsAsync(int entityId, int yearId, string? kind)
        {
            var items = await _context.Entitlements
                .AsNoTracking()
                .Where(e => e.HebrewYearId == yearId && e.IsLastVersion)
                .OrderByDescending(e => e.Id)
                .ToListAsync();

            var allocatedHoursMap = await BuildAllocatedHoursByMasterAsync(items);

            return await MapListAsync(items, allocatedHoursMap);
        }

        /// <summary>
        /// Last-version entitlements whose date range overlaps [from, to] (inclusive).
        /// </summary>
        public async Task<List<EntitlementListItemDto>> ListEntitlementsOverlappingAsync(DateOnly from, DateOnly to)
        {
            var items = await _context.Entitlements
                .AsNoTracking()
                .Where(e => e.IsLastVersion && e.StartDate <= to && e.EndDate >= from)
                .OrderByDescending(e => e.Id)
                .ToListAsync();

            var allocatedHoursMap = await BuildAllocatedHoursByMasterAsync(items);
            return await MapListAsync(items, allocatedHoursMap);
        }

        public async Task<List<EntitlementAllocationDto>> ListAllocationsAsync(int entitlementId)
        {
            var entitlement = await _context.Entitlements.AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == entitlementId)
                ?? throw new InvalidOperationException("זכאות לא נמצאה");

            var versionIds = await GetVersionIdsForMasterAsync(entitlement.MasterEntitlementId);

            var allocations = await _context.EntitlementAllocations
                .AsNoTracking()
                .Where(a => versionIds.Contains(a.EntitlementId))
                .OrderByDescending(a => a.Id)
                .ToListAsync();

            if (allocations.Count == 0)
                return new List<EntitlementAllocationDto>();

            var personIds = allocations.Select(a => a.PersonId).Distinct().ToList();

            var nameMap = await _context.PersonDetails
                .AsNoTracking()
                .Where(pd => pd.IsLastVersion && personIds.Contains(pd.PersonId))
                .Select(pd => new { pd.PersonId, pd.FirstName, pd.LastName })
                .ToDictionaryAsync(pd => pd.PersonId, pd => $"{pd.FirstName} {pd.LastName}".Trim());

            return allocations.Select(a => new EntitlementAllocationDto
            {
                Id             = a.Id,
                EntitlementId  = a.EntitlementId,
                PersonId       = a.PersonId,
                PersonFullName = nameMap.TryGetValue(a.PersonId, out var n) ? n : string.Empty,
                StartDate      = a.StartDate,
                EndDate        = a.EndDate,
                Hours          = a.Hours,
                HoursUnit      = a.HoursUnit,
                IsActive       = a.IsActive
            }).ToList();
        }

        /// <summary>
        /// Person IDs that have at least one active allocation on an entitlement for the given Hebrew year.
        /// </summary>
        public async Task<HashSet<int>> GetAllocatedPersonIdsAsync(int yearId)
        {
            var ids = await (
                from a in _context.EntitlementAllocations.AsNoTracking()
                join e in _context.Entitlements.AsNoTracking() on a.EntitlementId equals e.Id
                where a.IsActive && e.HebrewYearId == yearId
                select a.PersonId
            ).Distinct().ToListAsync();

            return ids.ToHashSet();
        }

        public async Task<List<EntitlementAllocationDto>> ListAllocationsByPersonAsync(int personId, int? yearId = null)
        {
            var query =
                from a in _context.EntitlementAllocations.AsNoTracking()
                join e in _context.Entitlements.AsNoTracking() on a.EntitlementId equals e.Id
                where a.PersonId == personId
                select new { Allocation = a, Entitlement = e };

            if (yearId is > 0)
                query = query.Where(r => r.Entitlement.HebrewYearId == yearId.Value);

            var rows = await query.OrderByDescending(r => r.Allocation.Id).ToListAsync();

            if (rows.Count == 0)
                return new List<EntitlementAllocationDto>();

            var personName = await _context.PersonDetails
                .AsNoTracking()
                .Where(pd => pd.IsLastVersion && pd.PersonId == personId)
                .Select(pd => $"{pd.FirstName} {pd.LastName}".Trim())
                .FirstOrDefaultAsync() ?? string.Empty;

            var assistantTypeIds = rows.Select(r => r.Entitlement.AssistantTypeId).Distinct().ToList();
            var institutionIds = rows.Where(r => r.Entitlement.InstitutionId.HasValue)
                                .Select(r => r.Entitlement.InstitutionId!.Value).Distinct().ToList();
            var hebrewYearIds = rows.Select(r => r.Entitlement.HebrewYearId).Distinct().ToList();

            var assistantTypes = await _sharedContext.AssistantTypes
                .AsNoTracking()
                .Where(at => assistantTypeIds.Contains(at.Id))
                .ToDictionaryAsync(at => at.Id, at => at.DisplayName);

            var yearRoster = institutionIds.Count == 0
                ? new List<InstitutionYearSettings>()
                : await _context.InstitutionYearSettings
                    .AsNoTracking()
                    .Where(s => institutionIds.Contains(s.InstitutionId)
                                && hebrewYearIds.Contains(s.HebrewYearId))
                    .ToListAsync();
            var schoolsByYear = yearRoster
                .GroupBy(s => (s.HebrewYearId, s.InstitutionId))
                .ToDictionary(g => g.Key, g => g.First().Name);

            var masterFallback = institutionIds.Count == 0
                ? new Dictionary<int, string>()
                : await _context.Institutions
                    .AsNoTracking()
                    .Where(e => institutionIds.Contains(e.Id))
                    .ToDictionaryAsync(e => e.Id, e => e.Name);

            var hebrewYears = await _sharedContext.HebrewYears
                .AsNoTracking()
                .Where(y => hebrewYearIds.Contains(y.Id))
                .ToDictionaryAsync(y => y.Id, y => y.YearName);

            return rows.Select(r =>
            {
                string? schoolName = null;
                if (r.Entitlement.InstitutionId.HasValue)
                {
                    if (!schoolsByYear.TryGetValue((r.Entitlement.HebrewYearId, r.Entitlement.InstitutionId.Value), out schoolName))
                        masterFallback.TryGetValue(r.Entitlement.InstitutionId.Value, out schoolName);
                }
                assistantTypes.TryGetValue(r.Entitlement.AssistantTypeId, out var typeName);
                hebrewYears.TryGetValue(r.Entitlement.HebrewYearId, out var yearName);

                return new EntitlementAllocationDto
                {
                    Id                = r.Allocation.Id,
                    EntitlementId     = r.Allocation.EntitlementId,
                    PersonId          = r.Allocation.PersonId,
                    PersonFullName    = personName,
                    HebrewYearId      = r.Entitlement.HebrewYearId,
                    HebrewYearName    = yearName,
                    StartDate         = r.Allocation.StartDate,
                    EndDate           = r.Allocation.EndDate,
                    Hours             = r.Allocation.Hours,
                    HoursUnit         = r.Allocation.HoursUnit,
                    IsActive          = r.Allocation.IsActive,
                    AssistantTypeName = typeName,
                    SchoolName        = schoolName
                };
            }).ToList();
        }

        public async Task<int> CreateAllocationAsync(int entityId, int? userId, int entitlementId, CreateEntitlementAllocationRequest request)
        {
            var entitlement = await _context.Entitlements.AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == entitlementId)
                ?? throw new InvalidOperationException("זכאות לא נמצאה");

            if (!entitlement.IsLastVersion || entitlement.IsCancelled)
                throw new InvalidOperationException("ניתן להקצות רק לזכאות פעילה בגרסה האחרונה");

            if (!entitlement.IsValid)
                throw new InvalidOperationException("לא ניתן להקצות לזכאות שאינה תקינה");

            var personExists = await _context.Persons.AsNoTracking()
                .AnyAsync(p => p.Id == request.PersonId);
            if (!personExists)
                throw new InvalidOperationException("אדם לא נמצא ברשות זו");

            ValidateHoursUnit(request.HoursUnit);

            if (request.Hours <= 0)
                throw new InvalidOperationException("מספר שעות חייב להיות גדול מאפס");

            var startDate = request.StartDate ?? entitlement.StartDate;
            var endDate   = request.EndDate   ?? entitlement.EndDate;

            if (startDate > endDate)
                throw new InvalidOperationException("תאריך התחלה חייב להיות לפני תאריך סיום");

            var now = DateTime.UtcNow;
            var allocation = new EntitlementAllocation
            {
                EntityId      = entityId,
                EntitlementId = entitlementId,
                PersonId      = request.PersonId,
                StartDate     = startDate,
                EndDate       = endDate,
                Hours         = request.Hours,
                HoursUnit     = request.HoursUnit,
                IsActive      = true,
                UserId        = userId,
                UpdateUser    = userId,
                CreatedAt     = now,
                UpdatedAt     = now
            };

            _context.EntitlementAllocations.Add(allocation);
            await _context.SaveChangesAsync();

            _logger.LogInformation("Created allocation {Id} for entitlement {EntitlementId}", allocation.Id, entitlementId);
            return allocation.Id;
        }

        public async Task DeactivateAllocationAsync(int? userId, int allocationId)
        {
            var allocation = await _context.EntitlementAllocations.FirstOrDefaultAsync(a => a.Id == allocationId)
                ?? throw new InvalidOperationException("הקצאה לא נמצאה");

            allocation.IsActive   = false;
            allocation.UpdateUser = userId;
            allocation.UpdatedAt  = DateTime.UtcNow;
            await _context.SaveChangesAsync();
        }

        public async Task<EntitlementListItemDto?> GetEntitlementAsync(int id)
        {
            var item = await _context.Entitlements
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == id);

            if (item == null)
                return null;

            var allocatedHoursMap = await BuildAllocatedHoursByMasterAsync(new List<Entitlement> { item });
            var list = await MapListAsync(new List<Entitlement> { item }, allocatedHoursMap);
            return list.FirstOrDefault();
        }

        public async Task<List<EntitlementListItemDto>> GetHistoryAsync(int masterEntitlementId)
        {
            var items = await _context.Entitlements
                .AsNoTracking()
                .Where(e => e.MasterEntitlementId == masterEntitlementId)
                .OrderBy(e => e.Version)
                .ToListAsync();

            if (items.Count == 0)
                return new List<EntitlementListItemDto>();

            var allocatedHoursMap = await BuildAllocatedHoursByMasterAsync(items);
            return await MapListAsync(items, allocatedHoursMap);
        }

        public async Task<int> CreateEntitlementAsync(
            int entityId,
            int? userId,
            CreateEntitlementRequest request,
            EntitlementUploadValidity? uploadValidity = null)
        {
            var assistantType = await LoadAssistantTypeAsync(request.AssistantTypeId);
            var year = await LoadHebrewYearAsync(request.HebrewYearId);

            decimal hours;
            string hoursUnit;
            decimal? positionPercentage;
            if (IsKindergardenHelp(assistantType.Name))
            {
                if (request.InstitutionId is not int kindergardenHelpInstitutionId)
                    throw new InvalidOperationException("יש לבחור גן לזכאות עזר גן");

                var sized = await ResolveKindergardenHelpSizeAsync(
                    entityId, request.HebrewYearId, kindergardenHelpInstitutionId);
                hours = sized.Hours;
                hoursUnit = HoursUnits.Weekly;
                positionPercentage = sized.Fte;
            }
            else
            {
                (hours, hoursUnit, _) = ResolveHoursForCreate(assistantType, request);
                positionPercentage = await ComputePositionRatioAsync(request.HebrewYearId, hours);
            }

            ValidateHoursUnit(hoursUnit);

            var startDate = request.StartDate ?? year.StartDate
                ?? throw new InvalidOperationException("תאריך התחלה נדרש — הגדר תאריכים לשנה העברית");
            var endDate = request.EndDate ?? year.EndDate
                ?? throw new InvalidOperationException("תאריך סיום נדרש — הגדר תאריכים לשנה העברית");

            ValidateDates(startDate, endDate, year);

            bool isPersonal = IsPersonalLevel(assistantType.Level);
            bool allowInvalid = uploadValidity != null;
            ValidateKindFields(
                isPersonal,
                request.InstitutionId,
                request.PupilIdNumber,
                request.PupilFirstName,
                request.PupilLastName,
                allowInvalid);

            var className = NormalizeOptionalText(request.ClassName);
            if (IsClassHelp(assistantType.Name) && string.IsNullOrWhiteSpace(className))
                throw new InvalidOperationException("שם כיתה נדרש לזכאות מסוג סייעת כיתתית");

            string? pupilIdNumber = null;
            if (isPersonal)
            {
                var (normalized, hardError, isInvalid) = EvaluatePupilId(request.PupilIdNumber);
                if (hardError != null)
                    throw new InvalidOperationException(hardError);
                if (isInvalid && !allowInvalid)
                    throw new InvalidOperationException("מספר תעודת זהות לא תקין — ספרת ביקורת שגויה");
                pupilIdNumber = normalized;
            }

            if (request.InstitutionId.HasValue)
                await ValidateInstitutionInYearAsync(request.HebrewYearId, request.InstitutionId.Value);
            else if (!allowInvalid)
                throw new InvalidOperationException("יש לבחור בית ספר או גן");

            await ValidateClassClassificationAsync(request.ClassClassificationId);

            if (hours <= 0)
                throw new InvalidOperationException("מספר שעות חייב להיות גדול מאפס");

            if (request.MinistryParticipationPct < 0 || request.MinistryParticipationPct > 100)
                throw new InvalidOperationException("אחוז השתתפות משרד החינוך חייב להיות בין 0 ל-100");

            await ValidateNoOverlapAsync(
                excludeMasterId: null,
                assistantType,
                startDate,
                endDate,
                request.InstitutionId,
                className,
                pupilIdNumber);

            var now = DateTime.UtcNow;
            var entitlement = new Entitlement
            {
                EntityId                 = entityId,
                HebrewYearId             = request.HebrewYearId,
                AssistantTypeId          = request.AssistantTypeId,
                StartDate                = startDate,
                EndDate                  = endDate,
                ApprovalDate             = request.ApprovalDate,
                Hours                    = hours,
                HoursUnit                = hoursUnit,
                PositionPercentage       = positionPercentage,
                MinistryParticipationPct = request.MinistryParticipationPct,
                InstitutionId            = request.InstitutionId,
                ClassName                = className,
                ClassClassificationId    = request.ClassClassificationId,
                PupilIdNumber            = pupilIdNumber,
                PupilFirstName           = isPersonal ? NormalizeRequiredText(request.PupilFirstName, "שם פרטי תלמיד") : null,
                PupilLastName            = isPersonal ? NormalizeRequiredText(request.PupilLastName, "שם משפחה תלמיד") : null,
                MasterEntitlementId      = 0,
                Version                  = 1,
                IsLastVersion            = true,
                IsCancelled              = false,
                IsActive                 = true,
                IsValid                  = uploadValidity?.IsValid ?? true,
                InvalidReasons           = uploadValidity?.ReasonsCsv,
                SourceInstitutionSymbol  = uploadValidity?.SourceInstitutionSymbol,
                SourceInstitutionName    = uploadValidity?.SourceInstitutionName,
                SourceCouncilName        = uploadValidity?.SourceCouncilName,
                SourceSupportCode        = uploadValidity?.SourceSupportCode,
                UserId                   = userId,
                UpdateUser               = userId,
                CreatedAt                = now,
                UpdatedAt                = now
            };

            _context.Entitlements.Add(entitlement);
            await _context.SaveChangesAsync();

            entitlement.MasterEntitlementId = entitlement.Id;
            await _context.SaveChangesAsync();

            await TryMatchMucarimForEntitlementAsync(entityId, userId, entitlement);
            if (entitlement.IsValid)
                await _shareMatchService.OnEntitlementChangedAsync(entitlement, userId);

            _logger.LogInformation("Created entitlement {Id} for entity {EntityId}", entitlement.Id, entityId);
            return entitlement.Id;
        }

        public async Task UpdateEntitlementAsync(int entityId, int? userId, int id, UpdateEntitlementRequest request)
        {
            var entitlement = await _context.Entitlements.FirstOrDefaultAsync(e => e.Id == id)
                ?? throw new InvalidOperationException("זכאות לא נמצאה");

            if (!entitlement.IsLastVersion)
                throw new InvalidOperationException("ניתן לערוך רק את הגרסה האחרונה של הזכאות");

            if (entitlement.IsCancelled)
                throw new InvalidOperationException("לא ניתן לערוך זכאות שבוטלה");

            // Repair rows created before master backfill / failed post-insert master assignment.
            if (entitlement.MasterEntitlementId <= 0)
                entitlement.MasterEntitlementId = entitlement.Id;

            // Existing entitlements may reference a type that was later deactivated.
            var assistantType = await LoadAssistantTypeAsync(entitlement.AssistantTypeId, requireActive: false);
            var year = await LoadHebrewYearAsync(entitlement.HebrewYearId, requireActive: false);

            if (request.MinistryParticipationPct < 0 || request.MinistryParticipationPct > 100)
                throw new InvalidOperationException("אחוז השתתפות משרד החינוך חייב להיות בין 0 ל-100");

            await ValidateClassClassificationAsync(request.ClassClassificationId);

            bool isPersonal = IsPersonalLevel(assistantType.Level);
            string? pupilFirstName = entitlement.PupilFirstName;
            string? pupilLastName = entitlement.PupilLastName;

            if (isPersonal)
            {
                pupilFirstName = NormalizeRequiredText(request.PupilFirstName, "שם פרטי תלמיד");
                pupilLastName = NormalizeRequiredText(request.PupilLastName, "שם משפחה תלמיד");
            }

            var datesChanged =
                entitlement.StartDate != request.StartDate ||
                entitlement.EndDate != request.EndDate;

            var changed =
                datesChanged ||
                entitlement.MinistryParticipationPct != request.MinistryParticipationPct ||
                entitlement.ClassClassificationId != request.ClassClassificationId ||
                (isPersonal && (
                    !string.Equals(entitlement.PupilFirstName, pupilFirstName, StringComparison.Ordinal) ||
                    !string.Equals(entitlement.PupilLastName, pupilLastName, StringComparison.Ordinal)));

            if (!changed)
                return;

            // Only re-validate year bounds when dates actually change (legacy rows may predate tighter year ranges).
            if (datesChanged)
                ValidateDates(request.StartDate, request.EndDate, year);

            await ValidateNoOverlapAsync(
                excludeMasterId: entitlement.MasterEntitlementId,
                assistantType,
                request.StartDate,
                request.EndDate,
                entitlement.InstitutionId,
                entitlement.ClassName,
                entitlement.PupilIdNumber);

            await CreateNewEntitlementVersionAsync(entitlement, userId, newVersion =>
            {
                newVersion.StartDate = request.StartDate;
                newVersion.EndDate = request.EndDate;
                newVersion.MinistryParticipationPct = request.MinistryParticipationPct;
                newVersion.ClassClassificationId = request.ClassClassificationId;
                if (isPersonal)
                {
                    newVersion.PupilFirstName = pupilFirstName;
                    newVersion.PupilLastName = pupilLastName;
                }
            });
        }

        /// <summary>
        /// Cancel creates a new version with is_cancelled=true; prior versions are preserved.
        /// </summary>
        public async Task DeactivateEntitlementAsync(int? userId, int id)
        {
            var entitlement = await _context.Entitlements.FirstOrDefaultAsync(e => e.Id == id)
                ?? throw new InvalidOperationException("זכאות לא נמצאה");

            if (!entitlement.IsLastVersion)
                throw new InvalidOperationException("ניתן לבטל רק את הגרסה האחרונה של הזכאות");

            if (entitlement.IsCancelled)
                throw new InvalidOperationException("הזכאות כבר בוטלה");

            await CreateNewEntitlementVersionAsync(entitlement, userId, newVersion =>
            {
                newVersion.IsCancelled = true;
                newVersion.IsActive = false;
            });
        }

        /// <summary>
        /// Active kindergartens for the tenant with second_help entitlement status for the year.
        /// </summary>
        public async Task<List<SecondHelpKindergartenStatusDto>> GetSecondHelpStatusAsync(int entityId, int yearId)
        {
            _ = await LoadHebrewYearAsync(yearId, requireActive: false);
            var type = await LoadSecondHelpTypeAsync();

            var kindergartens = await _context.InstitutionYearSettings
                .AsNoTracking()
                .Where(s => s.HebrewYearId == yearId
                            && s.InstitutionType == InstitutionTypes.Kindergarten)
                .OrderBy(s => s.Name)
                .ToListAsync();

            var entitlements = await _context.Entitlements
                .AsNoTracking()
                .Where(e => e.HebrewYearId == yearId
                            && e.AssistantTypeId == type.Id
                            && e.IsLastVersion
                            && !e.IsCancelled
                            && e.InstitutionId != null)
                .ToListAsync();

            var byInstitution = entitlements
                .GroupBy(e => e.InstitutionId!.Value)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(e => e.Id).First());

            var masterIds = entitlements.Select(e => e.MasterEntitlementId).Distinct().ToList();
            var versionRows = masterIds.Count == 0
                ? new List<(int Id, int MasterEntitlementId)>()
                : (await _context.Entitlements
                    .AsNoTracking()
                    .Where(e => masterIds.Contains(e.MasterEntitlementId))
                    .Select(e => new { e.Id, e.MasterEntitlementId })
                    .ToListAsync())
                  .Select(e => (e.Id, e.MasterEntitlementId))
                  .ToList();

            var versionIds = versionRows.Select(v => v.Id).ToList();
            var mastersWithAllocation = new HashSet<int>();
            if (versionIds.Count > 0)
            {
                var allocatedVersionIds = await _context.EntitlementAllocations
                    .AsNoTracking()
                    .Where(a => a.IsActive && versionIds.Contains(a.EntitlementId))
                    .Select(a => a.EntitlementId)
                    .Distinct()
                    .ToListAsync();

                var versionToMaster = versionRows.ToDictionary(v => v.Id, v => v.MasterEntitlementId);
                foreach (var vid in allocatedVersionIds)
                {
                    if (versionToMaster.TryGetValue(vid, out var masterId))
                        mastersWithAllocation.Add(masterId);
                }
            }

            return kindergartens.Select(k =>
            {
                byInstitution.TryGetValue(k.InstitutionId, out var entitlement);
                return new SecondHelpKindergartenStatusDto
                {
                    InstitutionId = k.InstitutionId,
                    InstitutionName = k.Name,
                    Symbol = k.Symbol,
                    HasEntitlement = entitlement != null,
                    EntitlementId = entitlement?.Id,
                    HasActiveAllocation = entitlement != null
                                          && mastersWithAllocation.Contains(entitlement.MasterEntitlementId)
                };
            }).ToList();
        }

        /// <summary>
        /// Creates second_help entitlements for added kindergartens and cancels removed ones.
        /// </summary>
        public async Task<ApplySecondHelpEntitlementsResultDto> ApplySecondHelpAsync(
            int entityId,
            int? userId,
            ApplySecondHelpEntitlementsRequest request)
        {
            await using var shareBatch = BeginShareMatchBatch();

            if (request.YearId <= 0)
                throw new InvalidOperationException("שנה לא תקינה");

            var year = await LoadHebrewYearAsync(request.YearId);
            var type = await LoadSecondHelpTypeAsync();

            if (type.PositionHours is null or <= 0)
                throw new InvalidOperationException(
                    "לא הוגדרו שעות משרה לסוג סייעת שנייה — עדכן את סוג הסייעת בהגדרות מערכת");

            var hoursUnit = string.Equals(type.PositionType, HoursUnits.Monthly, StringComparison.OrdinalIgnoreCase)
                ? HoursUnits.Monthly
                : string.Equals(type.PositionType, HoursUnits.Daily, StringComparison.OrdinalIgnoreCase)
                    ? HoursUnits.Daily
                    : HoursUnits.Weekly;

            var result = new ApplySecondHelpEntitlementsResultDto();
            var addIds = (request.AddInstitutionIds ?? new List<int>()).Distinct().ToList();
            var cancelIds = (request.CancelEntitlementIds ?? new List<int>()).Distinct().ToList();

            var existing = await _context.Entitlements
                .AsNoTracking()
                .Where(e => e.HebrewYearId == request.YearId
                            && e.AssistantTypeId == type.Id
                            && e.IsLastVersion
                            && !e.IsCancelled
                            && e.InstitutionId != null)
                .ToListAsync();
            var entitledInstitutionIds = existing
                .Select(e => e.InstitutionId!.Value)
                .ToHashSet();
            var entitlementById = existing.ToDictionary(e => e.Id);

            foreach (var institutionId in addIds)
            {
                if (entitledInstitutionIds.Contains(institutionId))
                {
                    result.SkippedCount++;
                    continue;
                }

                try
                {
                    var institution = await _context.InstitutionYearSettings
                        .AsNoTracking()
                        .FirstOrDefaultAsync(s => s.HebrewYearId == request.YearId
                                                  && s.InstitutionId == institutionId)
                        ?? throw new InvalidOperationException("גן לא נמצא ברשימת השנה");

                    if (!string.Equals(institution.InstitutionType, InstitutionTypes.Kindergarten,
                            StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("ניתן להוסיף זכאות סייעת שנייה לגני ילדים בלבד");

                    await CreateEntitlementAsync(entityId, userId, new CreateEntitlementRequest
                    {
                        HebrewYearId = request.YearId,
                        AssistantTypeId = type.Id,
                        StartDate = year.StartDate,
                        EndDate = year.EndDate,
                        Hours = type.PositionHours.Value,
                        HoursUnit = hoursUnit,
                        MinistryParticipationPct = 100m,
                        InstitutionId = institutionId
                    });

                    entitledInstitutionIds.Add(institutionId);
                    result.AddedCount++;
                }
                catch (Exception ex)
                {
                    result.Errors.Add($"הוספה ({institutionId}): {ex.Message}");
                }
            }

            foreach (var entitlementId in cancelIds)
            {
                if (!entitlementById.TryGetValue(entitlementId, out var entitlement)
                    || entitlement.AssistantTypeId != type.Id
                    || entitlement.HebrewYearId != request.YearId)
                {
                    result.SkippedCount++;
                    continue;
                }

                try
                {
                    await DeactivateEntitlementAsync(userId, entitlementId);
                    result.CancelledCount++;
                }
                catch (Exception ex)
                {
                    result.Errors.Add($"ביטול ({entitlementId}): {ex.Message}");
                }
            }

            return result;
        }

        public async Task<List<KindergardenHelpKindergartenStatusDto>> GetKindergardenHelpStatusAsync(
            int entityId, int yearId)
        {
            _ = await LoadHebrewYearAsync(yearId, requireActive: false);
            var type = await LoadKindergardenHelpTypeAsync();

            var kindergartens = await _context.InstitutionYearSettings
                .AsNoTracking()
                .Where(s => s.HebrewYearId == yearId
                            && s.InstitutionType == InstitutionTypes.Kindergarten)
                .OrderBy(s => s.Name)
                .ToListAsync();

            var entitlements = await _context.Entitlements
                .AsNoTracking()
                .Where(e => e.HebrewYearId == yearId
                            && e.AssistantTypeId == type.Id
                            && e.IsLastVersion
                            && !e.IsCancelled
                            && e.InstitutionId != null)
                .ToListAsync();

            var byInstitution = entitlements
                .GroupBy(e => e.InstitutionId!.Value)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(e => e.Id).First());

            var mastersWithAllocation = await BuildMastersWithAllocationAsync(
                entitlements.Select(e => e.MasterEntitlementId).Distinct().ToList());

            return kindergartens.Select(k =>
            {
                byInstitution.TryGetValue(k.InstitutionId, out var entitlement);
                return new KindergardenHelpKindergartenStatusDto
                {
                    InstitutionId = k.InstitutionId,
                    InstitutionName = k.Name,
                    Symbol = k.Symbol,
                    HasEntitlement = entitlement != null,
                    PositionPercentage = entitlement?.PositionPercentage,
                    EntitlementId = entitlement?.Id,
                    HasActiveAllocation = entitlement != null
                                          && mastersWithAllocation.Contains(entitlement.MasterEntitlementId)
                };
            }).ToList();
        }

        public async Task<ApplyKindergardenHelpEntitlementsResultDto> ApplyKindergardenHelpAsync(
            int entityId,
            int? userId,
            ApplyKindergardenHelpEntitlementsRequest request)
        {
            await using var shareBatch = BeginShareMatchBatch();

            if (request.YearId <= 0)
                throw new InvalidOperationException("שנה לא תקינה");

            var year = await LoadHebrewYearAsync(request.YearId);
            var type = await LoadKindergardenHelpTypeAsync();
            var ministryPct = ResolveMinistryParticipationFromType(type);

            var result = new ApplyKindergardenHelpEntitlementsResultDto();
            var addIds = (request.AddInstitutionIds ?? new List<int>()).Distinct().ToList();
            var cancelIds = (request.CancelEntitlementIds ?? new List<int>()).Distinct().ToList();

            var existing = await _context.Entitlements
                .AsNoTracking()
                .Where(e => e.HebrewYearId == request.YearId
                            && e.AssistantTypeId == type.Id
                            && e.IsLastVersion
                            && !e.IsCancelled
                            && e.InstitutionId != null)
                .ToListAsync();
            var entitledInstitutionIds = existing
                .Select(e => e.InstitutionId!.Value)
                .ToHashSet();
            var entitlementById = existing.ToDictionary(e => e.Id);

            foreach (var institutionId in addIds)
            {
                if (entitledInstitutionIds.Contains(institutionId))
                {
                    result.SkippedCount++;
                    continue;
                }

                try
                {
                    var institution = await _context.InstitutionYearSettings
                        .AsNoTracking()
                        .FirstOrDefaultAsync(s => s.HebrewYearId == request.YearId
                                                  && s.InstitutionId == institutionId)
                        ?? throw new InvalidOperationException("גן לא נמצא ברשימת השנה");

                    if (!string.Equals(institution.InstitutionType, InstitutionTypes.Kindergarten,
                            StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("ניתן להוסיף זכאות עזר גן לגני ילדים בלבד");

                    await CreateEntitlementAsync(entityId, userId, new CreateEntitlementRequest
                    {
                        HebrewYearId = request.YearId,
                        AssistantTypeId = type.Id,
                        StartDate = year.StartDate,
                        EndDate = year.EndDate,
                        Hours = 0m,
                        HoursUnit = HoursUnits.Weekly,
                        MinistryParticipationPct = ministryPct,
                        InstitutionId = institutionId
                    });

                    entitledInstitutionIds.Add(institutionId);
                    result.AddedCount++;
                }
                catch (Exception ex)
                {
                    result.Errors.Add($"הוספה ({institutionId}): {ex.Message}");
                }
            }

            foreach (var entitlementId in cancelIds)
            {
                if (!entitlementById.TryGetValue(entitlementId, out var entitlement)
                    || entitlement.AssistantTypeId != type.Id
                    || entitlement.HebrewYearId != request.YearId)
                {
                    result.SkippedCount++;
                    continue;
                }

                try
                {
                    await DeactivateEntitlementAsync(userId, entitlementId);
                    result.CancelledCount++;
                }
                catch (Exception ex)
                {
                    result.Errors.Add($"ביטול ({entitlementId}): {ex.Message}");
                }
            }

            return result;
        }

        public async Task<KindergardenTeacherStatusDto> GetKindergardenTeacherStatusAsync(int entityId, int yearId)
        {
            _ = await LoadHebrewYearAsync(yearId, requireActive: false);
            var type = await LoadKindergardenTeacherTypeAsync();

            var kindergartenIds = await _context.InstitutionYearSettings
                .AsNoTracking()
                .Where(s => s.HebrewYearId == yearId
                            && s.InstitutionType == InstitutionTypes.Kindergarten)
                .Select(s => s.InstitutionId)
                .ToListAsync();

            var entitledInstitutionIds = await _context.Entitlements
                .AsNoTracking()
                .Where(e => e.HebrewYearId == yearId
                            && e.AssistantTypeId == type.Id
                            && e.IsLastVersion
                            && !e.IsCancelled
                            && e.InstitutionId != null)
                .Select(e => e.InstitutionId!.Value)
                .Distinct()
                .ToListAsync();

            var kindergartenSet = kindergartenIds.ToHashSet();
            var entitledSet = entitledInstitutionIds.ToHashSet();
            var missing = kindergartenSet.Except(entitledSet).Count();
            var extra = entitledSet.Except(kindergartenSet).Count();

            return new KindergardenTeacherStatusDto
            {
                KindergartenCount = kindergartenSet.Count,
                EntitlementCount = entitledSet.Count,
                MissingCount = missing,
                ExtraCount = extra,
                HasDiscrepancy = missing > 0 || extra > 0
            };
        }

        public async Task<SyncKindergardenTeacherEntitlementsResultDto> SyncKindergardenTeacherAsync(
            int entityId,
            int? userId,
            SyncKindergardenTeacherEntitlementsRequest request)
        {
            await using var shareBatch = BeginShareMatchBatch();

            if (request.YearId <= 0)
                throw new InvalidOperationException("שנה לא תקינה");

            var year = await LoadHebrewYearAsync(request.YearId);
            var type = await LoadKindergardenTeacherTypeAsync();
            var ministryPct = ResolveMinistryParticipationFromType(type);
            var hours = DeriveHoursFromPositionPercentage(type, 100m);

            var result = new SyncKindergardenTeacherEntitlementsResultDto();

            var kindergartenIds = await _context.InstitutionYearSettings
                .AsNoTracking()
                .Where(s => s.HebrewYearId == request.YearId
                            && s.InstitutionType == InstitutionTypes.Kindergarten)
                .Select(s => s.InstitutionId)
                .ToListAsync();
            var kindergartenSet = kindergartenIds.ToHashSet();

            var existing = await _context.Entitlements
                .AsNoTracking()
                .Where(e => e.HebrewYearId == request.YearId
                            && e.AssistantTypeId == type.Id
                            && e.IsLastVersion
                            && !e.IsCancelled
                            && e.InstitutionId != null)
                .ToListAsync();
            var entitledByInstitution = existing
                .GroupBy(e => e.InstitutionId!.Value)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(e => e.Id).First());

            foreach (var institutionId in kindergartenSet)
            {
                if (entitledByInstitution.ContainsKey(institutionId))
                {
                    result.SkippedCount++;
                    continue;
                }

                try
                {
                    await CreateEntitlementAsync(entityId, userId, new CreateEntitlementRequest
                    {
                        HebrewYearId = request.YearId,
                        AssistantTypeId = type.Id,
                        StartDate = year.StartDate,
                        EndDate = year.EndDate,
                        PositionPercentage = 100m,
                        Hours = hours,
                        HoursUnit = HoursUnits.Weekly,
                        MinistryParticipationPct = ministryPct,
                        InstitutionId = institutionId
                    });
                    result.AddedCount++;
                }
                catch (Exception ex)
                {
                    result.Errors.Add($"הוספה ({institutionId}): {ex.Message}");
                }
            }

            foreach (var entitlement in existing)
            {
                if (kindergartenSet.Contains(entitlement.InstitutionId!.Value))
                    continue;

                try
                {
                    await DeactivateEntitlementAsync(userId, entitlement.Id);
                    result.CancelledCount++;
                }
                catch (Exception ex)
                {
                    result.Errors.Add($"ביטול ({entitlement.Id}): {ex.Message}");
                }
            }

            return result;
        }

        private async Task<HashSet<int>> BuildMastersWithAllocationAsync(List<int> masterIds)
        {
            if (masterIds.Count == 0)
                return new HashSet<int>();

            var versionRows = await _context.Entitlements
                .AsNoTracking()
                .Where(e => masterIds.Contains(e.MasterEntitlementId))
                .Select(e => new { e.Id, e.MasterEntitlementId })
                .ToListAsync();

            var versionIds = versionRows.Select(v => v.Id).ToList();
            if (versionIds.Count == 0)
                return new HashSet<int>();

            var allocatedVersionIds = await _context.EntitlementAllocations
                .AsNoTracking()
                .Where(a => a.IsActive && versionIds.Contains(a.EntitlementId))
                .Select(a => a.EntitlementId)
                .Distinct()
                .ToListAsync();

            var versionToMaster = versionRows.ToDictionary(v => v.Id, v => v.MasterEntitlementId);
            var masters = new HashSet<int>();
            foreach (var vid in allocatedVersionIds)
            {
                if (versionToMaster.TryGetValue(vid, out var masterId))
                    masters.Add(masterId);
            }
            return masters;
        }

        private async Task<AssistantType> LoadKindergardenHelpTypeAsync()
        {
            var type = await _sharedContext.AssistantTypes
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Name == "kindergarden_help" && t.IsActive)
                ?? throw new InvalidOperationException("סוג סייעת kindergarden_help לא נמצא או אינו פעיל");
            return type;
        }

        private async Task<AssistantType> LoadKindergardenTeacherTypeAsync()
        {
            var type = await _sharedContext.AssistantTypes
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Name == "kindergarden_teacher" && t.IsActive)
                ?? throw new InvalidOperationException("סוג סייעת kindergarden_teacher לא נמצא או אינו פעיל");
            return type;
        }

        private async Task<AssistantType> LoadSecondHelpTypeAsync()
        {
            var type = await _sharedContext.AssistantTypes
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Name == "second_help" && t.IsActive);

            if (type == null)
                throw new InvalidOperationException("סוג סייעת שנייה לא נמצא או אינו פעיל");

            return type;
        }

        /// <summary>
        /// Upload-driven version update — may change hours/classification/participation
        /// (fields immutable in the manual edit UI).
        /// </summary>
        public async Task ApplyUploadVersionAsync(
            int? userId,
            int entitlementId,
            decimal hours,
            string hoursUnit,
            decimal ministryParticipationPct,
            int? classClassificationId,
            int? institutionId = null,
            EntitlementUploadValidity? uploadValidity = null)
        {
            ValidateHoursUnit(hoursUnit);

            if (hours <= 0)
                throw new InvalidOperationException("מספר שעות חייב להיות גדול מאפס");

            if (ministryParticipationPct < 0 || ministryParticipationPct > 100)
                throw new InvalidOperationException("אחוז השתתפות משרד החינוך חייב להיות בין 0 ל-100");

            var entitlement = await _context.Entitlements.FirstOrDefaultAsync(e => e.Id == entitlementId)
                ?? throw new InvalidOperationException("זכאות לא נמצאה");

            if (!entitlement.IsLastVersion)
                throw new InvalidOperationException("ניתן לערוך רק את הגרסה האחרונה של הזכאות");

            if (entitlement.IsCancelled)
                throw new InvalidOperationException("לא ניתן לערוך זכאות שבוטלה");

            if (entitlement.MasterEntitlementId <= 0)
                entitlement.MasterEntitlementId = entitlement.Id;

            if (institutionId.HasValue)
                await ValidateInstitutionInYearAsync(entitlement.HebrewYearId, institutionId.Value);

            await ValidateClassClassificationAsync(classClassificationId);

            await CreateNewEntitlementVersionAsync(entitlement, userId, newVersion =>
            {
                newVersion.Hours = hours;
                newVersion.HoursUnit = hoursUnit;
                newVersion.MinistryParticipationPct = ministryParticipationPct;
                newVersion.ClassClassificationId = classClassificationId;
                if (uploadValidity != null)
                {
                    newVersion.InstitutionId = institutionId;
                    ApplyUploadValidity(newVersion, uploadValidity);
                }
            });
        }

        /// <summary>
        /// Personal upload-driven version update — may change hours/institution/dates/names/participation
        /// (fields immutable or restricted in the manual edit UI).
        /// </summary>
        public async Task ApplyPersonalUploadVersionAsync(
            int? userId,
            int entitlementId,
            int? institutionId,
            decimal hours,
            string hoursUnit,
            decimal ministryParticipationPct,
            DateOnly startDate,
            DateOnly endDate,
            string pupilFirstName,
            string pupilLastName,
            DateOnly? approvalDate = null,
            EntitlementUploadValidity? uploadValidity = null)
        {
            ValidateHoursUnit(hoursUnit);

            if (hours <= 0)
                throw new InvalidOperationException("מספר שעות חייב להיות גדול מאפס");

            if (ministryParticipationPct < 0 || ministryParticipationPct > 100)
                throw new InvalidOperationException("אחוז השתתפות משרד החינוך חייב להיות בין 0 ל-100");

            var entitlement = await _context.Entitlements.FirstOrDefaultAsync(e => e.Id == entitlementId)
                ?? throw new InvalidOperationException("זכאות לא נמצאה");

            if (!entitlement.IsLastVersion)
                throw new InvalidOperationException("ניתן לערוך רק את הגרסה האחרונה של הזכאות");

            if (entitlement.IsCancelled)
                throw new InvalidOperationException("לא ניתן לערוך זכאות שבוטלה");

            if (entitlement.MasterEntitlementId <= 0)
                entitlement.MasterEntitlementId = entitlement.Id;

            var assistantType = await LoadAssistantTypeAsync(entitlement.AssistantTypeId, requireActive: false);
            if (!IsPersonalLevel(assistantType.Level))
                throw new InvalidOperationException("גרסת העלאה אישית מותרת רק לזכאות אישית");

            var year = await LoadHebrewYearAsync(entitlement.HebrewYearId, requireActive: false);
            ValidateDates(startDate, endDate, year);

            if (institutionId.HasValue)
                await ValidateInstitutionInYearAsync(entitlement.HebrewYearId, institutionId.Value);

            var firstName = NormalizeRequiredText(pupilFirstName, "שם פרטי תלמיד");
            var lastName = NormalizeRequiredText(pupilLastName, "שם משפחה תלמיד");

            await ValidateNoOverlapAsync(
                excludeMasterId: entitlement.MasterEntitlementId,
                assistantType,
                startDate,
                endDate,
                institutionId,
                entitlement.ClassName,
                entitlement.PupilIdNumber);

            await CreateNewEntitlementVersionAsync(entitlement, userId, newVersion =>
            {
                newVersion.InstitutionId = institutionId;
                newVersion.Hours = hours;
                newVersion.HoursUnit = hoursUnit;
                newVersion.MinistryParticipationPct = ministryParticipationPct;
                newVersion.StartDate = startDate;
                newVersion.EndDate = endDate;
                newVersion.ApprovalDate = approvalDate;
                newVersion.PupilFirstName = firstName;
                newVersion.PupilLastName = lastName;
                if (uploadValidity != null)
                    ApplyUploadValidity(newVersion, uploadValidity);
            });
        }

        /// <summary>
        /// School-help PDF/approvals upload version — may change hours/institution/dates/participation
        /// (no pupil fields).
        /// </summary>
        public async Task ApplySchoolHelpUploadVersionAsync(
            int? userId,
            int entitlementId,
            int? institutionId,
            decimal hours,
            string hoursUnit,
            decimal ministryParticipationPct,
            DateOnly startDate,
            DateOnly endDate,
            DateOnly? approvalDate = null,
            EntitlementUploadValidity? uploadValidity = null)
        {
            ValidateHoursUnit(hoursUnit);

            if (hours <= 0)
                throw new InvalidOperationException("מספר שעות חייב להיות גדול מאפס");

            if (ministryParticipationPct < 0 || ministryParticipationPct > 100)
                throw new InvalidOperationException("אחוז השתתפות משרד החינוך חייב להיות בין 0 ל-100");

            var entitlement = await _context.Entitlements.FirstOrDefaultAsync(e => e.Id == entitlementId)
                ?? throw new InvalidOperationException("זכאות לא נמצאה");

            if (!entitlement.IsLastVersion)
                throw new InvalidOperationException("ניתן לערוך רק את הגרסה האחרונה של הזכאות");

            if (entitlement.IsCancelled)
                throw new InvalidOperationException("לא ניתן לערוך זכאות שבוטלה");

            if (entitlement.MasterEntitlementId <= 0)
                entitlement.MasterEntitlementId = entitlement.Id;

            var assistantType = await LoadAssistantTypeAsync(entitlement.AssistantTypeId, requireActive: false);
            if (!string.Equals(assistantType.Name, "school_help", StringComparison.Ordinal))
                throw new InvalidOperationException("גרסת העלאת תגבור מוסדי מותרת רק לזכאות school_help");

            var year = await LoadHebrewYearAsync(entitlement.HebrewYearId, requireActive: false);
            ValidateDates(startDate, endDate, year);

            if (institutionId.HasValue)
                await ValidateInstitutionInYearAsync(entitlement.HebrewYearId, institutionId.Value);

            await ValidateNoOverlapAsync(
                excludeMasterId: entitlement.MasterEntitlementId,
                assistantType,
                startDate,
                endDate,
                institutionId,
                className: null,
                pupilIdNumber: null);

            await CreateNewEntitlementVersionAsync(entitlement, userId, newVersion =>
            {
                newVersion.InstitutionId = institutionId;
                newVersion.Hours = hours;
                newVersion.HoursUnit = hoursUnit;
                newVersion.MinistryParticipationPct = ministryParticipationPct;
                newVersion.StartDate = startDate;
                newVersion.EndDate = endDate;
                newVersion.ApprovalDate = approvalDate;
                newVersion.PupilIdNumber = null;
                newVersion.PupilFirstName = null;
                newVersion.PupilLastName = null;
                newVersion.ClassName = null;
                if (uploadValidity != null)
                    ApplyUploadValidity(newVersion, uploadValidity);
            });
        }

        public async Task ResolveValidityAsync(int? userId, int id, ResolveEntitlementValidityRequest request)
        {
            var reason = request.Reason?.Trim();
            if (string.IsNullOrWhiteSpace(reason))
                throw new InvalidOperationException("יש להזין סיבת אישור");

            var entitlement = await _context.Entitlements.FirstOrDefaultAsync(e => e.Id == id)
                ?? throw new InvalidOperationException("זכאות לא נמצאה");

            if (!entitlement.IsLastVersion)
                throw new InvalidOperationException("ניתן לטפל רק בגרסה האחרונה של הזכאות");

            if (entitlement.IsCancelled)
                throw new InvalidOperationException("לא ניתן לטפל בזכאות שבוטלה");

            if (entitlement.IsValid)
                throw new InvalidOperationException("הזכאות כבר תקינה");

            if (entitlement.MasterEntitlementId <= 0)
                entitlement.MasterEntitlementId = entitlement.Id;

            var remaining = EntitlementInvalidReasons.Split(entitlement.InvalidReasons);
            var assistantType = await LoadAssistantTypeAsync(entitlement.AssistantTypeId, requireActive: false);
            bool isPersonal = IsPersonalLevel(assistantType.Level);

            string? pupilIdNumber = entitlement.PupilIdNumber;
            int? institutionId = entitlement.InstitutionId;

            if (remaining.Contains(EntitlementInvalidReasons.InvalidPupilId))
            {
                var candidate = !string.IsNullOrWhiteSpace(request.PupilIdNumber)
                    ? request.PupilIdNumber
                    : entitlement.PupilIdNumber;
                var (normalized, hardError, isInvalid) = EvaluatePupilId(candidate);
                if (hardError != null)
                    throw new InvalidOperationException(hardError);

                if (!isInvalid)
                {
                    pupilIdNumber = normalized;
                    remaining.Remove(EntitlementInvalidReasons.InvalidPupilId);
                }
                else if (request.ApproveInvalidPupilId && normalized?.Length == 9)
                {
                    pupilIdNumber = normalized;
                    remaining.Remove(EntitlementInvalidReasons.InvalidPupilId);
                }
                else
                    throw new InvalidOperationException("תעודת זהות עדיין אינה תקינה — תקנו אותה או אשרו עם 9 ספרות");
            }

            if (remaining.Contains(EntitlementInvalidReasons.InvalidSupportCode))
            {
                if (!request.ApproveSupportCode)
                    throw new InvalidOperationException("יש לאשר את קוד תומכת החינוך");
                remaining.Remove(EntitlementInvalidReasons.InvalidSupportCode);
            }

            if (remaining.Contains(EntitlementInvalidReasons.MissingInstitution))
            {
                if (request.CreateExternalInstitution)
                {
                    var externalName = !string.IsNullOrWhiteSpace(request.ExternalInstitutionName)
                        ? request.ExternalInstitutionName.Trim()
                        : entitlement.SourceInstitutionName?.Trim();
                    if (string.IsNullOrWhiteSpace(externalName))
                        throw new InvalidOperationException("יש להזין שם מוסד");

                    var externalSymbol = !string.IsNullOrWhiteSpace(request.ExternalInstitutionSymbol)
                        ? request.ExternalInstitutionSymbol.Trim()
                        : entitlement.SourceInstitutionSymbol;

                    institutionId = await _orgUnitService.CreateOrgUnitAsync(
                        entitlement.EntityId,
                        userId,
                        entitlement.HebrewYearId,
                        new CreateOrgUnitRequest
                        {
                            Name = externalName,
                            Symbol = externalSymbol,
                            OrgUnitType = string.IsNullOrWhiteSpace(request.ExternalOrgUnitType)
                                ? InstitutionTypes.School
                                : request.ExternalOrgUnitType,
                            SchoolLevel = request.ExternalSchoolLevel,
                            IsSpecialEducation = request.ExternalIsSpecialEducation,
                            IsExternal = true,
                            LocalityName = request.ExternalLocalityName
                        });
                }
                else
                {
                    if (!request.InstitutionId.HasValue || request.InstitutionId.Value <= 0)
                        throw new InvalidOperationException("יש לבחור מוסד או לרשום מוסד מחוץ לרשות");

                    await ValidateInstitutionInYearAsync(entitlement.HebrewYearId, request.InstitutionId.Value);
                    institutionId = request.InstitutionId.Value;
                }

                if (!isPersonal)
                {
                    var conflict = await _context.Entitlements.AsNoTracking()
                        .Where(e => e.IsLastVersion
                                    && !e.IsCancelled
                                    && e.MasterEntitlementId != entitlement.MasterEntitlementId
                                    && e.HebrewYearId == entitlement.HebrewYearId
                                    && e.AssistantTypeId == entitlement.AssistantTypeId
                                    && e.InstitutionId == institutionId
                                    && e.ClassName == entitlement.ClassName)
                        .AnyAsync();
                    if (conflict)
                        throw new InvalidOperationException(
                            "קיימת כבר זכאות לאותו מוסד וסוג (וכיתה) — יש לבטל אחת מהן לפני הקישור");
                }

                remaining.Remove(EntitlementInvalidReasons.MissingInstitution);
            }

            await ValidateNoOverlapAsync(
                excludeMasterId: entitlement.MasterEntitlementId,
                assistantType,
                entitlement.StartDate,
                entitlement.EndDate,
                institutionId,
                entitlement.ClassName,
                pupilIdNumber);

            var now = DateTime.UtcNow;
            await CreateNewEntitlementVersionAsync(entitlement, userId, newVersion =>
            {
                newVersion.PupilIdNumber = pupilIdNumber;
                newVersion.InstitutionId = institutionId;
                newVersion.InvalidReasons = EntitlementInvalidReasons.Join(remaining);
                newVersion.IsValid = remaining.Count == 0;
                newVersion.ValidityResolvedAt = now;
                newVersion.ValidityResolvedUser = userId;
                newVersion.ValidityResolvedReason = reason;
            });
        }

        // ─── private helpers ──────────────────────────────────────────────────────

        private async Task<Entitlement> CreateNewEntitlementVersionAsync(
            Entitlement existing,
            int? userId,
            Action<Entitlement> applyUpdates)
        {
            var now = DateTime.UtcNow;

            existing.IsLastVersion = false;
            existing.UpdateUser = userId;
            existing.UpdatedAt = now;

            var newVersion = new Entitlement
            {
                EntityId                 = existing.EntityId,
                HebrewYearId             = existing.HebrewYearId,
                AssistantTypeId          = existing.AssistantTypeId,
                StartDate                = existing.StartDate,
                EndDate                  = existing.EndDate,
                ApprovalDate             = existing.ApprovalDate,
                Hours                    = existing.Hours,
                HoursUnit                = existing.HoursUnit,
                PositionPercentage       = existing.PositionPercentage,
                MinistryParticipationPct = existing.MinistryParticipationPct,
                InstitutionId            = existing.InstitutionId,
                ClassName                = existing.ClassName,
                ClassClassificationId    = existing.ClassClassificationId,
                PupilIdNumber            = existing.PupilIdNumber,
                PupilFirstName           = existing.PupilFirstName,
                PupilLastName            = existing.PupilLastName,
                IsValid                  = existing.IsValid,
                InvalidReasons           = existing.InvalidReasons,
                SourceInstitutionSymbol  = existing.SourceInstitutionSymbol,
                SourceInstitutionName    = existing.SourceInstitutionName,
                SourceCouncilName        = existing.SourceCouncilName,
                SourceSupportCode        = existing.SourceSupportCode,
                ValidityResolvedAt       = existing.ValidityResolvedAt,
                ValidityResolvedUser     = existing.ValidityResolvedUser,
                ValidityResolvedReason   = existing.ValidityResolvedReason,
                MasterEntitlementId      = existing.MasterEntitlementId,
                Version                  = existing.Version + 1,
                IsLastVersion            = true,
                IsCancelled              = false,
                IsActive                 = true,
                UserId                   = userId,
                UpdateUser               = userId,
                CreatedAt                = now,
                UpdatedAt                = now
            };

            applyUpdates(newVersion);
            if (!newVersion.IsCancelled)
            {
                var versionType = await LoadAssistantTypeAsync(newVersion.AssistantTypeId, requireActive: false);
                if (IsKindergardenHelp(versionType.Name))
                {
                    if (newVersion.InstitutionId is not int institutionId)
                        throw new InvalidOperationException("יש לבחור גן לזכאות עזר גן");

                    var sized = await ResolveKindergardenHelpSizeAsync(
                        newVersion.EntityId, newVersion.HebrewYearId, institutionId);
                    newVersion.Hours = sized.Hours;
                    newVersion.HoursUnit = HoursUnits.Weekly;
                    newVersion.PositionPercentage = sized.Fte;
                }
                else
                {
                    newVersion.PositionPercentage = await ComputePositionRatioAsync(
                        newVersion.HebrewYearId, newVersion.Hours);
                }
            }

            // Keep is_active in sync with cancelled for legacy UI filters
            if (newVersion.IsCancelled)
                newVersion.IsActive = false;

            _context.Entitlements.Add(newVersion);
            await _context.SaveChangesAsync();

            await TryMatchMucarimForEntitlementAsync(newVersion.EntityId, userId, newVersion);
            if ((existing.IsValid && !existing.IsCancelled) || (newVersion.IsValid && !newVersion.IsCancelled))
                await _shareMatchService.OnEntitlementChangedAsync(newVersion, userId);

            _logger.LogInformation(
                "Created entitlement version {Version} (id={Id}) for master {MasterId}",
                newVersion.Version, newVersion.Id, newVersion.MasterEntitlementId);

            return newVersion;
        }

        /// <summary>Defers MUTAVIM/GY share refreshes until the scope is disposed.</summary>
        public IAsyncDisposable BeginShareMatchBatch() => _shareMatchService.BeginBatch();

        private async Task TryMatchMucarimForEntitlementAsync(
            int entityId,
            int? userId,
            Entitlement entitlement)
        {
            if (!entitlement.IsLastVersion
                || entitlement.IsCancelled
                || !entitlement.IsValid
                || entitlement.InstitutionId == null)
                return;

            try
            {
                await _mucarimMatchService.MatchEntitlementAsync(entityId, entitlement.Id, userId);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "MUCARIM entitlement matching failed after entitlement {EntitlementId} save (best-effort)",
                    entitlement.Id);
            }
        }

        private async Task ValidateNoOverlapAsync(
            int? excludeMasterId,
            AssistantType assistantType,
            DateOnly startDate,
            DateOnly endDate,
            int? institutionId,
            string? className,
            string? pupilIdNumber)
        {
            var candidates = await _context.Entitlements
                .AsNoTracking()
                .Where(e => e.IsLastVersion && !e.IsCancelled)
                .Where(e => excludeMasterId == null || e.MasterEntitlementId != excludeMasterId.Value)
                .Where(e => e.StartDate <= endDate && startDate <= e.EndDate)
                .ToListAsync();

            if (candidates.Count == 0)
                return;

            if (IsPersonalLevel(assistantType.Level))
            {
                if (!string.IsNullOrEmpty(pupilIdNumber) &&
                    candidates.Any(e => e.PupilIdNumber == pupilIdNumber))
                {
                    throw new InvalidOperationException(
                        "קיימת כבר זכאות אישית פעילה לאותו תלמיד בטווח תאריכים חופף");
                }
                return;
            }

            var candidateTypeIds = candidates.Select(c => c.AssistantTypeId).Distinct().ToList();
            var typeNames = await _sharedContext.AssistantTypes
                .AsNoTracking()
                .Where(at => candidateTypeIds.Contains(at.Id))
                .ToDictionaryAsync(at => at.Id, at => at.Name);

            if (IsClassHelp(assistantType.Name))
            {
                var conflict = candidates.Any(e =>
                    e.InstitutionId == institutionId &&
                    string.Equals(e.ClassName, className, StringComparison.Ordinal) &&
                    typeNames.TryGetValue(e.AssistantTypeId, out var name) &&
                    IsClassHelp(name));

                if (conflict)
                    throw new InvalidOperationException(
                        "קיימת כבר זכאות סייעת כיתתית פעילה לאותה כיתה באותו מוסד בטווח תאריכים חופף");
                return;
            }

            if (IsSchoolHelp(assistantType.Name))
            {
                var conflict = candidates.Any(e =>
                    e.InstitutionId == institutionId &&
                    typeNames.TryGetValue(e.AssistantTypeId, out var name) &&
                    IsSchoolHelp(name));

                if (conflict)
                    throw new InvalidOperationException(
                        "קיימת כבר זכאות סייעת מוסדית פעילה לאותו מוסד בטווח תאריכים חופף");
                return;
            }

            if (IsSecondHelp(assistantType.Name))
            {
                var conflict = candidates.Any(e =>
                    e.InstitutionId == institutionId &&
                    typeNames.TryGetValue(e.AssistantTypeId, out var name) &&
                    IsSecondHelp(name));

                if (conflict)
                    throw new InvalidOperationException(
                        "קיימת כבר זכאות סייעת שנייה פעילה לאותו גן בטווח תאריכים חופף");
                return;
            }

            if (IsKindergardenHelp(assistantType.Name))
            {
                var conflict = candidates.Any(e =>
                    e.InstitutionId == institutionId &&
                    typeNames.TryGetValue(e.AssistantTypeId, out var name) &&
                    IsKindergardenHelp(name));

                if (conflict)
                    throw new InvalidOperationException(
                        "קיימת כבר זכאות עזר גן פעילה לאותו גן בטווח תאריכים חופף");
                return;
            }

            if (IsKindergardenTeacher(assistantType.Name))
            {
                var conflict = candidates.Any(e =>
                    e.InstitutionId == institutionId &&
                    typeNames.TryGetValue(e.AssistantTypeId, out var name) &&
                    IsKindergardenTeacher(name));

                if (conflict)
                    throw new InvalidOperationException(
                        "קיימת כבר זכאות גננת פעילה לאותו גן בטווח תאריכים חופף");
            }
        }

        private async Task<Dictionary<int, decimal>> BuildAllocatedHoursByMasterAsync(List<Entitlement> items)
        {
            if (items.Count == 0)
                return new Dictionary<int, decimal>();

            var masterIds = items.Select(i => i.MasterEntitlementId).Distinct().ToList();
            var versions = await _context.Entitlements
                .AsNoTracking()
                .Where(e => masterIds.Contains(e.MasterEntitlementId))
                .Select(e => new { e.Id, e.MasterEntitlementId })
                .ToListAsync();

            var versionIds = versions.Select(v => v.Id).ToList();
            var hoursByVersion = versionIds.Count == 0
                ? new Dictionary<int, decimal>()
                : await _context.EntitlementAllocations
                    .AsNoTracking()
                    .Where(a => a.IsActive && versionIds.Contains(a.EntitlementId))
                    .GroupBy(a => a.EntitlementId)
                    .Select(g => new { EntitlementId = g.Key, TotalHours = g.Sum(a => a.Hours) })
                    .ToDictionaryAsync(x => x.EntitlementId, x => x.TotalHours);

            var hoursByMaster = versions
                .GroupBy(v => v.MasterEntitlementId)
                .ToDictionary(
                    g => g.Key,
                    g => g.Sum(v => hoursByVersion.TryGetValue(v.Id, out var h) ? h : 0m));

            // Map to each item id using its master (so list/detail keyed by row id works)
            return items.ToDictionary(
                i => i.Id,
                i => hoursByMaster.TryGetValue(i.MasterEntitlementId, out var h) ? h : 0m);
        }

        private async Task<List<int>> GetVersionIdsForMasterAsync(int masterEntitlementId)
        {
            return await _context.Entitlements
                .AsNoTracking()
                .Where(e => e.MasterEntitlementId == masterEntitlementId)
                .Select(e => e.Id)
                .ToListAsync();
        }

        private async Task<List<EntitlementListItemDto>> MapListAsync(
            List<Entitlement> items,
            Dictionary<int, decimal>? allocatedHoursMap = null)
        {
            if (items.Count == 0)
                return new List<EntitlementListItemDto>();

            var assistantTypeIds = items.Select(i => i.AssistantTypeId).Distinct().ToList();
            var institutionIds = items.Where(i => i.InstitutionId.HasValue)
                                 .Select(i => i.InstitutionId!.Value).Distinct().ToList();
            var classificationIds = items.Where(i => i.ClassClassificationId.HasValue)
                                    .Select(i => i.ClassClassificationId!.Value).Distinct().ToList();

            var assistantTypes = await _sharedContext.AssistantTypes
                .AsNoTracking()
                .Where(at => assistantTypeIds.Contains(at.Id))
                .ToDictionaryAsync(at => at.Id, at => at);

            var hebrewYearIds = items.Select(i => i.HebrewYearId).Distinct().ToList();
            var hebrewYearNames = await _sharedContext.HebrewYears
                .AsNoTracking()
                .Where(y => hebrewYearIds.Contains(y.Id))
                .ToDictionaryAsync(y => y.Id, y => y.YearName);

            var yearRoster = institutionIds.Count == 0
                ? new List<InstitutionYearSettings>()
                : await _context.InstitutionYearSettings
                    .AsNoTracking()
                    .Where(s => institutionIds.Contains(s.InstitutionId)
                                && hebrewYearIds.Contains(s.HebrewYearId))
                    .ToListAsync();
            var schoolsByYear = yearRoster
                .GroupBy(s => (s.HebrewYearId, s.InstitutionId))
                .ToDictionary(
                    g => g.Key,
                    g => (
                        Name: g.First().Name,
                        TypeName: g.First().InstitutionType,
                        SchoolLevel: g.First().SchoolLevel,
                        IsExternal: g.First().IsExternal,
                        LocalityName: g.First().LocalityName));

            var masterFallback = institutionIds.Count == 0
                ? new Dictionary<int, (string Name, string TypeName, string? SchoolLevel, bool IsExternal, string? LocalityName)>()
                : await _context.Institutions
                    .AsNoTracking()
                    .Where(e => institutionIds.Contains(e.Id))
                    .ToDictionaryAsync(e => e.Id, e => (
                        Name: e.Name,
                        TypeName: e.InstitutionType,
                        SchoolLevel: e.SchoolLevel,
                        IsExternal: e.IsExternal,
                        LocalityName: e.LocalityName));

            var classifications = classificationIds.Count == 0
                ? new Dictionary<int, string>()
                : (await _sharedContext.ClassClassifications
                    .AsNoTracking()
                    .Where(c => classificationIds.Contains(c.Id))
                    .Select(c => new { c.Id, c.Name })
                    .ToListAsync())
                    .ToDictionary(c => c.Id, c => $"{c.Id} - {c.Name}");

            return items.Select(item =>
            {
                (string Name, string TypeName, string? SchoolLevel, bool IsExternal, string? LocalityName) school = default;
                var hasSchool = item.InstitutionId.HasValue &&
                    (schoolsByYear.TryGetValue((item.HebrewYearId, item.InstitutionId.Value), out school)
                     || masterFallback.TryGetValue(item.InstitutionId.Value, out school));
                assistantTypes.TryGetValue(item.AssistantTypeId, out var atype);
                string? classificationName = null;
                if (item.ClassClassificationId.HasValue)
                    classifications.TryGetValue(item.ClassClassificationId.Value, out classificationName);

                var allocatedHours = allocatedHoursMap != null && allocatedHoursMap.TryGetValue(item.Id, out var h) ? h : 0m;
                var allocationStatus = allocatedHours <= 0m ? "none"
                    : allocatedHours >= item.Hours    ? "full"
                    : "partial";

                return new EntitlementListItemDto
                {
                    Id                       = item.Id,
                    MasterEntitlementId      = item.MasterEntitlementId,
                    Version                  = item.Version,
                    HebrewYearId             = item.HebrewYearId,
                    HebrewYearName           = hebrewYearNames.TryGetValue(item.HebrewYearId, out var yearName)
                                                ? yearName : string.Empty,
                    AssistantTypeId          = item.AssistantTypeId,
                    AssistantTypeName        = atype?.DisplayName ?? string.Empty,
                    AssistantTypeLevel       = atype?.Level,
                    AssistantTypeCode        = atype?.Name,
                    StartDate                = item.StartDate,
                    EndDate                  = item.EndDate,
                    ApprovalDate             = item.ApprovalDate,
                    Hours                    = item.Hours,
                    HoursUnit                = item.HoursUnit,
                    PositionPercentage       = item.PositionPercentage,
                    MinistryParticipationPct = item.MinistryParticipationPct,
                    InstitutionId            = item.InstitutionId,
                    SchoolName               = hasSchool ? school.Name : null,
                    OrgUnitType              = hasSchool ? school.TypeName : null,
                    SchoolLevel              = hasSchool ? school.SchoolLevel : null,
                    IsExternalInstitution    = hasSchool && school.IsExternal,
                    InstitutionLocalityName  = hasSchool ? school.LocalityName : null,
                    ClassName                = item.ClassName,
                    ClassClassificationId    = item.ClassClassificationId,
                    ClassClassificationName  = classificationName,
                    PupilIdNumber            = item.PupilIdNumber,
                    PupilFirstName           = item.PupilFirstName,
                    PupilLastName            = item.PupilLastName,
                    IsCancelled              = item.IsCancelled,
                    IsActive                 = item.IsActive && !item.IsCancelled,
                    IsValid                  = item.IsValid,
                    InvalidReasons           = item.InvalidReasons,
                    InvalidReasonsDisplay    = EntitlementInvalidReasons.ToHebrewList(item.InvalidReasons),
                    SourceInstitutionSymbol  = item.SourceInstitutionSymbol,
                    SourceInstitutionName    = item.SourceInstitutionName,
                    SourceCouncilName        = item.SourceCouncilName,
                    SourceSupportCode        = item.SourceSupportCode,
                    ValidityResolvedReason   = item.ValidityResolvedReason,
                    ValidityResolvedAt       = item.ValidityResolvedAt,
                    AllocatedHours           = allocatedHours,
                    AllocationStatus         = allocationStatus
                };
            }).ToList();
        }

        private async Task ValidateClassClassificationAsync(int? classClassificationId)
        {
            if (!classClassificationId.HasValue)
                return;

            // Allow inactive classification if it is already stored on the entitlement (clearing/changing still ok).
            var exists = await _sharedContext.ClassClassifications
                .AsNoTracking()
                .AnyAsync(c => c.Id == classClassificationId.Value);

            if (!exists)
                throw new InvalidOperationException("סיווג כיתה לא תקין");
        }

        private async Task<AssistantType> LoadAssistantTypeAsync(int assistantTypeId, bool requireActive = true)
        {
            var query = _sharedContext.AssistantTypes.AsNoTracking().Where(at => at.Id == assistantTypeId);
            if (requireActive)
                query = query.Where(at => at.IsActive);

            var atype = await query.FirstOrDefaultAsync();

            if (atype == null)
                throw new InvalidOperationException(
                    requireActive ? "סוג סייעת לא תקין או לא פעיל" : "סוג סייעת לא נמצא");

            return atype;
        }

        private async Task<HebrewYear> LoadHebrewYearAsync(int yearId, bool requireActive = true)
        {
            var year = await _sharedContext.HebrewYears.AsNoTracking().FirstOrDefaultAsync(y => y.Id == yearId);
            if (year == null)
                throw new InvalidOperationException("שנה עברית לא נמצאה");
            if (requireActive && !year.IsActive)
                throw new InvalidOperationException("שנה עברית לא פעילה");
            return year;
        }

        private async Task ValidateInstitutionInYearAsync(int yearId, int institutionId)
        {
            var valid = await _context.InstitutionYearSettings
                .AsNoTracking()
                .AnyAsync(s => s.HebrewYearId == yearId && s.InstitutionId == institutionId);

            if (!valid)
                throw new InvalidOperationException("מוסד חינוך לא נמצא ברשימת השנה");
        }

        private static void ValidateHoursUnit(string hoursUnit)
        {
            if (hoursUnit != HoursUnits.Weekly && hoursUnit != HoursUnits.Monthly && hoursUnit != HoursUnits.Daily)
                throw new InvalidOperationException("יחידת שעות חייבת להיות שבועית, חודשית או יומית");
        }

        private static void ValidateDates(DateOnly startDate, DateOnly endDate, HebrewYear year)
        {
            if (startDate > endDate)
                throw new InvalidOperationException("תאריך התחלה חייב להיות לפני תאריך סיום");

            if (year.StartDate.HasValue && startDate < year.StartDate.Value)
                throw new InvalidOperationException("תאריך התחלה חייב להיות בתוך שנת הלימודים");

            if (year.EndDate.HasValue && endDate > year.EndDate.Value)
                throw new InvalidOperationException("תאריך סיום חייב להיות בתוך שנת הלימודים");

            if (year.StartDate.HasValue && endDate < year.StartDate.Value)
                throw new InvalidOperationException("תאריך סיום חייב להיות בתוך שנת הלימודים");

            if (year.EndDate.HasValue && startDate > year.EndDate.Value)
                throw new InvalidOperationException("תאריך התחלה חייב להיות בתוך שנת הלימודים");
        }

        private static void ValidateKindFields(
            bool isPersonal,
            int? institutionId,
            string? pupilIdNumber,
            string? pupilFirstName,
            string? pupilLastName,
            bool allowInvalid = false)
        {
            if (!allowInvalid && !institutionId.HasValue)
                throw new InvalidOperationException("יש לבחור בית ספר או גן");

            if (isPersonal)
            {
                if (string.IsNullOrWhiteSpace(pupilIdNumber))
                    throw new InvalidOperationException("תעודת זהות תלמיד נדרשת");
                if (string.IsNullOrWhiteSpace(pupilFirstName))
                    throw new InvalidOperationException("שם פרטי תלמיד נדרש");
                if (string.IsNullOrWhiteSpace(pupilLastName))
                    throw new InvalidOperationException("שם משפחה תלמיד נדרש");
            }
        }

        /// <summary>
        /// Empty after digit-strip is a hard error. Checksum / length failures are invalid (soft)
        /// when the caller allows import-with-flag.
        /// </summary>
        public (string? Normalized, string? HardError, bool IsInvalid) EvaluatePupilId(string? raw)
        {
            var digits = IsraeliIdHelper.DigitsOnly(raw);
            if (string.IsNullOrEmpty(digits))
                return (null, "תעודת זהות תלמיד נדרשת", false);

            var normalized = digits.Length < 9
                ? digits.PadLeft(9, '0')
                : digits.Length > 9 ? digits[^9..] : digits;

            if (normalized.Length != 9 || !normalized.All(char.IsDigit))
                return (normalized, null, true);

            var attr = _attributeCache.GetAttributeValue("validate_israeli_id_checksum");
            if (bool.TryParse(attr, out bool doCheck) && doCheck && !IsraeliIdHelper.IsValidIsraeliId(normalized))
                return (normalized, null, true);

            return (normalized, null, false);
        }

        private static void ApplyUploadValidity(Entitlement target, EntitlementUploadValidity validity)
        {
            target.IsValid = validity.IsValid;
            target.InvalidReasons = validity.ReasonsCsv;
            target.SourceInstitutionSymbol = validity.SourceInstitutionSymbol;
            target.SourceInstitutionName = validity.SourceInstitutionName;
            target.SourceCouncilName = validity.SourceCouncilName;
            target.SourceSupportCode = validity.SourceSupportCode;
        }

        private static bool IsPersonalLevel(string? level)
            => string.Equals(level, "personal", StringComparison.OrdinalIgnoreCase);

        private static bool IsClassHelp(string? typeName)
            => string.Equals(typeName, "class_help", StringComparison.OrdinalIgnoreCase);

        private static bool IsSchoolHelp(string? typeName)
            => string.Equals(typeName, "school_help", StringComparison.OrdinalIgnoreCase);

        private static bool IsSecondHelp(string? typeName)
            => string.Equals(typeName, "second_help", StringComparison.OrdinalIgnoreCase);

        private static bool IsKindergardenHelp(string? typeName)
            => string.Equals(typeName, "kindergarden_help", StringComparison.OrdinalIgnoreCase);

        private static bool IsKindergardenTeacher(string? typeName)
            => string.Equals(typeName, "kindergarden_teacher", StringComparison.OrdinalIgnoreCase);

        private static (decimal Hours, string HoursUnit, decimal? PositionPercentage) ResolveHoursForCreate(
            AssistantType assistantType,
            CreateEntitlementRequest request)
        {
            if (!PositionTypeHelper.IsPercentage(assistantType.PositionType))
                return (request.Hours, request.HoursUnit, request.PositionPercentage);

            var pct = request.PositionPercentage
                ?? throw new InvalidOperationException("אחוז משרה נדרש לסוג סייעת זה");

            if (pct <= 0 || pct > 100)
                throw new InvalidOperationException("אחוז משרה חייב להיות בין 0 ל-100");

            if (assistantType.PositionHours is null or <= 0)
                throw new InvalidOperationException(
                    $"לא הוגדרו שעות משרה לסוג {assistantType.DisplayName} — עדכן את סוג הסייעת בהגדרות מערכת");

            var hours = Math.Round(assistantType.PositionHours.Value * pct / 100m, 2);
            return (hours, HoursUnits.Weekly, pct);
        }

        private static decimal DeriveHoursFromPositionPercentage(AssistantType type, decimal positionPercentage)
        {
            if (type.PositionHours is null or <= 0)
                throw new InvalidOperationException(
                    $"לא הוגדרו שעות משרה לסוג {type.DisplayName} — עדכן את סוג הסייעת בהגדרות מערכת");

            if (positionPercentage <= 0 || positionPercentage > 100)
                throw new InvalidOperationException("אחוז משרה חייב להיות בין 0 ל-100");

            return Math.Round(type.PositionHours.Value * positionPercentage / 100m, 2);
        }

        private async Task<decimal> ComputePositionRatioAsync(int hebrewYearId, decimal hours)
        {
            var fullPositionHours = await LoadFullPositionHoursAsync(hebrewYearId);
            return Math.Round(hours / fullPositionHours, 2, MidpointRounding.AwayFromZero);
        }

        private async Task<decimal> LoadFullPositionHoursAsync(int hebrewYearId)
        {
            var row = await _sharedContext.FullPositionHours.AsNoTracking()
                .FirstOrDefaultAsync(r => r.HebrewYearId == hebrewYearId);

            if (row == null || row.Hours <= 0)
                throw new InvalidOperationException("לא הוגדרו שעות משרה מלאה לשנה זו בניהול שנה");

            return row.Hours;
        }

        private async Task<(decimal Hours, decimal ExtraPct)> LoadYearKindergardenHelpParamsAsync(int hebrewYearId)
        {
            var row = await _sharedContext.FullPositionHours.AsNoTracking()
                .FirstOrDefaultAsync(r => r.HebrewYearId == hebrewYearId);

            if (row == null || row.Hours <= 0)
                throw new InvalidOperationException("לא הוגדרו שעות משרה מלאה לשנה זו בניהול שנה");

            var extraPct = row.KindergardenHelpSixDayExtraPct >= 0
                ? row.KindergardenHelpSixDayExtraPct
                : KindergardenHelpFteHelper.DefaultSixDayExtraPct;
            return (row.Hours, extraPct);
        }

        private async Task<(decimal Hours, decimal Fte)> ResolveKindergardenHelpSizeAsync(
            int entityId,
            int hebrewYearId,
            int institutionId)
        {
            var settings = await _context.InstitutionYearSettings
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.EntityId == entityId
                                          && s.HebrewYearId == hebrewYearId
                                          && s.InstitutionId == institutionId)
                ?? throw new InvalidOperationException("גן לא נמצא ברשימת השנה");

            if (!string.Equals(settings.InstitutionType, InstitutionTypes.Kindergarten,
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("ניתן להוסיף זכאות עזר גן לגני ילדים בלבד");

            var (fullHours, extraPct) = await LoadYearKindergardenHelpParamsAsync(hebrewYearId);
            if (!KindergardenHelpFteHelper.TryResolveFte(
                    settings.SchoolDaysPerWeek, extraPct, out var fte, out var error))
                throw new InvalidOperationException(error);

            return (KindergardenHelpFteHelper.HoursFromFte(fte, fullHours), fte);
        }

        /// <summary>
        /// Restores last-version second-help entitlements to the type position hours and FTE 1.
        /// </summary>
        public async Task<List<string>> RestoreSecondHelpToTypeHoursAsync(int hebrewYearId, int? userId)
        {
            await using var shareBatch = BeginShareMatchBatch();

            var type = await LoadSecondHelpTypeAsync();
            if (type.PositionHours is null or <= 0)
                throw new InvalidOperationException(
                    "לא הוגדרו שעות משרה לסוג סייעת שנייה — עדכן את סוג הסייעת בהגדרות מערכת");

            var hours = type.PositionHours.Value;
            var fte = await ComputePositionRatioAsync(hebrewYearId, hours);
            var rows = await _context.Entitlements
                .IgnoreQueryFilters()
                .Where(e => e.HebrewYearId == hebrewYearId
                            && e.AssistantTypeId == type.Id
                            && e.IsLastVersion
                            && !e.IsCancelled)
                .ToListAsync();

            var errors = new List<string>();
            foreach (var row in rows)
            {
                try
                {
                    if (row.Hours == hours && row.PositionPercentage == fte)
                        continue;

                    await CreateNewEntitlementVersionAsync(row, userId, newVersion =>
                    {
                        newVersion.Hours = hours;
                    });
                }
                catch (Exception ex)
                {
                    errors.Add($"גן {row.InstitutionId}: {ex.Message}");
                }
            }

            return errors;
        }

        /// <summary>
        /// Recalculates last-version kindergarten-help entitlements for a Hebrew year by creating new versions.
        /// When <paramref name="institutionIds"/> is set, only those institutions are updated.
        /// </summary>
        public async Task<List<string>> RecalculateKindergardenHelpAsync(
            int hebrewYearId,
            int? userId,
            IReadOnlyCollection<int>? institutionIds = null)
        {
            await using var shareBatch = BeginShareMatchBatch();

            var type = await LoadKindergardenHelpTypeAsync();
            var query = _context.Entitlements
                .IgnoreQueryFilters()
                .Where(e => e.HebrewYearId == hebrewYearId
                            && e.AssistantTypeId == type.Id
                            && e.IsLastVersion
                            && !e.IsCancelled
                            && e.InstitutionId != null);

            if (institutionIds != null)
            {
                var ids = institutionIds.Distinct().ToList();
                if (ids.Count == 0)
                    return new List<string>();
                query = query.Where(e => ids.Contains(e.InstitutionId!.Value));
            }

            var rows = await query.ToListAsync();
            var errors = new List<string>();

            foreach (var row in rows)
            {
                try
                {
                    var sized = await ResolveKindergardenHelpSizeAsync(
                        row.EntityId, row.HebrewYearId, row.InstitutionId!.Value);
                    if (row.Hours == sized.Hours && row.PositionPercentage == sized.Fte)
                        continue;

                    await CreateNewEntitlementVersionAsync(row, userId, _ => { });
                }
                catch (Exception ex)
                {
                    errors.Add($"גן {row.InstitutionId}: {ex.Message}");
                }
            }

            return errors;
        }

        private static decimal ResolveMinistryParticipationFromType(AssistantType type)
        {
            if (type.MinistryParticipationPct is null)
                throw new InvalidOperationException(
                    $"לא הוגדר אחוז השתתפות משרד לסוג {type.DisplayName} — עדכן את סוג הסייעת בהגדרות מערכת");

            var pct = type.MinistryParticipationPct.Value;
            if (pct < 0 || pct > 100)
                throw new InvalidOperationException("אחוז השתתפות משרד בסוג הסייעת אינו תקין");

            return pct;
        }

        private static string? NormalizeOptionalText(string? value)
            => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static string NormalizeRequiredText(string? value, string fieldName)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidOperationException($"{fieldName} נדרש");
            return value.Trim();
        }
    }
}
