using System.ComponentModel.DataAnnotations;

namespace PetelAssistants.Api.DTOs
{
    public class AiChatMessageDto
    {
        [Required]
        public string Role { get; set; } = string.Empty;

        [Required]
        public string Content { get; set; } = string.Empty;
    }

    public class AiChatRequest
    {
        [Required]
        [MinLength(1)]
        public List<AiChatMessageDto> Messages { get; set; } = new();
    }

    public class AiChatResponseDto
    {
        public string Reply { get; set; } = string.Empty;
        public List<string> UsedTools { get; set; } = new();
    }

    public class AiSuggestedPromptsDto
    {
        public List<string> Prompts { get; set; } = new();
    }
}
