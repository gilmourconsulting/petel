using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Petel.Core.Controllers;
using Petel.Core.Session;
using PetelAssistants.Api.Data;
using PetelAssistants.Api.DTOs.Meitar;
using PetelAssistants.Api.Models;

namespace PetelAssistants.Api.Controllers
{
    [ApiController]
    [Route("api/data-mismatches")]
    public class DataMismatchesController : BaseController
    {
        private readonly AssistDbContext _context;
        private readonly SharedDbContext _shared;

        public DataMismatchesController(
            AssistDbContext context,
            SharedDbContext shared,
            UserSessionService sessionService,
            ILogger<DataMismatchesController> logger)
            : base(sessionService, logger)
        {
            _context = context;
            _shared = shared;
        }

        [HttpPut("{id:int}/approve")]
        public async Task<IActionResult> Approve(int id)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            int? userId = int.TryParse(session.UserId, out int uid) ? uid : null;

            var row = await _context.DataMismatches.FirstOrDefaultAsync(m => m.Id == id);
            if (row == null)
                return NotFound(new { success = false, message = "אי-התאמה לא נמצאה" });
            if (!row.IsCurrent)
                return BadRequest(new { success = false, message = "אי-התאמה שבוטלה אינה ניתנת לעדכון" });

            var statuses = await _shared.Statuses.AsNoTracking()
                .Where(s => s.Object == StatusObjects.DataMismatch && s.IsActive)
                .ToDictionaryAsync(s => s.Code, s => s.Id);
            if (!statuses.TryGetValue(DataMismatchStatusCodes.Approved, out var approvedId) ||
                !statuses.TryGetValue(DataMismatchStatusCodes.New, out var newId))
                return StatusCode(500, new { success = false, message = "סטטוסי אי-התאמה לא נמצאו" });

            var approved = row.StatusId == approvedId;
            row.StatusId = approved ? newId : approvedId;
            row.UpdatedAt = DateTime.UtcNow;
            row.UpdateUser = userId;
            await _context.SaveChangesAsync();

            return Ok(new
            {
                success = true,
                data = new DataMismatchApprovalDto
                {
                    Id = row.Id,
                    StatusCode = approved ? DataMismatchStatusCodes.New : DataMismatchStatusCodes.Approved
                }
            });
        }
    }
}
