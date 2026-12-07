namespace PetelAssistants.BlazorServer.DTOs
{
    public class AiChatMessageDto
    {
        public string Role { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;
    }

    public class AiChatRequest
    {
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
