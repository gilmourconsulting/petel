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
    [Route("api/full-position-hours")]
    public class FullPositionHoursController : BaseController
    {
        private readonly SharedDbContext _sharedContext;

        public FullPositionHoursController(
            SharedDbContext sharedContext,
            UserSessionService userSessionService,
            ILogger<FullPositionHoursController> logger)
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

            var row = await _sharedContext.FullPositionHours.AsNoTracking()
                .FirstOrDefaultAsync(r => r.HebrewYearId == yearId);

            var dto = new FullPositionHoursDto
            {
                Id = row?.Id ?? 0,
                HebrewYearId = yearId,
                Hours = row?.Hours ?? 42.5m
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

            int? userId = int.TryParse(session.UserId, out int uid) ? uid : null;

            var yearExists = await _sharedContext.HebrewYears.AsNoTracking()
                .AnyAsync(y => y.Id == request.HebrewYearId);
            if (!yearExists)
                return BadRequest(new { success = false, message = "שנה לא נמצאה" });

            var hours = Math.Round(request.Hours, 2, MidpointRounding.AwayFromZero);
            var now = DateTime.UtcNow;

            var existing = await _sharedContext.FullPositionHours
                .FirstOrDefaultAsync(r => r.HebrewYearId == request.HebrewYearId);

            if (existing != null)
            {
                existing.Hours = hours;
                existing.UpdatedAt = now;
                existing.UpdateUser = userId;
            }
            else
            {
                existing = new FullPositionHours
                {
                    HebrewYearId = request.HebrewYearId,
                    Hours = hours,
                    UserId = userId,
                    CreatedAt = now,
                    UpdatedAt = now,
                    UpdateUser = userId
                };
                _sharedContext.FullPositionHours.Add(existing);
            }

            await _sharedContext.SaveChangesAsync();

            var dto = new FullPositionHoursDto
            {
                Id = existing.Id,
                HebrewYearId = existing.HebrewYearId,
                Hours = existing.Hours
            };

            return Ok(new { success = true, message = "שעות משרה מלאה נשמרו בהצלחה", data = dto });
        }
    }
}
