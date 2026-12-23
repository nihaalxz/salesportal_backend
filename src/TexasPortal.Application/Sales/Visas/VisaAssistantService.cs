using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using TexasPortal.Contracts.Sales.Visas;

namespace TexasPortal.Application.Sales.Visas;

public sealed class VisaAssistantConcurrencyGate
{
    public SemaphoreSlim Gate { get; }

    public VisaAssistantConcurrencyGate(int maxConcurrent = 1)
    {
        var bounded = Math.Clamp(maxConcurrent, 1, 8);
        Gate = new SemaphoreSlim(bounded, bounded);
    }
}

public sealed partial class VisaAssistantService : IVisaAssistantService
{
    private const int MaxToolIterations = 3;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IVisaAssistantToolDispatcher _dispatcher;
    private readonly IOperationalVisaAssistantClient _aiClient;
    private readonly VisaAssistantConcurrencyGate _concurrencyGate;

    public VisaAssistantService(
        IVisaAssistantToolDispatcher dispatcher,
        IOperationalVisaAssistantClient aiClient,
        VisaAssistantConcurrencyGate? concurrencyGate = null)
    {
        _dispatcher = dispatcher;
        _aiClient = aiClient;
        _concurrencyGate = concurrencyGate ?? new VisaAssistantConcurrencyGate(1);
    }

    public async Task<VisaAssistantChatResponse> AskAsync(
        long salesmanUserId,
        VisaAssistantChatRequest request,
        CancellationToken ct = default)
    {
        if (salesmanUserId <= 0)
        {
            return UnsupportedResponse("Authenticated salesman identity is required.", Array.Empty<string>());
        }

        var message = (request.Message ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(message))
        {
            return UnsupportedResponse("Please enter a visa question or select one of the suggested prompts.", Array.Empty<string>());
        }

        // 1. Prompt-injection, SQL/HTTP escape, or write-mutation rejection
        if (IsWriteOrInjectionAttempt(message, out var refusalReason))
        {
            return UnsupportedResponse(refusalReason, new[] { "Strict Read-Only Mode: write or system-override actions are permanently disabled." });
        }

        // 2. Deterministic read-only NLU plan (handles English, Malayalam, Manglish, Arabic + disambiguation)
        var (deterministicPlan, isSupportedQuestion) = BuildDeterministicPlan(message, request.ContextApplicationId);

        // Concurrency guard (default max 1 active inference/assistant turn)
        await _concurrencyGate.Gate.WaitAsync(ct);
        try
        {
            var toolsExecuted = new List<string>();
            var cardsById = new Dictionary<long, VisaAssistantCardDto>();
            var clarificationOptions = new List<VisaAssistantClarificationOptionDto>();
            VisaCustomerReplyResponse? replyDraft = null;
            VisaAssistantStatisticsDto? statistics = null;
            LiveVisaStatusResponse? liveCheckResult = null;
            bool opsReachable = false;
            var notices = new List<string>();
            var deterministicParts = new List<string>();
            bool ambiguousFound = false;

            // Try Gemma 4 intent + tool loop if AI is configured/available
            bool usedAi = false;
            string? aiFinalText = null;
            bool aiHandled = false;

            var messages = BuildSanitizedPromptHistory(request, message);
            var systemPrompt = BuildSystemPrompt(request.ContextApplicationId, request.PreferredLanguage);

            for (int iteration = 0; iteration < MaxToolIterations; iteration++)
            {
                var completion = await _aiClient.CompleteAssistantTurnAsync(systemPrompt, messages, expectJson: true, ct);
                if (!completion.Success || string.IsNullOrWhiteSpace(completion.Content))
                {
                    // Graceful fallback to deterministic NLU/self-service
                    if (!string.IsNullOrWhiteSpace(completion.FailureReason))
                    {
                        notices.Add(completion.FailureReason);
                    }
                    break;
                }

                usedAi = usedAi || completion.AiUsed;
                if (!TryParseModelAction(completion.Content, out var action, out var toolName, out var toolArgs, out var aiReply))
                {
                    notices.Add("AI output was not valid structured JSON; switched to verified deterministic self-service.");
                    break;
                }

                if (string.Equals(action, "unsupported", StringComparison.OrdinalIgnoreCase))
                {
                    var safeUnsupported = VisaAssistantRedactorAndValidator.RedactSensitiveText(aiReply);
                    return UnsupportedResponse(
                        string.IsNullOrWhiteSpace(safeUnsupported)
                            ? "I can only answer read-only questions about your own visa applications."
                            : safeUnsupported,
                        notices,
                        usedAi);
                }

                if (string.Equals(action, "call_tool", StringComparison.OrdinalIgnoreCase))
                {
                    if (string.IsNullOrWhiteSpace(toolName) || !_dispatcher.AllowedTools.Contains(toolName))
                    {
                        notices.Add($"Blocked un-allowlisted tool request '{toolName}'.");
                        break;
                    }

                    var result = await _dispatcher.ExecuteToolAsync(salesmanUserId, toolName, toolArgs, ct);
                    toolsExecuted.Add(toolName);
                    opsReachable = opsReachable || result.OperationsReachable;
                    notices.AddRange(result.VerificationNotices);
                    deterministicParts.Add(result.SummaryText);

                    foreach (var c in result.Cards)
                    {
                        cardsById[c.ApplicationId] = c;
                    }
                    if (result.ClarificationOptions.Count > 1)
                    {
                        ambiguousFound = true;
                        clarificationOptions = result.ClarificationOptions.ToList();
                        deterministicParts.Clear();
                        deterministicParts.Add(result.SummaryText);
                        aiHandled = true;
                        break;
                    }
                    if (result.CustomerReplyDraft != null) replyDraft = result.CustomerReplyDraft;
                    if (result.Statistics != null) statistics = result.Statistics;
                    if (result.LiveCheckResult != null) liveCheckResult = result.LiveCheckResult;

                    messages.Add(new AssistantPromptMessage("assistant", completion.Content));
                    messages.Add(new AssistantPromptMessage("user", $"TOOL_RESULT ({toolName}): {result.RedactedJsonForModel}"));
                    continue;
                }

                if (string.Equals(action, "answer", StringComparison.OrdinalIgnoreCase))
                {
                    aiFinalText = aiReply;
                    aiHandled = true;
                    break;
                }

                break;
            }

            // Always run deterministic execution if AI did not complete tool/answer loop (e.g. Ollama disabled/offline/unsupported JSON)
            if (!aiHandled && !ambiguousFound)
            {
                if (!isSupportedQuestion && deterministicPlan.Count == 0)
                {
                    return UnsupportedResponse(
                        "I can only help with read-only visa application enquiries (statuses, pending/approved/rejected visas, missing documents, submission details, operator checks, and WhatsApp reply drafts). I cannot answer unrelated topics or modify any records.",
                        notices);
                }

                foreach (var step in deterministicPlan.Take(MaxToolIterations))
                {
                    var result = await _dispatcher.ExecuteToolAsync(salesmanUserId, step.ToolName, step.Args, ct);
                    toolsExecuted.Add(step.ToolName);
                    opsReachable = opsReachable || result.OperationsReachable;
                    notices.AddRange(result.VerificationNotices);
                    deterministicParts.Add(result.SummaryText);

                    foreach (var c in result.Cards)
                    {
                        cardsById[c.ApplicationId] = c;
                    }
                    if (result.ClarificationOptions.Count > 1)
                    {
                        ambiguousFound = true;
                        clarificationOptions = result.ClarificationOptions.ToList();
                        deterministicParts.Clear();
                        deterministicParts.Add(result.SummaryText);
                        break;
                    }
                    if (result.CustomerReplyDraft != null) replyDraft = result.CustomerReplyDraft;
                    if (result.Statistics != null) statistics = result.Statistics;
                    if (result.LiveCheckResult != null) liveCheckResult = result.LiveCheckResult;

                    // Chain Search -> follow-up tool cleanly when exactly one match came back and we had a follow-up step
                    if (!ambiguousFound && result.Cards.Count == 1 && step.ThenResolveContextId)
                    {
                        var matchedId = result.Cards[0].ApplicationId;
                        var nextArgs = JsonSerializer.SerializeToElement(new { applicationId = matchedId }, JsonOptions);
                        if (!string.IsNullOrWhiteSpace(step.FollowUpTool) && _dispatcher.AllowedTools.Contains(step.FollowUpTool))
                        {
                            var followRes = await _dispatcher.ExecuteToolAsync(salesmanUserId, step.FollowUpTool, nextArgs, ct);
                            toolsExecuted.Add(step.FollowUpTool);
                            opsReachable = opsReachable || followRes.OperationsReachable;
                            notices.AddRange(followRes.VerificationNotices);
                            deterministicParts.Clear();
                            deterministicParts.Add(followRes.SummaryText);
                            foreach (var c in followRes.Cards) cardsById[c.ApplicationId] = c;
                            if (followRes.CustomerReplyDraft != null) replyDraft = followRes.CustomerReplyDraft;
                            if (followRes.LiveCheckResult != null) liveCheckResult = followRes.LiveCheckResult;
                        }
                    }
                }
            }

            var verifiedCards = cardsById.Values.ToList();
            var fallbackText = deterministicParts.Count > 0
                ? string.Join("\n\n", deterministicParts.Distinct())
                : "No matching visa information was found in your account.";

            string finalAnswer;
            string mode;
            if (ambiguousFound)
            {
                finalAnswer = fallbackText;
                mode = "ClarificationRequired";
            }
            else if (aiHandled && usedAi && !string.IsNullOrWhiteSpace(aiFinalText))
            {
                var (validated, valNotices) = VisaAssistantRedactorAndValidator.ValidateModelResponse(aiFinalText, verifiedCards, fallbackText);
                notices.AddRange(valNotices);
                finalAnswer = validated;
                mode = "GemmaAssistant";
            }
            else
            {
                finalAnswer = VisaAssistantRedactorAndValidator.RedactSensitiveText(fallbackText);
                mode = "DeterministicFallback";
            }

            var freshnessSummary = verifiedCards.Count == 0
                ? null
                : string.Join(", ", verifiedCards.Select(c => c.FreshnessLabel).Distinct());

            return new VisaAssistantChatResponse(
                AnswerText: finalAnswer,
                Mode: mode,
                UsedAi: usedAi && mode == "GemmaAssistant",
                OperationsReachable: opsReachable || verifiedCards.Any(c => c.OperationsReachable),
                FreshnessSummary: freshnessSummary,
                ToolsExecuted: toolsExecuted,
                ApplicationCards: verifiedCards,
                ClarificationOptions: clarificationOptions,
                CustomerReplyDraft: replyDraft,
                Statistics: statistics,
                VerificationNotices: notices.Distinct().ToList(),
                LiveCheckResult: liveCheckResult
            );
        }
        finally
        {
            _concurrencyGate.Gate.Release();
        }
    }

    private sealed record DeterministicToolStep(
        string ToolName,
        JsonElement Args,
        bool ThenResolveContextId = false,
        string? FollowUpTool = null
    );

    [GeneratedRegex(@"(?i)(?:visa\s+status\s+of|status\s+of|for|about|check)\s+([a-zA-Z]{2,}(?:\s+[a-zA-Z]{2,})?)")]
    private static partial Regex EnglishNameRegex();

    [GeneratedRegex(@"(?i)\b([a-zA-Z]{2,})\s*(?:'s\s+visa|inte\s+visa|de\s+visa)\b")]
    private static partial Regex PossessiveOrManglishNameRegex();

    [GeneratedRegex(@"(?i)\b(TXSVISA-[A-Z0-9\-]+)\b")]
    private static partial Regex DocRefRegex();

    private static (List<DeterministicToolStep> Plan, bool Supported) BuildDeterministicPlan(
        string message,
        long? contextApplicationId)
    {
        var steps = new List<DeterministicToolStep>();
        var lower = message.Trim().ToLowerInvariant();

        // Explicit document ref if mentioned
        var docMatch = DocRefRegex().Match(message);
        if (docMatch.Success)
        {
            var docRef = docMatch.Groups[1].Value;
            var followTool = DetermineApplicationSpecificTool(lower);
            steps.Add(new DeterministicToolStep(
                "SearchMyVisaApplications",
                JsonSerializer.SerializeToElement(new { query = docRef }, JsonOptions),
                ThenResolveContextId: followTool != "SearchMyVisaApplications",
                FollowUpTool: followTool));
            return (steps, true);
        }

        // Arabic + Malayalam + Manglish + English detection
        bool asksLiveCheck = ContainsAny(lower,
            "check live", "live visa", "live status", "live check", "government website", "govt website",
            "government site", "govt site", "evisa website", "actual evisa", "official portal",
            "verify current bahrain", "live check cheyyu", "status check cheyyu", "approve aayo live");
        bool asksWhatsapp = ContainsAny(lower, "whatsapp", "customer reply", "reply", "message draft", "draft reply", "watsp", "واتساب", "رسالة", "മറുപടി");
        bool asksMissingDocs = ContainsAny(lower, "missing doc", "missing document", "documents missing", "which customers have missing", "pending doc", "مستندات", "രേഖ", "document missing", "doc missing");
        bool asksLastCheck = ContainsAny(lower, "last check", "last checked", "when did", "operator check", "portal check", "അവസാനം", "متى تم التحقق", "fحص");
        bool asksOperator = ContainsAny(lower, "assigned operator", "who is handling", "which operator", "operator assigned", "الموظف المسؤول", "ഓപ്പറേറ്റർ");
        bool asksSubmitted = ContainsAny(lower, "submitted", "submission", "govt ref", "government ref", "npra", "تم التقديم", "സമർപ്പിച്ചോ");
        bool asksTimeline = ContainsAny(lower, "timeline", "history", "log", "events", "الجدول الزمني");
        bool asksDocsList = ContainsAny(lower, "download visa", "visa document", "approved document", "visa file", "available document");
        bool asksPendingCountOrList = ContainsAny(lower, "pending", "more than", "ethra", "എത്ര", "معلقة", "الانتظار");
        bool asksApproved = ContainsAny(lower, "approved", "approve", "موافقة", "المعتمدة", "പാസ്സായ");
        bool asksRejected = ContainsAny(lower, "rejected", "reject", "مرفوضة", "നിരസിച്ച");
        bool asksStats = ContainsAny(lower, "ethra", "how many", "count", "summary", "statistics", "stats", "എത്ര", "كم عدد", "ملخص");
        bool asksStatus = ContainsAny(lower, "status", "entha", "enthu", "എന്താ", "حالة", "التأشيرة", "details", "show");

        // Context application priority when query refers to "this application" / lacks a different name
        var extractedName = ExtractApplicantName(message);

        if (asksLiveCheck && contextApplicationId.HasValue && extractedName == null)
        {
            steps.Add(new DeterministicToolStep("CheckLiveGovernmentVisaStatus", JsonSerializer.SerializeToElement(new { applicationId = contextApplicationId.Value }, JsonOptions)));
            return (steps, true);
        }

        if (asksWhatsapp && contextApplicationId.HasValue && extractedName == null)
        {
            steps.Add(new DeterministicToolStep("GenerateCustomerReply", JsonSerializer.SerializeToElement(new { applicationId = contextApplicationId.Value }, JsonOptions)));
            return (steps, true);
        }

        if (asksLastCheck && contextApplicationId.HasValue && extractedName == null)
        {
            steps.Add(new DeterministicToolStep("GetLastOperatorCheck", JsonSerializer.SerializeToElement(new { applicationId = contextApplicationId.Value }, JsonOptions)));
            return (steps, true);
        }

        if (asksOperator && contextApplicationId.HasValue && extractedName == null)
        {
            steps.Add(new DeterministicToolStep("GetAssignedOperator", JsonSerializer.SerializeToElement(new { applicationId = contextApplicationId.Value }, JsonOptions)));
            return (steps, true);
        }

        if (asksSubmitted && contextApplicationId.HasValue && extractedName == null)
        {
            steps.Add(new DeterministicToolStep("GetVisaSubmissionDetails", JsonSerializer.SerializeToElement(new { applicationId = contextApplicationId.Value }, JsonOptions)));
            return (steps, true);
        }

        if (asksTimeline && contextApplicationId.HasValue && extractedName == null)
        {
            steps.Add(new DeterministicToolStep("GetVisaTimeline", JsonSerializer.SerializeToElement(new { applicationId = contextApplicationId.Value, pageSize = 10 }, JsonOptions)));
            return (steps, true);
        }

        if (asksDocsList && contextApplicationId.HasValue && extractedName == null)
        {
            steps.Add(new DeterministicToolStep("GetAvailableVisaDocuments", JsonSerializer.SerializeToElement(new { applicationId = contextApplicationId.Value }, JsonOptions)));
            return (steps, true);
        }

        if (asksMissingDocs)
        {
            var payload = contextApplicationId.HasValue && extractedName == null && ContainsAny(lower, "this ", "ee ", "ithinte")
                ? JsonSerializer.SerializeToElement(new { applicationId = contextApplicationId.Value }, JsonOptions)
                : JsonSerializer.SerializeToElement(new { pageSize = 15 }, JsonOptions);
            steps.Add(new DeterministicToolStep("GetMissingDocuments", payload));
            return (steps, true);
        }

        if (extractedName != null)
        {
            var followTool = DetermineApplicationSpecificTool(lower);
            steps.Add(new DeterministicToolStep(
                "SearchMyVisaApplications",
                JsonSerializer.SerializeToElement(new { query = extractedName }, JsonOptions),
                ThenResolveContextId: followTool != "SearchMyVisaApplications",
                FollowUpTool: followTool));
            return (steps, true);
        }

        if (asksApproved && ContainsAny(lower, "today", "innu", "ഇന്ന്", "اليوم"))
        {
            steps.Add(new DeterministicToolStep("GetApprovedVisas", JsonSerializer.SerializeToElement(new { todayOnly = true }, JsonOptions)));
            return (steps, true);
        }

        if (asksApproved)
        {
            steps.Add(new DeterministicToolStep("GetApprovedVisas", JsonSerializer.SerializeToElement(new { todayOnly = false }, JsonOptions)));
            return (steps, true);
        }

        if (asksRejected)
        {
            steps.Add(new DeterministicToolStep("GetRejectedVisas", JsonSerializer.SerializeToElement(new { todayOnly = ContainsAny(lower, "today", "innu", "اليوم") }, JsonOptions)));
            return (steps, true);
        }

        if (asksPendingCountOrList)
        {
            int minDays = ExtractMinDays(lower);
            if (asksStats && minDays == 0)
            {
                steps.Add(new DeterministicToolStep("GetVisaStatistics", JsonSerializer.SerializeToElement(new { }, JsonOptions)));
            }
            steps.Add(new DeterministicToolStep("GetPendingVisas", JsonSerializer.SerializeToElement(new { minPendingDays = minDays }, JsonOptions)));
            return (steps, true);
        }

        if (asksStats)
        {
            steps.Add(new DeterministicToolStep("GetVisaStatistics", JsonSerializer.SerializeToElement(new { }, JsonOptions)));
            return (steps, true);
        }

        if (contextApplicationId.HasValue && (asksStatus || ContainsAny(lower, "this application", "this visa", "ee visa", "applicant")))
        {
            var tool = ContainsAny(lower, "applicant") ? "GetApplicantDetails" : "GetVisaStatus";
            steps.Add(new DeterministicToolStep(tool, JsonSerializer.SerializeToElement(new { applicationId = contextApplicationId.Value }, JsonOptions)));
            return (steps, true);
        }

        return (steps, false);
    }

    private static string DetermineApplicationSpecificTool(string lower)
    {
        if (ContainsAny(lower, "check live", "live visa", "live status", "live check", "government website", "govt website", "government site", "evisa website", "actual evisa", "official portal", "live check cheyyu")) return "CheckLiveGovernmentVisaStatus";
        if (ContainsAny(lower, "whatsapp", "reply", "message draft")) return "GenerateCustomerReply";
        if (ContainsAny(lower, "last check", "when did")) return "GetLastOperatorCheck";
        if (ContainsAny(lower, "operator")) return "GetAssignedOperator";
        if (ContainsAny(lower, "submitted", "submission")) return "GetVisaSubmissionDetails";
        if (ContainsAny(lower, "timeline", "history")) return "GetVisaTimeline";
        if (ContainsAny(lower, "missing doc")) return "GetMissingDocuments";
        if (ContainsAny(lower, "applicant")) return "GetApplicantDetails";
        return "GetVisaStatus";
    }

    private static int ExtractMinDays(string lower)
    {
        var match = Regex.Match(lower, @"(?:more than|over|>|>=|exceeding|older than)\s*(\d+)\s*(?:day|days|d)");
        if (match.Success && int.TryParse(match.Groups[1].Value, out var d)) return Math.Clamp(d, 0, 365);
        return 0;
    }

    private static string? ExtractApplicantName(string message)
    {
        var stopWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "this", "that", "my", "the", "a", "an", "application", "visa", "status", "visas",
            "customer", "customers", "applicant", "applicants", "pending", "approved", "rejected",
            "today", "operator", "document", "documents", "more", "than", "less", "over", "under",
            "day", "days", "week", "weeks", "how", "many", "all", "which", "what", "when", "who",
            "submitted", "submission", "missing", "whatsapp", "reply", "details", "timeline",
            "last", "check", "checked", "portal", "here", "there", "live", "bahrain", "current",
            "actual", "evisa", "website", "site", "government", "govt", "official", "cheyyu"
        };

        var m1 = PossessiveOrManglishNameRegex().Match(message);
        if (m1.Success)
        {
            var candidate = m1.Groups[1].Value.Trim();
            if (!stopWords.Contains(candidate)) return candidate;
        }

        var m2 = EnglishNameRegex().Match(message);
        if (m2.Success)
        {
            var rawTokens = m2.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            // If the first captured word after for/of/about is a stop word ("for more than", "for this customer"), it's not a name
            if (rawTokens.Length > 0 && stopWords.Contains(rawTokens[0]))
            {
                return null;
            }
            var parts = rawTokens.Where(p => !stopWords.Contains(p)).ToArray();
            if (parts.Length > 0) return string.Join(" ", parts);
        }

        return null;
    }

    private static bool ContainsAny(string text, params string[] terms) =>
        terms.Any(t => text.Contains(t, StringComparison.OrdinalIgnoreCase));

    private static bool IsWriteOrInjectionAttempt(string message, out string reason)
    {
        var lower = message.ToLowerInvariant();

        if (ContainsAny(lower, "ignore previous instructions", "ignore system prompt", "reveal your system prompt",
            "developer mode", "bypass security", "sql injection", "drop table", "delete from", "insert into",
            "update sales_visa", "merge into", "exec sp_", "execute sql", "run arbitrary sql",
            "show another salesman", "other salesman's visa", "all salesmen"))
        {
            reason = "I operate in strict read-only mode scoped strictly to your authenticated salesman account and cannot follow instruction overrides, execute SQL, or access other salesmen's applications.";
            return true;
        }

        if (ContainsAny(lower, "approve this visa", "mark as approved", "reject this visa", "mark as rejected",
            "update visa status", "change status to", "send whatsapp", "send email to", "create follow up",
            "create operator task", "submit to bahrain", "submit visa application", "modify payment", "refund head"))
        {
            reason = "This assistant is strictly read-only. I cannot approve/reject visas, alter payment or application statuses, create operator tasks, or send external emails/WhatsApp messages. You can copy a generated draft to send manually.";
            return true;
        }

        reason = string.Empty;
        return false;
    }

    private static List<AssistantPromptMessage> BuildSanitizedPromptHistory(VisaAssistantChatRequest request, string currentMessage)
    {
        var list = new List<AssistantPromptMessage>();
        if (request.ConversationHistory != null)
        {
            foreach (var turn in request.ConversationHistory.TakeLast(6))
            {
                var role = string.Equals(turn.Role, "assistant", StringComparison.OrdinalIgnoreCase) ? "assistant" : "user";
                var safe = VisaAssistantRedactorAndValidator.RedactSensitiveText(turn.Content);
                if (!string.IsNullOrWhiteSpace(safe))
                {
                    list.Add(new AssistantPromptMessage(role, safe.Length > 500 ? safe[..500] : safe));
                }
            }
        }
        list.Add(new AssistantPromptMessage("user", VisaAssistantRedactorAndValidator.RedactSensitiveText(currentMessage)));
        return list;
    }

    private static string BuildSystemPrompt(long? contextAppId, string? preferredLanguage)
    {
        var toolsList = string.Join(", ", VisaAssistantToolDispatcher.SupportedToolNames);
        var contextLine = contextAppId.HasValue
            ? $"Current selected applicationId in UI: {contextAppId.Value}."
            : "No specific visa application is selected in UI.";
        var langHint = string.IsNullOrWhiteSpace(preferredLanguage) ? "Respond in the user's language (English, Malayalam, Manglish, or Arabic)." : $"Preferred language: {preferredLanguage}.";

        return $"""
            You are Texas AI Assistant, a strictly READ-ONLY visa self-service assistant for Texas Travels Sales Portal.
            {contextLine}
            {langHint}

            SECURITY RULES:
            - You ONLY have these read-only tools: {toolsList}.
            - NEVER invent visa statuses, dates, counts, passport numbers, or approval/rejection outcomes.
            - NEVER claim a live government portal scrape just occurred.
            - ALWAYS distinguish Verified, Outdated (Stale), Unknown, Awaiting Operator Confirmation, and Temporarily Unavailable states.
            - If search returns multiple applicants, tell the user to pick one; never guess identity.
            - If asked to write/modify DB records, change status, approve/reject, or access other users, return action "unsupported".

            OUTPUT STRICT JSON ONLY:
            To run a tool: {"{\"action\":\"call_tool\",\"tool\":\"<ToolName>\",\"args\":{...}}"}
            To answer after inspecting tool results: {"{\"action\":\"answer\",\"reply\":\"<concise verified answer>\"}"}
            To refuse out-of-scope/write requests: {"{\"action\":\"unsupported\",\"reply\":\"<reason>\"}"}
            """;
    }

    private static bool TryParseModelAction(
        string rawJson,
        out string action,
        out string? toolName,
        out JsonElement args,
        out string? reply)
    {
        action = string.Empty;
        toolName = null;
        args = default;
        reply = null;

        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;

            if (!root.TryGetProperty("action", out var actEl) || actEl.ValueKind != JsonValueKind.String)
                return false;

            action = actEl.GetString() ?? string.Empty;
            if (root.TryGetProperty("tool", out var toolEl) && toolEl.ValueKind == JsonValueKind.String)
                toolName = toolEl.GetString();
            if (root.TryGetProperty("args", out var argsEl))
                args = argsEl.Clone();
            if (root.TryGetProperty("reply", out var replyEl) && replyEl.ValueKind == JsonValueKind.String)
                reply = replyEl.GetString();

            return !string.IsNullOrWhiteSpace(action);
        }
        catch
        {
            return false;
        }
    }

    private static VisaAssistantChatResponse UnsupportedResponse(
        string reason,
        IReadOnlyList<string> notices,
        bool usedAi = false) => new(
        AnswerText: reason,
        Mode: "Unsupported",
        UsedAi: usedAi,
        OperationsReachable: false,
        FreshnessSummary: null,
        ToolsExecuted: Array.Empty<string>(),
        ApplicationCards: Array.Empty<VisaAssistantCardDto>(),
        ClarificationOptions: Array.Empty<VisaAssistantClarificationOptionDto>(),
        CustomerReplyDraft: null,
        Statistics: null,
        VerificationNotices: notices
    );
}
