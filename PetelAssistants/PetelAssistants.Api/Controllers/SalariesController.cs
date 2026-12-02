using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Petel.Core.Controllers;
using Petel.Core.Session;
using PetelAssistants.Api.Data;
using PetelAssistants.Api.DTOs;
using PetelAssistants.Api.Services;

namespace PetelAssistants.Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class SalariesController : BaseController
    {
        private readonly AssistDbContext _context;
        private readonly SalaryFileProcessor _processor;
        private readonly SalaryAutoAllocationService _autoAllocationService;

        public SalariesController(
            AssistDbContext context,
            SalaryFileProcessor processor,
            SalaryAutoAllocationService autoAllocationService,
            UserSessionService sessionService,
            ILogger<SalariesController> logger)
            : base(sessionService, logger)
        {
            _context = context;
            _processor = processor;
            _autoAllocationService = autoAllocationService;
        }

        [HttpGet]
        public async Task<IActionResult> GetAll([FromQuery] int? year, [FromQuery] int? month)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (month.HasValue && (month.Value < 1 || month.Value > 12))
                return BadRequest(new { success = false, message = "חודש לא תקין" });

            var query = _context.Salaries.AsNoTracking();

            if (year.HasValue)
                query = query.Where(s => s.PeriodYear == year.Value);

            if (month.HasValue)
                query = query.Where(s => s.PeriodMonth == month.Value);

            var items = await query
                .Select(s => new SalaryListItemDto
                {
                    Id = s.Id,
                    PeriodYear = s.PeriodYear,
                    PeriodMonth = s.PeriodMonth,
                    NationalId = s.NationalId,
                    DepartmentId = s.DepartmentId,
                    DepartmentName = s.DepartmentName,
                    PositionPercentage = s.PositionPercentage,
                    TotalSalary = s.TotalSalary,
                    MatchedPersonId = s.MatchedPersonId,
                    MatchedPersonName = s.MatchedPerson != null
                        ? s.MatchedPerson.Details
                            .Where(d => d.IsLastVersion)
                            .Select(d => (d.FirstName + " " + d.LastName).Trim())
                            .FirstOrDefault()
                        : null,
                    HasAllocationForPeriod = s.MatchedAllocationId != null,
                    HasIdWarning = s.HasIdWarning,
                    ProcessId = s.ProcessId
                })
                .ToListAsync();

            // Sort in memory — national_id is encrypted at rest, so DB ORDER BY is not meaningful.
            items = items
                .OrderBy(s => s.NationalId)
                .ThenBy(s => s.DepartmentId)
                .ToList();

            return Ok(new { success = true, data = items });
        }

        [HttpGet("month-totals")]
        public async Task<IActionResult> GetMonthTotals(
            [FromQuery] int fromYear, [FromQuery] int fromMonth,
            [FromQuery] int toYear, [FromQuery] int toMonth)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (fromMonth < 1 || fromMonth > 12 || toMonth < 1 || toMonth > 12)
                return BadRequest(new { success = false, message = "חודש לא תקין" });

            var fromKey = fromYear * 12 + (fromMonth - 1);
            var toKey = toYear * 12 + (toMonth - 1);
            if (fromKey > toKey)
                return BadRequest(new { success = false, message = "תקופת ההתחלה חייבת להיות לפני או שווה לתקופת הסיום" });
            if (toKey - fromKey + 1 > 24)
                return BadRequest(new { success = false, message = "טווח התקופות ארוך מדי (מקסימום 24 חודשים)" });

            var grouped = await _context.Salaries.AsNoTracking()
                .Where(s => (s.PeriodYear > fromYear || (s.PeriodYear == fromYear && s.PeriodMonth >= fromMonth))
                         && (s.PeriodYear < toYear || (s.PeriodYear == toYear && s.PeriodMonth <= toMonth)))
                .GroupBy(s => new { s.PeriodYear, s.PeriodMonth })
                .Select(g => new SalaryMonthTotalDto
                {
                    PeriodYear = g.Key.PeriodYear,
                    PeriodMonth = g.Key.PeriodMonth,
                    TotalSalary = g.Sum(s => s.TotalSalary),
                    RowCount = g.Count()
                })
                .ToListAsync();

            return Ok(new { success = true, data = grouped });
        }

        /// <summary>
        /// Re-runs matching for the period: person matching for rows still unmatched (picks up
        /// person records created after upload), then allocation matching for all matched rows —
        /// updating the stored matched_allocation_id (added / removed / re-pointed).
        /// </summary>
        [HttpPost("recheck")]
        public async Task<IActionResult> Recheck([FromQuery] int year, [FromQuery] int month)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (month < 1 || month > 12)
                return BadRequest(new { success = false, message = "חודש לא תקין" });

            int? userId = int.TryParse(session.UserId, out int uid) ? uid : null;

            var result = await _processor.RecheckPeriodAsync(year, month, userId);

            return Ok(new { success = true, data = result });
        }

        /// <summary>
        /// Dev-only dry-run preview of automatic entitlement allocation matching for
        /// unallocated paid rows in the given period.
        /// </summary>
        [HttpPost("dev-auto-allocate/preview")]
        public async Task<IActionResult> PreviewDevAutoAllocate([FromQuery] int year, [FromQuery] int month)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (!await _autoAllocationService.IsDevToolsEnabledAsync())
                return StatusCode(403, new { success = false, message = "פעולה זו זמינה בסביבת פיתוח בלבד" });

            if (month < 1 || month > 12)
                return BadRequest(new { success = false, message = "חודש לא תקין" });

            try
            {
                var preview = await _autoAllocationService.PreviewAsync(year, month);
                return Ok(new { success = true, data = preview });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }

        /// <summary>
        /// Dev-only apply of automatic entitlement allocation matching for the given period,
        /// followed by a period recheck.
        /// </summary>
        [HttpPost("dev-auto-allocate/apply")]
        public async Task<IActionResult> ApplyDevAutoAllocate([FromQuery] int year, [FromQuery] int month)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (!await _autoAllocationService.IsDevToolsEnabledAsync())
                return StatusCode(403, new { success = false, message = "פעולה זו זמינה בסביבת פיתוח בלבד" });

            if (!int.TryParse(session.EntityId, out int entityId))
                return BadRequest(new { success = false, message = "מזהה רשות לא תקין" });

            if (month < 1 || month > 12)
                return BadRequest(new { success = false, message = "חודש לא תקין" });

            int? userId = int.TryParse(session.UserId, out int uid) ? uid : null;

            try
            {
                var result = await _autoAllocationService.ApplyAsync(entityId, year, month, userId);
                return Ok(new { success = true, data = result });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }
    }
}
