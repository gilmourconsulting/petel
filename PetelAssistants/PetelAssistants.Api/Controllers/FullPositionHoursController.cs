using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Petel.Core.Controllers;
using Petel.Core.Session;
using PetelAssistants.Api.Data;
using PetelAssistants.Api.DTOs;
using PetelAssistants.Api.Models;
using PetelAssistants.Api.Services;

namespace PetelAssistants.Api.Controllers
{
    [ApiController]
    [Route("api/full-position-hours")]
    public class FullPositionHoursController : BaseController
    {
        private readonly SharedDbContext _sharedContext;
        private readonly EntitlementService _entitlementService;

        public FullPositionHoursController(
            SharedDbContext sharedContext,
            EntitlementService entitlementService,
            UserSessionService userSessionService,
            ILogger<FullPositionHoursController> logger)
            : base(userSessionService, logger)
        {
            _sharedContext = sharedContext;
            _entitlementService = entitlementService;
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

            var row = await _sharedContext.FullPositionHours.AsNoTracking()
                .FirstOrDefaultAsync(r => r.HebrewYearId == yearId);

            var dto = new FullPositionHoursDto
            {
                Id = row?.Id ?? 0,
                HebrewYearId = yearId,
                Hours = row?.Hours ?? 42.5m,
                WeeksPerMonth = row?.WeeksPerMonth ?? 4m,
                KindergardenHelpSixDayExtraPct = row?.KindergardenHelpSixDayExtraPct ?? 17.85m
            };

            return Ok(new { success = true, data = dto });
        }

        [HttpPut]
        public async Task<IActionResult> Upsert([FromBody] UpsertFullPositionHoursRequest request)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (request == null || request.HebrewYearId <= 0)
                return BadRequest(new { success = false, message = "שנה לא תקינה" });

            if (request.Hours <= 0)
                return BadRequest(new { success = false, message = "שעות משרה מלאה חייבות להיות גדולות מאפס" });

            if (request.WeeksPerMonth <= 0)
                return BadRequest(new { success = false, message = "שבועות בחודש חייבים להיות גדולים מאפס" });

            if (request.KindergardenHelpSixDayExtraPct < 0)
                return BadRequest(new { success = false, message = "תוספת אחוז לעוזרת גננת בגן 6 ימים חייבת להיות אי-שלילית" });

            int? userId = int.TryParse(session.UserId, out int uid) ? uid : null;

            var yearExists = await _sharedContext.HebrewYears.AsNoTracking()
                .AnyAsync(y => y.Id == request.HebrewYearId);
            if (!yearExists)
                return BadRequest(new { success = false, message = "שנה לא נמצאה" });

            var hours = Math.Round(request.Hours, 2, MidpointRounding.AwayFromZero);
            var weeksPerMonth = Math.Round(request.WeeksPerMonth, 2, MidpointRounding.AwayFromZero);
            var sixDayExtraPct = Math.Round(request.KindergardenHelpSixDayExtraPct, 2, MidpointRounding.AwayFromZero);
            var now = DateTime.UtcNow;

            var existing = await _sharedContext.FullPositionHours
                .FirstOrDefaultAsync(r => r.HebrewYearId == request.HebrewYearId);

            if (existing != null)
            {
                existing.Hours = hours;
                existing.WeeksPerMonth = weeksPerMonth;
                existing.KindergardenHelpSixDayExtraPct = sixDayExtraPct;
                existing.UpdatedAt = now;
                existing.UpdateUser = userId;
            }
            else
            {
                existing = new FullPositionHours
                {
                    HebrewYearId = request.HebrewYearId,
                    Hours = hours,
                    WeeksPerMonth = weeksPerMonth,
                    KindergardenHelpSixDayExtraPct = sixDayExtraPct,
                    UserId = userId,
                    CreatedAt = now,
                    UpdatedAt = now,
                    UpdateUser = userId
                };
                _sharedContext.FullPositionHours.Add(existing);
            }

            await _sharedContext.SaveChangesAsync();

            var recalcErrors = await _entitlementService.RestoreSecondHelpToTypeHoursAsync(
                existing.HebrewYearId, userId);
            recalcErrors.AddRange(await _entitlementService.RecalculateKindergardenHelpAsync(
                existing.HebrewYearId, userId));

            var dto = new FullPositionHoursDto
            {
                Id = existing.Id,
                HebrewYearId = existing.HebrewYearId,
                Hours = existing.Hours,
                WeeksPerMonth = existing.WeeksPerMonth,
                KindergardenHelpSixDayExtraPct = existing.KindergardenHelpSixDayExtraPct
            };

            var message = recalcErrors.Count == 0
                ? "שעות משרה מלאה נשמרו בהצלחה"
                : "שעות משרה מלאה נשמרו, אך חלק מהזכאויות לא עודכנו: " + string.Join("; ", recalcErrors);

            return Ok(new { success = true, message, data = dto });
        }
    }
}
