using Microsoft.AspNetCore.Mvc;
using Petel.Core.Controllers;
using Petel.Core.Session;
using PetelAssistants.Api.Services;

namespace PetelAssistants.Api.Controllers
{
    [ApiController]
    [Route("api/meitar-entitlement-share-matches")]
    public class MeitarEntitlementShareMatchesController : BaseController
    {
        private readonly MeitarEntitlementShareMatchService _matchService;

        public MeitarEntitlementShareMatchesController(
            MeitarEntitlementShareMatchService matchService,
            UserSessionService sessionService,
            ILogger<MeitarEntitlementShareMatchesController> logger)
            : base(sessionService, logger)
        {
            _matchService = matchService;
        }

        [HttpGet("by-line/{source}/{lineId:int}")]
        public async Task<IActionResult> GetByLine(string source, int lineId)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });
            if (!int.TryParse(session.EntityId, out int entityId))
                return BadRequest(new { success = false, message = "רשות לא תקינה" });
            if (!MeitarEntitlementShareMatchService.IsSupportedSource(source))
                return BadRequest(new { success = false, message = "מקור נתונים לא תקין" });

            var line = await _matchService.GetByLineAsync(entityId, source, lineId);
            if (line == null)
                return NotFound(new { success = false, message = "השורה לא נמצאה" });
            return Ok(new { success = true, data = line });
        }

        [HttpGet("by-entitlement/{entitlementId:int}")]
        public async Task<IActionResult> GetByEntitlement(int entitlementId)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            var items = await _matchService.GetByEntitlementAsync(entitlementId);
            return Ok(new { success = true, data = items });
        }

        [HttpPost("recheck")]
        public async Task<IActionResult> RecheckPeriod([FromQuery] string source, [FromQuery] int year, [FromQuery] int month)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });
            if (!int.TryParse(session.EntityId, out int entityId))
                return BadRequest(new { success = false, message = "רשות לא תקינה" });
            if (month < 1 || month > 12)
                return BadRequest(new { success = false, message = "חודש לא תקין" });
            if (!MeitarEntitlementShareMatchService.IsSupportedSource(source))
                return BadRequest(new { success = false, message = "מקור נתונים לא תקין" });

            int? userId = int.TryParse(session.UserId, out var uid) ? uid : null;
            try
            {
                var result = await _matchService.MatchPeriodAsync(entityId, source, year, month, userId);
                return Ok(new { success = true, data = result });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "{Source} entitlement period recheck failed for {Year}/{Month}", source, year, month);
                return StatusCode(500, new { success = false, message = "שגיאה בבדיקת התאמות זכאות" });
            }
        }

        [HttpPost("recheck-entitlement/{entitlementId:int}")]
        public async Task<IActionResult> RecheckEntitlement(int entitlementId)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });
            if (!int.TryParse(session.EntityId, out int entityId))
                return BadRequest(new { success = false, message = "רשות לא תקינה" });

            int? userId = int.TryParse(session.UserId, out var uid) ? uid : null;
            try
            {
                var result = await _matchService.MatchEntitlementAsync(entityId, entitlementId, userId);
                return Ok(new { success = true, data = result });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Meitar share recheck failed for entitlement {EntitlementId}", entitlementId);
                return StatusCode(500, new { success = false, message = "שגיאה בהתאמת מיתר לזכאות" });
            }
        }
    }
}
