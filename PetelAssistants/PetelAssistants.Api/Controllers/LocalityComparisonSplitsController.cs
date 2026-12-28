using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Petel.Core.Controllers;
using Petel.Core.Session;
using PetelAssistants.Api.Data;
using PetelAssistants.Api.DTOs;
using PetelAssistants.Api.Helpers;
using PetelAssistants.Api.Models;
using PetelAssistants.Api.Services;

namespace PetelAssistants.Api.Controllers
{
    [ApiController]
    [Route("api/locality-comparison-splits")]
    public class LocalityComparisonSplitsController : BaseController
    {
        private readonly AssistDbContext _context;
        private readonly LocalityComparisonSplitService _splits;

        public LocalityComparisonSplitsController(
            AssistDbContext context,
            LocalityComparisonSplitService splits,
            UserSessionService sessionService,
            ILogger<LocalityComparisonSplitsController> logger)
            : base(sessionService, logger)
        {
            _context = context;
            _splits = splits;
        }

        [HttpGet]
        public async Task<IActionResult> GetAll()
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            var items = await _context.LocalityComparisonSplits
                .AsNoTracking()
                .OrderBy(s => s.Name)
                .ThenBy(s => s.DepartmentId)
                .Select(s => new LocalityComparisonSplitDto
                {
                    Id = s.Id,
                    Name = s.Name,
                    DepartmentId = s.DepartmentId,
                    InstitutionSymbol = s.InstitutionSymbol,
                    IsActive = s.IsActive
                })
                .ToListAsync();

            return Ok(new { success = true, data = items });
        }

        [HttpGet("hub-totals")]
        public async Task<IActionResult> GetHubTotals(
            [FromQuery] string? dateField,
            [FromQuery] int? hebrewYearId,
            [FromQuery] int? year)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (!hebrewYearId.HasValue && !year.HasValue)
                return BadRequest(new { success = false, message = "יש לספק שנת לימודים או שנה לועזית" });

            var items = await _splits.GetHubTotalsAsync(hebrewYearId, year, dateField);
            return Ok(new { success = true, data = items });
        }

        [HttpPost]
        public async Task<IActionResult> Create([FromBody] SaveLocalityComparisonSplitRequest request)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (!int.TryParse(session.EntityId, out int entityId))
                return BadRequest(new { success = false, message = "מזהה רשות לא תקין" });

            var error = await ValidateAsync(request, excludeId: null);
            if (error != null)
                return BadRequest(new { success = false, message = error });

            int? userId = int.TryParse(session.UserId, out int uid) ? uid : null;
            var now = DateTime.UtcNow;
            var entity = new LocalityComparisonSplit
            {
                EntityId = entityId,
                Name = request.Name.Trim(),
                DepartmentId = request.DepartmentId.Trim(),
                InstitutionSymbol = KindergardenHelpFteHelper.NormalizeSymbol(request.InstitutionSymbol),
                IsActive = request.IsActive,
                CreatedAt = now,
                UserId = userId,
                UpdatedAt = now,
                UpdateUser = userId
            };
            _context.LocalityComparisonSplits.Add(entity);
            await _context.SaveChangesAsync();

            return Ok(new { success = true, message = "הפיצול נשמר", data = new { entity.Id } });
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, [FromBody] SaveLocalityComparisonSplitRequest request)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            var entity = await _context.LocalityComparisonSplits.FirstOrDefaultAsync(s => s.Id == id);
            if (entity == null)
                return NotFound(new { success = false, message = "פיצול לא נמצא" });

            var error = await ValidateAsync(request, excludeId: id);
            if (error != null)
                return BadRequest(new { success = false, message = error });

            int? userId = int.TryParse(session.UserId, out int uid) ? uid : null;
            entity.Name = request.Name.Trim();
            entity.DepartmentId = request.DepartmentId.Trim();
            entity.InstitutionSymbol = KindergardenHelpFteHelper.NormalizeSymbol(request.InstitutionSymbol);
            entity.IsActive = request.IsActive;
            entity.UpdatedAt = DateTime.UtcNow;
            entity.UpdateUser = userId;
            await _context.SaveChangesAsync();

            return Ok(new { success = true, message = "הפיצול עודכן" });
        }

        private async Task<string?> ValidateAsync(SaveLocalityComparisonSplitRequest request, int? excludeId)
        {
            var name = request.Name?.Trim() ?? "";
            var departmentId = request.DepartmentId?.Trim() ?? "";
            var symbol = request.InstitutionSymbol?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(name))
                return "שם הפיצול הוא שדה חובה";
            if (string.IsNullOrWhiteSpace(departmentId))
                return "מזהה מחלקה הוא שדה חובה";
            if (string.IsNullOrWhiteSpace(symbol))
                return "סמל מוסד הוא שדה חובה";

            var normalized = KindergardenHelpFteHelper.NormalizeSymbol(symbol);
            var symbolExists =
                await _context.InstitutionYearSettings.AnyAsync(s => s.Symbol != null && s.Symbol == normalized)
                || await _context.Institutions.AnyAsync(i => i.Symbol != null && i.Symbol == normalized);
            if (!symbolExists)
            {
                var rosterSymbols = await _context.InstitutionYearSettings.AsNoTracking()
                    .Where(s => s.Symbol != null)
                    .Select(s => s.Symbol!)
                    .ToListAsync();
                var masterSymbols = await _context.Institutions.AsNoTracking()
                    .Where(i => i.Symbol != null)
                    .Select(i => i.Symbol!)
                    .ToListAsync();
                symbolExists = rosterSymbols.Concat(masterSymbols)
                    .Any(s => string.Equals(
                        KindergardenHelpFteHelper.NormalizeSymbol(s),
                        normalized,
                        StringComparison.OrdinalIgnoreCase));
            }
            if (!symbolExists)
                return "סמל המוסד לא נמצא ברשימת המוסדות";

            if (!request.IsActive)
                return null;

            if (await _context.LocalityComparisonSplits.AnyAsync(s =>
                    s.IsActive && s.DepartmentId == departmentId && (!excludeId.HasValue || s.Id != excludeId.Value)))
                return "מחלקה זו כבר משויכת לפיצול פעיל";

            var activeSymbols = await _context.LocalityComparisonSplits.AsNoTracking()
                .Where(s => s.IsActive && (!excludeId.HasValue || s.Id != excludeId.Value))
                .Select(s => s.InstitutionSymbol)
                .ToListAsync();
            if (activeSymbols.Any(s => string.Equals(
                    KindergardenHelpFteHelper.NormalizeSymbol(s),
                    normalized,
                    StringComparison.OrdinalIgnoreCase)))
                return "סמל מוסד זה כבר משויך לפיצול פעיל";

            return null;
        }
    }
}
