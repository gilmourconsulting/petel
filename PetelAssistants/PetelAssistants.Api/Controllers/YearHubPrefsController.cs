using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Petel.Core.Controllers;
using Petel.Core.Session;
using PetelAssistants.Api.Data;
using PetelAssistants.Api.Models;

namespace PetelAssistants.Api.Controllers
{
    [ApiController]
    [Route("api/year-hub-prefs")]
    public class YearHubPrefsController : BaseController
    {
        private static readonly TimeSpan KeepFor = TimeSpan.FromHours(24);
        private readonly AssistDbContext _context;

        public YearHubPrefsController(
            AssistDbContext context,
            UserSessionService sessionService,
            ILogger<YearHubPrefsController> logger)
            : base(sessionService, logger)
        {
            _context = context;
        }

        [HttpGet]
        public async Task<IActionResult> Get([FromQuery] int? hebrewYearId, [FromQuery] int? gregorianYear)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });
            if (!int.TryParse(session.UserId, out var userId))
                return BadRequest(new { success = false, message = "מזהה משתמש לא תקין" });
            if (!TryScreenKey(hebrewYearId, gregorianYear, out var screenKey))
                return BadRequest(new { success = false, message = "יש לספק שנת לימודים או שנה לועזית" });

            var row = await _context.UserScreenPrefs.AsNoTracking()
                .FirstOrDefaultAsync(p => p.UserId == userId && p.ScreenKey == screenKey);
            if (row == null || DateTime.UtcNow - row.SavedAt > KeepFor)
                return Ok(new { success = true, data = (object?)null });

            return Ok(new
            {
                success = true,
                data = new
                {
                    monthYear = row.MonthYear,
                    month = row.Month,
                    seriesMode = row.SeriesMode
                }
            });
        }

        [HttpPut]
        public async Task<IActionResult> Save([FromBody] SaveYearHubPrefRequest request)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });
            if (!int.TryParse(session.UserId, out var userId) ||
                !int.TryParse(session.EntityId, out var entityId))
                return BadRequest(new { success = false, message = "מזהה משתמש או רשות לא תקין" });
            if (!TryScreenKey(request.HebrewYearId, request.GregorianYear, out var screenKey))
                return BadRequest(new { success = false, message = "יש לספק שנת לימודים או שנה לועזית" });

            var seriesMode = request.SeriesMode == "cumulative" ? "cumulative" : "monthly";
            var now = DateTime.UtcNow;
            var row = await _context.UserScreenPrefs
                .FirstOrDefaultAsync(p => p.UserId == userId && p.ScreenKey == screenKey);
            if (row == null)
            {
                row = new UserScreenPref
                {
                    EntityId = entityId,
                    UserId = userId,
                    ScreenKey = screenKey,
                    CreatedAt = now
                };
                _context.UserScreenPrefs.Add(row);
            }

            row.MonthYear = request.MonthYear;
            row.Month = request.Month;
            row.SeriesMode = seriesMode;
            row.SavedAt = now;
            row.UpdatedAt = now;
            row.UpdateUser = userId;
            await _context.SaveChangesAsync();

            return Ok(new { success = true });
        }

        private static bool TryScreenKey(int? hebrewYearId, int? gregorianYear, out string screenKey)
        {
            if (hebrewYearId is > 0)
            {
                screenKey = $"hebrew:{hebrewYearId.Value}";
                return true;
            }

            if (gregorianYear is > 0)
            {
                screenKey = $"gregorian:{gregorianYear.Value}";
                return true;
            }

            screenKey = "";
            return false;
        }

        public class SaveYearHubPrefRequest
        {
            public int? HebrewYearId { get; set; }
            public int? GregorianYear { get; set; }
            public int MonthYear { get; set; }
            public int Month { get; set; }
            public string? SeriesMode { get; set; }
        }
    }
}
