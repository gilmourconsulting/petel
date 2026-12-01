using Microsoft.AspNetCore.Mvc;
using Petel.Core.Controllers;
using Petel.Core.Session;
using PetelAssistants.Api.DTOs;
using PetelAssistants.Api.Services;

namespace PetelAssistants.Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class EntitlementsController : BaseController
    {
        private readonly EntitlementService _entitlementService;

        public EntitlementsController(
            EntitlementService entitlementService,
            UserSessionService userSessionService,
            ILogger<EntitlementsController> logger)
            : base(userSessionService, logger)
        {
            _entitlementService = entitlementService;
        }

        [HttpGet]
        public async Task<IActionResult> GetAll([FromQuery] int yearId, [FromQuery] string? kind = null)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (!int.TryParse(session.EntityId, out int entityId))
                return BadRequest(new { success = false, message = "מזהה רשות לא תקין" });

            if (yearId <= 0)
                return BadRequest(new { success = false, message = "שנה לא תקינה" });

            try
            {
                var items = await _entitlementService.ListEntitlementsAsync(entityId, yearId, kind);
                return Ok(new { success = true, data = items });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }

        [HttpGet("history/{masterEntitlementId:int}")]
        public async Task<IActionResult> GetHistory(int masterEntitlementId)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            try
            {
                var items = await _entitlementService.GetHistoryAsync(masterEntitlementId);
                if (items.Count == 0)
                    return NotFound(new { success = false, message = "זכאות לא נמצאה" });

                return Ok(new { success = true, data = items });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }

        [HttpGet("second-help-status")]
        public async Task<IActionResult> GetSecondHelpStatus([FromQuery] int yearId)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (!int.TryParse(session.EntityId, out int entityId))
                return BadRequest(new { success = false, message = "מזהה רשות לא תקין" });

            if (yearId <= 0)
                return BadRequest(new { success = false, message = "שנה לא תקינה" });

            try
            {
                var items = await _entitlementService.GetSecondHelpStatusAsync(entityId, yearId);
                return Ok(new { success = true, data = items });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }

        [HttpPost("second-help-apply")]
        public async Task<IActionResult> ApplySecondHelp([FromBody] ApplySecondHelpEntitlementsRequest request)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (!int.TryParse(session.EntityId, out int entityId))
                return BadRequest(new { success = false, message = "מזהה רשות לא תקין" });

            int? userId = int.TryParse(session.UserId, out int uid) ? uid : null;

            try
            {
                var result = await _entitlementService.ApplySecondHelpAsync(entityId, userId, request);
                return Ok(new
                {
                    success = true,
                    message = $"נוספו {result.AddedCount}, בוטלו {result.CancelledCount}",
                    data = result
                });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }

        [HttpGet("kindergarden-help-status")]
        public async Task<IActionResult> GetKindergardenHelpStatus([FromQuery] int yearId)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (!int.TryParse(session.EntityId, out int entityId))
                return BadRequest(new { success = false, message = "מזהה רשות לא תקין" });

            if (yearId <= 0)
                return BadRequest(new { success = false, message = "שנה לא תקינה" });

            try
            {
                var items = await _entitlementService.GetKindergardenHelpStatusAsync(entityId, yearId);
                return Ok(new { success = true, data = items });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }

        [HttpPost("kindergarden-help-apply")]
        public async Task<IActionResult> ApplyKindergardenHelp([FromBody] ApplyKindergardenHelpEntitlementsRequest request)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (!int.TryParse(session.EntityId, out int entityId))
                return BadRequest(new { success = false, message = "מזהה רשות לא תקין" });

            int? userId = int.TryParse(session.UserId, out int uid) ? uid : null;

            try
            {
                var result = await _entitlementService.ApplyKindergardenHelpAsync(entityId, userId, request);
                return Ok(new
                {
                    success = true,
                    message = $"נוספו {result.AddedCount}, עודכנו {result.UpdatedCount}, בוטלו {result.CancelledCount}",
                    data = result
                });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }

        [HttpGet("kindergarden-teacher-status")]
        public async Task<IActionResult> GetKindergardenTeacherStatus([FromQuery] int yearId)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (!int.TryParse(session.EntityId, out int entityId))
                return BadRequest(new { success = false, message = "מזהה רשות לא תקין" });

            if (yearId <= 0)
                return BadRequest(new { success = false, message = "שנה לא תקינה" });

            try
            {
                var status = await _entitlementService.GetKindergardenTeacherStatusAsync(entityId, yearId);
                return Ok(new { success = true, data = status });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }

        [HttpPost("kindergarden-teacher-sync")]
        public async Task<IActionResult> SyncKindergardenTeacher([FromBody] SyncKindergardenTeacherEntitlementsRequest request)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (!int.TryParse(session.EntityId, out int entityId))
                return BadRequest(new { success = false, message = "מזהה רשות לא תקין" });

            int? userId = int.TryParse(session.UserId, out int uid) ? uid : null;

            try
            {
                var result = await _entitlementService.SyncKindergardenTeacherAsync(entityId, userId, request);
                return Ok(new
                {
                    success = true,
                    message = $"נוספו {result.AddedCount}, בוטלו {result.CancelledCount}",
                    data = result
                });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }

        [HttpGet("{id:int}")]
        public async Task<IActionResult> GetById(int id)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            var item = await _entitlementService.GetEntitlementAsync(id);
            if (item == null)
                return NotFound(new { success = false, message = "זכאות לא נמצאה" });

            return Ok(new { success = true, data = item });
        }

        [HttpPost]
        public async Task<IActionResult> Create([FromBody] CreateEntitlementRequest request)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (!int.TryParse(session.EntityId, out int entityId))
                return BadRequest(new { success = false, message = "מזהה רשות לא תקין" });

            int? userId = int.TryParse(session.UserId, out int uid) ? uid : null;

            try
            {
                var id = await _entitlementService.CreateEntitlementAsync(entityId, userId, request);
                return Ok(new { success = true, message = "זכאות נוצרה בהצלחה", data = new { id } });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, [FromBody] UpdateEntitlementRequest request)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (!int.TryParse(session.EntityId, out int entityId))
                return BadRequest(new { success = false, message = "מזהה רשות לא תקין" });

            int? userId = int.TryParse(session.UserId, out int uid) ? uid : null;

            try
            {
                await _entitlementService.UpdateEntitlementAsync(entityId, userId, id, request);
                return Ok(new { success = true, message = "זכאות עודכנה בהצלחה" });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }

        [HttpPut("{id:int}/resolve-validity")]
        public async Task<IActionResult> ResolveValidity(int id, [FromBody] ResolveEntitlementValidityRequest request)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            int? userId = int.TryParse(session.UserId, out int uid) ? uid : null;

            try
            {
                await _entitlementService.ResolveValidityAsync(userId, id, request);
                return Ok(new { success = true, message = "הזכאות עודכנה" });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }

        [HttpPut("{id:int}/deactivate")]
        public async Task<IActionResult> Deactivate(int id)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            int? userId = int.TryParse(session.UserId, out int uid) ? uid : null;

            try
            {
                await _entitlementService.DeactivateEntitlementAsync(userId, id);
                return Ok(new { success = true, message = "זכאות בוטלה בהצלחה" });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }

        // ─── Allocation endpoints ─────────────────────────────────────────────────

        [HttpGet("{id:int}/allocations")]
        public async Task<IActionResult> GetAllocations(int id)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            try
            {
                var items = await _entitlementService.ListAllocationsAsync(id);
                return Ok(new { success = true, data = items });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }

        [HttpPost("{id:int}/allocations")]
        public async Task<IActionResult> CreateAllocation(int id, [FromBody] CreateEntitlementAllocationRequest request)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (!int.TryParse(session.EntityId, out int entityId))
                return BadRequest(new { success = false, message = "מזהה רשות לא תקין" });

            int? userId = int.TryParse(session.UserId, out int uid) ? uid : null;

            try
            {
                var allocationId = await _entitlementService.CreateAllocationAsync(entityId, userId, id, request);
                return Ok(new { success = true, message = "הקצאה נוצרה בהצלחה", data = new { id = allocationId } });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }

        [HttpPut("{id:int}/allocations/{allocationId:int}/deactivate")]
        public async Task<IActionResult> DeactivateAllocation(int id, int allocationId)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            int? userId = int.TryParse(session.UserId, out int uid) ? uid : null;

            try
            {
                await _entitlementService.DeactivateAllocationAsync(userId, allocationId);
                return Ok(new { success = true, message = "הקצאה הושבתה בהצלחה" });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }
    }
}
