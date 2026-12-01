using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Petel.Core.Controllers;
using Petel.Core.Session;
using PetelAssistants.Api.Data;
using PetelAssistants.Api.DTOs;
using PetelAssistants.Api.Models;

namespace PetelAssistants.Api.Controllers
{
    [ApiController]
    [Route("api/class-assistant-budget-hours")]
    public class ClassAssistantBudgetHoursController : BaseController
    {
        /// <summary>
        /// PDF MoE columns: elementary/middle regular+special, upper special only.
        /// </summary>
        private static readonly (string Level, bool Special)[] MatrixSlots =
        [
            (SchoolLevels.Elementary, false),
            (SchoolLevels.Elementary, true),
            (SchoolLevels.Middle, false),
            (SchoolLevels.Middle, true),
            (SchoolLevels.Upper, true)
        ];

        private readonly SharedDbContext _sharedContext;

        public ClassAssistantBudgetHoursController(
            SharedDbContext sharedContext,
            UserSessionService userSessionService,
            ILogger<ClassAssistantBudgetHoursController> logger)
            : base(userSessionService, logger)
        {
            _sharedContext = sharedContext;
        }

        [HttpGet]
        public async Task<IActionResult> GetForYear([FromQuery] int yearId)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (yearId <= 0)
                return BadRequest(new { success = false, message = "שנה לא תקינה" });

            var yearExists = await _sharedContext.HebrewYears.AsNoTracking()
                .AnyAsync(y => y.Id == yearId);
            if (!yearExists)
                return BadRequest(new { success = false, message = "שנה לא נמצאה" });

            var items = await BuildMatrixAsync(yearId);
            return Ok(new { success = true, data = items });
        }

        [HttpPut]
        public async Task<IActionResult> Upsert([FromBody] UpsertClassAssistantBudgetHoursRequest request)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (request == null || request.HebrewYearId <= 0)
                return BadRequest(new { success = false, message = "שנה לא תקינה" });

            int? userId = int.TryParse(session.UserId, out int uid) ? uid : null;

            var yearExists = await _sharedContext.HebrewYears.AsNoTracking()
                .AnyAsync(y => y.Id == request.HebrewYearId);
            if (!yearExists)
                return BadRequest(new { success = false, message = "שנה לא נמצאה" });

            var activeParticipation = await _sharedContext.MinistryParticipationOptions.AsNoTracking()
                .Where(o => o.IsActive)
                .Select(o => o.Percentage)
                .ToListAsync();
            if (activeParticipation.Count == 0)
                return BadRequest(new { success = false, message = "לא הוגדרו אחוזי השתתפות משרד" });

            var activeClassificationIds = await _sharedContext.ClassClassifications.AsNoTracking()
                .Where(c => c.IsActive)
                .Select(c => c.Id)
                .ToListAsync();
            var activeSet = activeClassificationIds.ToHashSet();
            var allowedSlots = MatrixSlots.ToHashSet();

            var normalized = new Dictionary<(string Level, bool Special, int ClassificationId), (decimal Hours, decimal Participation)>();
            foreach (var line in request.Lines ?? new())
            {
                var level = SchoolLevels.Normalize(line.SchoolLevel);
                if (level == null)
                    return BadRequest(new { success = false, message = "רמת בית ספר לא תקינה" });

                if (!allowedSlots.Contains((level, line.IsSpecialEducation)))
                    return BadRequest(new { success = false, message = "שילוב רמת בית ספר / חינוך מיוחד אינו תקין" });

                if (!activeSet.Contains(line.ClassClassificationId))
                    return BadRequest(new { success = false, message = "סיווג כיתה לא תקין או לא פעיל" });

                if (line.Hours < 0)
                    return BadRequest(new { success = false, message = "שעות חייבות להיות אי-שליליות" });

                var participation = Math.Round(line.MinistryParticipationPct, 2, MidpointRounding.AwayFromZero);
                var matchedParticipation = activeParticipation
                    .Select(p => Math.Round(p, 2, MidpointRounding.AwayFromZero))
                    .Cast<decimal?>()
                    .FirstOrDefault(p => p == participation);
                if (matchedParticipation is null)
                    return BadRequest(new { success = false, message = $"אחוז השתתפות משרד לא תקין ({participation})" });

                normalized[(level, line.IsSpecialEducation, line.ClassClassificationId)] = (
                    Math.Round(line.Hours, 2, MidpointRounding.AwayFromZero),
                    matchedParticipation.Value);
            }

            var existing = await _sharedContext.ClassAssistantBudgetHours
                .Where(r => r.HebrewYearId == request.HebrewYearId)
                .ToListAsync();

            var existingByKey = existing.ToDictionary(
                r => (SchoolLevels.Normalize(r.SchoolLevel) ?? r.SchoolLevel, r.IsSpecialEducation, r.ClassClassificationId),
                r => r);

            var now = DateTime.UtcNow;
            foreach (var ((level, special, classificationId), (hours, participation)) in normalized)
            {
                if (existingByKey.TryGetValue((level, special, classificationId), out var row))
                {
                    row.SchoolLevel = level;
                    row.IsSpecialEducation = special;
                    row.Hours = hours;
                    row.MinistryParticipationPct = participation;
                    row.UpdatedAt = now;
                    row.UpdateUser = userId;
                }
                else
                {
                    _sharedContext.ClassAssistantBudgetHours.Add(new ClassAssistantBudgetHours
                    {
                        HebrewYearId = request.HebrewYearId,
                        SchoolLevel = level,
                        IsSpecialEducation = special,
                        ClassClassificationId = classificationId,
                        MinistryParticipationPct = participation,
                        Hours = hours,
                        UserId = userId,
                        CreatedAt = now,
                        UpdatedAt = now,
                        UpdateUser = userId
                    });
                }
            }

            await _sharedContext.SaveChangesAsync();

            var items = await BuildMatrixAsync(request.HebrewYearId);
            return Ok(new { success = true, message = "השעות נשמרו בהצלחה", data = items });
        }

        private async Task<List<ClassAssistantBudgetHoursDto>> BuildMatrixAsync(int yearId)
        {
            var defaultParticipation = await _sharedContext.MinistryParticipationOptions.AsNoTracking()
                .Where(o => o.IsActive)
                .OrderByDescending(o => o.Percentage)
                .Select(o => o.Percentage)
                .FirstOrDefaultAsync();

            var classifications = await _sharedContext.ClassClassifications.AsNoTracking()
                .Where(c => c.IsActive)
                .OrderBy(c => c.SortOrder)
                .ThenBy(c => c.Name)
                .Select(c => new { c.Id, c.Name })
                .ToListAsync();

            var existing = await _sharedContext.ClassAssistantBudgetHours.AsNoTracking()
                .Where(r => r.HebrewYearId == yearId)
                .ToListAsync();

            var byKey = existing.ToDictionary(
                r => (SchoolLevels.Normalize(r.SchoolLevel) ?? r.SchoolLevel, r.IsSpecialEducation, r.ClassClassificationId),
                r => r);

            var items = new List<ClassAssistantBudgetHoursDto>();
            foreach (var classification in classifications)
            {
                foreach (var (level, special) in MatrixSlots)
                {
                    byKey.TryGetValue((level, special, classification.Id), out var row);
                    items.Add(new ClassAssistantBudgetHoursDto
                    {
                        Id = row?.Id ?? 0,
                        HebrewYearId = yearId,
                        SchoolLevel = level,
                        IsSpecialEducation = special,
                        ClassClassificationId = classification.Id,
                        ClassClassificationName = $"{classification.Id} - {classification.Name}",
                        MinistryParticipationPct = row?.MinistryParticipationPct ?? defaultParticipation,
                        Hours = row?.Hours ?? 0
                    });
                }
            }

            return items;
        }
    }
}
