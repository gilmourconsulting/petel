using System.ComponentModel;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using PetelAssistants.Api.Configuration;
using PetelAssistants.Api.DTOs;

namespace PetelAssistants.Api.Services.Ai
{
    public class AiChatService
    {
        private const string SystemPrompt = """
            אתה עוזר AI למערכת PetelAssistants לניהול סייעות וגננות ברשות מקומית.
            ענה תמיד בעברית, בקצרה ובבהירות.
            השתמש בכלים (tools) לשליפת נתונים אמיתיים מהמערכת — אל תמציא מספרים.
            מונחים:
            - סייעת / גננת: עובדת חינוך במערכת
            - זכאות: אישור העסקה לשנת לימודים
            - הקצאה: שיוך אדם לזכאות
            - משכורת: רשומת שכר לפי חודש לועזי
            - מחלקה: קוד מחלקת שכר בקובץ השכר (ממופה לסוג סייעת)
            - גרעון: כאשר סכום השכר בפועל גבוה מהתקציב (חריגה חיובית)
            - גן: מוסד מסוג kindergarten
            - תשלום לגנים: אותות תשלום/הכרה במיתר (מוכרים) לפי סמל מוסד וחודש
            אם הכלי מחזיר רשימה ריקה או הודעת חוסר נתונים — ציין זאת במפורש.
            אל תחשוף מזהי מערכת פנימיים שלא נחוצים למשתמש.
            """;

        private readonly AiChatClientFactory _factory;
        private readonly AiDomainQueryService _queries;
        private readonly AiSettings _settings;
        private readonly ILogger<AiChatService> _logger;

        public AiChatService(
            AiChatClientFactory factory,
            AiDomainQueryService queries,
            IOptions<AiSettings> settings,
            ILogger<AiChatService> logger)
        {
            _factory = factory;
            _queries = queries;
            _settings = settings.Value;
            _logger = logger;
        }

        public bool IsEnabled => _settings.Enabled;

        public async Task<AiChatResponseDto> ChatAsync(
            IReadOnlyList<AiChatMessageDto> messages,
            CancellationToken cancellationToken = default)
        {
            if (!_settings.Enabled)
                throw new InvalidOperationException("AI is disabled.");

            var chatClient = _factory.Create();
            var usedTools = new List<string>();
            var toolsHost = new AiTools(_queries, usedTools);

            var tools = new List<AITool>
            {
                AIFunctionFactory.Create(
                    toolsHost.FindPaidWithoutAllocationAsync,
                    "find_paid_without_allocation",
                    "מציג עובדים שקיבלו משכורת בחודש נתון אך אין להם הקצאה. לסינון גננות השאר kindergartenTeachersOnly=true."),
                AIFunctionFactory.Create(
                    toolsHost.DepartmentBudgetDeficitAsync,
                    "department_budget_deficit",
                    "מדרג מחלקות שכר לפי גרעון (שכר מול תקציב) נכון להיום / שנה נוכחית."),
                AIFunctionFactory.Create(
                    toolsHost.InstitutionsWithoutPaymentAsync,
                    "institutions_without_payment",
                    "מציג גנים שלא קיבלו תשלום/הכרה במיתר (מוכרים) בחודש לועזי נתון.")
            };

            var chatMessages = new List<ChatMessage>
            {
                new(ChatRole.System, SystemPrompt)
            };

            foreach (var msg in messages)
            {
                var role = (msg.Role ?? string.Empty).Trim().ToLowerInvariant();
                if (role is "system")
                    continue;

                chatMessages.Add(new ChatMessage(
                    role is "assistant" ? ChatRole.Assistant : ChatRole.User,
                    msg.Content ?? string.Empty));
            }

            if (chatMessages.Count < 2)
                throw new ArgumentException("נדרשת לפחות הודעת משתמש אחת.");

            var options = new ChatOptions
            {
                Tools = tools,
                Temperature = 0.2f,
                // Groq free tier allows 8k tokens per minute and reserves the reasoning
                // budget up front. gpt-oss defaults to medium (~8k), which rejects the
                // request before the model runs.
                MaxOutputTokens = 512,
                Reasoning = new ReasoningOptions
                {
                    Effort = (_settings.Model ?? string.Empty).Contains("gpt-oss", StringComparison.OrdinalIgnoreCase)
                        ? ReasoningEffort.Low
                        : ReasoningEffort.None
                }
            };

            _logger.LogInformation("AI chat request with {Count} user/assistant messages", chatMessages.Count - 1);

            var response = await chatClient.GetResponseAsync(chatMessages, options, cancellationToken);
            var reply = response.Text?.Trim() ?? string.Empty;

            return new AiChatResponseDto
            {
                Reply = string.IsNullOrEmpty(reply) ? "לא התקבלה תשובה מהמודל." : reply,
                UsedTools = usedTools.Distinct(StringComparer.Ordinal).ToList()
            };
        }

        private sealed class AiTools
        {
            private readonly AiDomainQueryService _queries;
            private readonly List<string> _usedTools;

            public AiTools(AiDomainQueryService queries, List<string> usedTools)
            {
                _queries = queries;
                _usedTools = usedTools;
            }

            [Description("מציג עובדים שקיבלו משכורת בחודש נתון אך אין להם הקצאה. לסינון גננות השאר kindergartenTeachersOnly=true.")]
            public Task<string> FindPaidWithoutAllocationAsync(
                [Description("שנה לועזית, למשל 2026")] int year,
                [Description("חודש לועזי 1-12")] int month,
                [Description("האם לסנן לגננות בלבד לפי מיפוי מחלקות שכר")] bool kindergartenTeachersOnly = true,
                CancellationToken cancellationToken = default)
            {
                _usedTools.Add("find_paid_without_allocation");
                return _queries.FindPaidWithoutAllocationAsync(year, month, kindergartenTeachersOnly, cancellationToken);
            }

            [Description("מדרג מחלקות שכר לפי גרעון (שכר מול תקציב) נכון להיום / שנה נוכחית.")]
            public Task<string> DepartmentBudgetDeficitAsync(CancellationToken cancellationToken = default)
            {
                _usedTools.Add("department_budget_deficit");
                return _queries.DepartmentBudgetDeficitAsync(cancellationToken);
            }

            [Description("מציג גנים שלא קיבלו תשלום/הכרה במיתר (מוכרים) בחודש לועזי נתון.")]
            public Task<string> InstitutionsWithoutPaymentAsync(
                [Description("שנה לועזית, למשל 2026")] int year,
                [Description("חודש לועזי 1-12")] int month,
                CancellationToken cancellationToken = default)
            {
                _usedTools.Add("institutions_without_payment");
                return _queries.InstitutionsWithoutPaymentAsync(year, month, cancellationToken);
            }
        }
    }
}
