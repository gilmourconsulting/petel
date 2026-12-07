namespace PetelAssistants.Api.Configuration
{
    public class AiSettings
    {
        /// <summary>When false, AI endpoints return 503.</summary>
        public bool Enabled { get; set; }

        /// <summary>
        /// Provider key: <c>OpenAICompatible</c> (default / local) or <c>Bedrock</c> (AWS).
        /// </summary>
        public string Provider { get; set; } = "OpenAICompatible";

        /// <summary>Model id or Bedrock inference profile id.</summary>
        public string Model { get; set; } = "gpt-4o-mini";

        /// <summary>OpenAI-compatible base URL (required for OpenAICompatible).</summary>
        public string Endpoint { get; set; } = string.Empty;

        /// <summary>API key for OpenAI-compatible providers. Unused for Bedrock (IAM).</summary>
        public string ApiKey { get; set; } = string.Empty;

        /// <summary>AWS region for Bedrock (e.g. il-central-1).</summary>
        public string Region { get; set; } = "il-central-1";

        public const string ProviderOpenAICompatible = "OpenAICompatible";
        public const string ProviderBedrock = "Bedrock";
    }
}
