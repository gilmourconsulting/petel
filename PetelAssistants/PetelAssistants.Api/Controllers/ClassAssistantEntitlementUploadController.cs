using Microsoft.AspNetCore.Mvc;
using Petel.Core.Controllers;
using Petel.Core.Session;
using PetelAssistants.Api.DTOs;
using PetelAssistants.Api.Services;

namespace PetelAssistants.Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class ClassAssistantEntitlementUploadController : BaseController
    {
        private readonly ClassAssistantEntitlementFileProcessor _processor;

        public ClassAssistantEntitlementUploadController(
            ClassAssistantEntitlementFileProcessor processor,
            UserSessionService sessionService,
            ILogger<ClassAssistantEntitlementUploadController> logger)
            : base(sessionService, logger)
        {
            _processor = processor;
        }

        [HttpPost("preview")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(10_000_000)]
        public async Task<IActionResult> PreviewFile([FromForm] ClassAssistantFilePreviewRequest request)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (request.File == null || request.File.Length == 0)
                return BadRequest(new { success = false, message = "לא הועלה קובץ" });

            if (request.YearId <= 0)
                return BadRequest(new { success = false, message = "שנה עברית נדרשת" });

            try
            {
                var result = await _processor.PreviewAsync(request.File, request.YearId);
                return Ok(new
                {
                    success = true,
                    instituteCount = result.InstituteCount,
                    classRowCount = result.ClassRowCount,
                    expandedEntitlementCount = result.ExpandedEntitlementCount,
                    institutes = result.Institutes,
                    sampleRows = result.SampleRows,
                    parseErrors = result.ParseErrors
                });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error previewing class assistant entitlement file");
                return StatusCode(500, new { success = false, message = "שגיאה בקריאת הקובץ: " + ex.Message });
            }
        }

        [HttpPost("upload")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(10_000_000)]
        public async Task<IActionResult> UploadFile([FromForm] ClassAssistantFileUploadRequest request)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (!int.TryParse(session.EntityId, out int entityId))
                return BadRequest(new { success = false, message = "מזהה רשות לא תקין" });

            if (request.File == null || request.File.Length == 0)
                return BadRequest(new { success = false, message = "לא הועלה קובץ" });

            if (request.YearId <= 0)
                return BadRequest(new { success = false, message = "שנה עברית נדרשת" });

            int? userId = int.TryParse(session.UserId, out int uid) ? uid : null;

            try
            {
                var result = await _processor.ProcessUploadAsync(
                    entityId,
                    userId,
                    request.YearId,
                    request.File.FileName,
                    request.File);

                return Ok(new
                {
                    success = true,
                    message = "הקובץ עובד בהצלחה",
                    processId = result.ProcessId,
                    created = result.Created,
                    versioned = result.Versioned,
                    skipped = result.Skipped,
                    errors = result.Errors,
                    invalid = result.Invalid,
                    yearId = request.YearId,
                    orphans = result.Orphans,
                    details = new
                    {
                        errorList = result.ErrorList,
                        invalidList = result.InvalidList
                    }
                });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error uploading class assistant entitlement file");
                return StatusCode(500, new { success = false, message = "שגיאה בעיבוד הקובץ: " + ex.Message });
            }
        }

        [HttpPost("cancel-orphans")]
        public async Task<IActionResult> CancelOrphans([FromBody] ClassAssistantCancelOrphansRequest request)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (request.YearId <= 0)
                return BadRequest(new { success = false, message = "שנה עברית נדרשת" });

            if (request.EntitlementIds == null || request.EntitlementIds.Count == 0)
                return BadRequest(new { success = false, message = "לא נבחרו זכאויות לביטול" });

            int? userId = int.TryParse(session.UserId, out int uid) ? uid : null;

            try
            {
                var cancelled = await _processor.CancelOrphansAsync(userId, request.YearId, request.EntitlementIds);
                return Ok(new
                {
                    success = true,
                    message = $"בוטלו {cancelled} זכאויות",
                    cancelled
                });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error cancelling class assistant orphan entitlements");
                return StatusCode(500, new { success = false, message = "שגיאה בביטול זכאויות: " + ex.Message });
            }
        }
    }
}
