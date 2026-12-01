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
    [Route("api/approval-type-wordings")]
    public class ApprovalTypeWordingsController : BaseController
    {
        private readonly SharedDbContext _sharedContext;

        public ApprovalTypeWordingsController(
            SharedDbContext sharedContext,
            UserSessionService userSessionService,
            ILogger<ApprovalTypeWordingsController> logger)
            : base(userSessionService, logger)
        {
            _sharedContext = sharedContext;
        }

        [HttpGet]
        public async Task<IActionResult> GetAll([FromQuery] bool includeInactive = false)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            var query = _sharedContext.ApprovalTypeWordings.AsNoTracking()
                .Join(
                    _sharedContext.AssistantTypes.AsNoTracking(),
                    w => w.AssistantTypeId,
                    t => t.Id,
                    (w, t) => new { Wording = w, Type = t });

            if (!includeInactive)
                query = query.Where(x => x.Wording.IsActive);

            var rows = await query
                .OrderBy(x => x.Wording.SortOrder)
                .ThenBy(x => x.Wording.Wording)
                .ToListAsync();

            var items = rows.Select(x => new ApprovalTypeWordingDto
            {
                Id = x.Wording.Id,
                Wording = x.Wording.Wording,
                MatchMode = x.Wording.MatchMode,
                AssistantTypeId = x.Wording.AssistantTypeId,
                AssistantTypeName = x.Type.Name,
                AssistantTypeDisplayName = x.Type.DisplayName,
                IsCancellation = x.Wording.IsCancellation,
                RequiredFields = ApprovalTypeWordingResolver.ParseRequiredFields(x.Wording.RequiredFields).ToList(),
                ExcelLabel = x.Wording.ExcelLabel,
                SortOrder = x.Wording.SortOrder,
                IsActive = x.Wording.IsActive
            }).ToList();

            return Ok(new { success = true, data = items });
        }

        [HttpGet("available-fields")]
        public IActionResult GetAvailableFields()
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            var fields = PersonalEntitlementFileProcessor.GetAvailableFields()
                .Where(kv => kv.Key != "ignore")
                .Select(kv => new ApprovalFieldOptionDto { Key = kv.Key, Label = kv.Value })
                .ToList();

            return Ok(new { success = true, data = fields });
        }

        [HttpPost]
        public async Task<IActionResult> Create([FromBody] CreateApprovalTypeWordingRequest request)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            var validationError = ValidateRequest(
                request.Wording, request.MatchMode, request.AssistantTypeId, request.RequiredFields);
            if (validationError != null)
                return BadRequest(new { success = false, message = validationError });

            if (!await _sharedContext.AssistantTypes.AnyAsync(t => t.Id == request.AssistantTypeId))
                return BadRequest(new { success = false, message = "סוג סייעת לא תקין" });

            var wording = request.Wording.Trim();
            if (await _sharedContext.ApprovalTypeWordings.AnyAsync(w => w.Wording == wording))
                return BadRequest(new { success = false, message = "נוסח זה כבר ממופה" });

            var entity = new ApprovalTypeWording
            {
                Wording = wording,
                MatchMode = ApprovalTypeWordingResolver.NormalizeMatchMode(request.MatchMode),
                AssistantTypeId = request.AssistantTypeId,
                IsCancellation = request.IsCancellation,
                RequiredFields = ApprovalTypeWordingResolver.SerializeRequiredFields(request.RequiredFields),
                ExcelLabel = string.IsNullOrWhiteSpace(request.ExcelLabel) ? null : request.ExcelLabel.Trim(),
                SortOrder = request.SortOrder,
                IsActive = true
            };

            _sharedContext.ApprovalTypeWordings.Add(entity);
            await _sharedContext.SaveChangesAsync();

            return Ok(new { success = true, message = "מיפוי נוסח נוצר בהצלחה", data = new { entity.Id } });
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, [FromBody] UpdateApprovalTypeWordingRequest request)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            var validationError = ValidateRequest(
                request.Wording, request.MatchMode, request.AssistantTypeId, request.RequiredFields);
            if (validationError != null)
                return BadRequest(new { success = false, message = validationError });

            if (!await _sharedContext.AssistantTypes.AnyAsync(t => t.Id == request.AssistantTypeId))
                return BadRequest(new { success = false, message = "סוג סייעת לא תקין" });

            var entity = await _sharedContext.ApprovalTypeWordings.FindAsync(id);
            if (entity == null)
                return NotFound(new { success = false, message = "מיפוי נוסח לא נמצא" });

            var wording = request.Wording.Trim();
            if (await _sharedContext.ApprovalTypeWordings.AnyAsync(w => w.Wording == wording && w.Id != id))
                return BadRequest(new { success = false, message = "נוסח זה כבר ממופה" });

            entity.Wording = wording;
            entity.MatchMode = ApprovalTypeWordingResolver.NormalizeMatchMode(request.MatchMode);
            entity.AssistantTypeId = request.AssistantTypeId;
            entity.IsCancellation = request.IsCancellation;
            entity.RequiredFields = ApprovalTypeWordingResolver.SerializeRequiredFields(request.RequiredFields);
            entity.ExcelLabel = string.IsNullOrWhiteSpace(request.ExcelLabel) ? null : request.ExcelLabel.Trim();
            entity.SortOrder = request.SortOrder;
            entity.IsActive = request.IsActive;

            await _sharedContext.SaveChangesAsync();
            return Ok(new { success = true, message = "מיפוי נוסח עודכן בהצלחה" });
        }

        private static string? ValidateRequest(
            string? wording,
            string? matchMode,
            int assistantTypeId,
            List<string>? requiredFields)
        {
            if (string.IsNullOrWhiteSpace(wording))
                return "נוסח הוא שדה חובה";
            if (assistantTypeId <= 0)
                return "יש לבחור סוג סייעת";

            var mode = ApprovalTypeWordingResolver.NormalizeMatchMode(matchMode);
            if (mode is not (ApprovalTypeWordingResolver.MatchContains or ApprovalTypeWordingResolver.MatchExact))
                return "מצב התאמה אינו תקין";

            var allowed = PersonalEntitlementFileProcessor.GetAvailableFields().Keys
                .Where(k => k != "ignore")
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            // PDF-only key used in some seeds / future config
            allowed.Add("framework");

            foreach (var field in requiredFields ?? Enumerable.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(field))
                    continue;
                if (!allowed.Contains(field.Trim()))
                    return $"שדה חובה לא מוכר: {field}";
            }

            return null;
        }
    }
}
