using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Petel.Core.Controllers;
using Petel.Core.Session;
using PetelAssistants.Api.Configuration;
using PetelAssistants.Api.DTOs;
using PetelAssistants.Api.Services.Ai;

namespace PetelAssistants.Api.Controllers
{
    [ApiController]
    [Route("api/ai")]
    public class AiChatController : BaseController
    {
        private readonly AiChatService _chatService;
        private readonly AiSettings _settings;

        public AiChatController(
            AiChatService chatService,
            IOptions<AiSettings> settings,
            UserSessionService sessionService,
            ILogger<AiChatController> logger)
            : base(sessionService, logger)
        {
            _chatService = chatService;
            _settings = settings.Value;
        }

        [HttpGet("suggested-prompts")]
        public IActionResult GetSuggestedPrompts()
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            return Ok(new
            {
                success = true,
                data = new AiSuggestedPromptsDto
                {
                    Prompts = AiSuggestedPrompts.All.ToList()
                }
            });
        }

        [HttpPost("chat")]
        public async Task<IActionResult> Chat([FromBody] AiChatRequest request, CancellationToken cancellationToken)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (!_settings.Enabled)
                return StatusCode(StatusCodes.Status503ServiceUnavailable,
                    new { success = false, message = "שירות ה-AI אינו מופעל" });

            if (request?.Messages == null || request.Messages.Count == 0)
                return BadRequest(new { success = false, message = "נדרשת לפחות הודעה אחת" });

            try
            {
                var result = await _chatService.ChatAsync(request.Messages, cancellationToken);
                return Ok(new { success = true, data = result });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                _logger.LogWarning(ex, "AI chat configuration error");
                return StatusCode(StatusCodes.Status503ServiceUnavailable,
                    new { success = false, message = "שירות ה-AI אינו מוגדר כראוי" });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AI chat failed");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    new { success = false, message = "שגיאה בעיבוד בקשת ה-AI" });
            }
        }
    }
}
