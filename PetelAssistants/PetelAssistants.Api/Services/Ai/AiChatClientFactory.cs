using Amazon;
using Amazon.BedrockRuntime;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OpenAI;
using PetelAssistants.Api.Configuration;
using System.ClientModel;

namespace PetelAssistants.Api.Services.Ai
{
    /// <summary>
    /// Builds a provider-agnostic <see cref="IChatClient"/> from <see cref="AiSettings"/>.
    /// </summary>
    public class AiChatClientFactory
    {
        private readonly AiSettings _settings;
        private readonly ILogger<AiChatClientFactory> _logger;

        public AiChatClientFactory(IOptions<AiSettings> settings, ILogger<AiChatClientFactory> logger)
        {
            _settings = settings.Value;
            _logger = logger;
        }

        public IChatClient Create()
        {
            if (!_settings.Enabled)
                throw new InvalidOperationException("AI is disabled (AiSettings:Enabled=false).");

            var provider = (_settings.Provider ?? string.Empty).Trim();
            IChatClient inner = provider.Equals(AiSettings.ProviderBedrock, StringComparison.OrdinalIgnoreCase)
                ? CreateBedrockClient()
                : CreateOpenAICompatibleClient();

            return new ChatClientBuilder(inner)
                .UseFunctionInvocation()
                .Build();
        }

        private IChatClient CreateOpenAICompatibleClient()
        {
            if (string.IsNullOrWhiteSpace(_settings.ApiKey))
                throw new InvalidOperationException("AiSettings:ApiKey is required for OpenAICompatible.");

            if (string.IsNullOrWhiteSpace(_settings.Model))
                throw new InvalidOperationException("AiSettings:Model is required.");

            OpenAIClient client;
            if (!string.IsNullOrWhiteSpace(_settings.Endpoint))
            {
                // The SDK appends "chat/completions". Keep only the API root
                // (e.g. https://api.groq.com/openai/v1), even if config includes the operation path.
                var endpoint = NormalizeOpenAiEndpoint(_settings.Endpoint);
                var options = new OpenAIClientOptions { Endpoint = endpoint };
                client = new OpenAIClient(new ApiKeyCredential(_settings.ApiKey), options);
                _logger.LogInformation(
                    "AI chat client: OpenAICompatible model={Model} endpoint={Endpoint}",
                    _settings.Model,
                    endpoint);
            }
            else
            {
                client = new OpenAIClient(_settings.ApiKey);
                _logger.LogInformation("AI chat client: OpenAICompatible model={Model} endpoint=default", _settings.Model);
            }
            return client.GetChatClient(_settings.Model).AsIChatClient();
        }

        private static Uri NormalizeOpenAiEndpoint(string endpoint)
        {
            var trimmed = endpoint.Trim().TrimEnd('/');
            const string operation = "/chat/completions";
            if (trimmed.EndsWith(operation, StringComparison.OrdinalIgnoreCase))
                trimmed = trimmed[..^operation.Length].TrimEnd('/');

            // Groq serves chat at /openai/v1. https://api.groq.com/v1 is a 404.
            if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
                && uri.Host.Equals("api.groq.com", StringComparison.OrdinalIgnoreCase))
            {
                return new Uri("https://api.groq.com/openai/v1/");
            }

            return new Uri(trimmed + "/");
        }

        private IChatClient CreateBedrockClient()
        {
            if (string.IsNullOrWhiteSpace(_settings.Model))
                throw new InvalidOperationException("AiSettings:Model (Bedrock model / inference profile id) is required.");

            var regionName = string.IsNullOrWhiteSpace(_settings.Region) ? "il-central-1" : _settings.Region;
            var region = RegionEndpoint.GetBySystemName(regionName);
            var runtime = new AmazonBedrockRuntimeClient(region);

            _logger.LogInformation("AI chat client: Bedrock region={Region} model={Model}", regionName, _settings.Model);
            return runtime.AsIChatClient(_settings.Model);
        }
    }
}
