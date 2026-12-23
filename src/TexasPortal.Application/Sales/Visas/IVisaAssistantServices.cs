using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TexasPortal.Contracts.Sales.Visas;

namespace TexasPortal.Application.Sales.Visas;

public sealed record AssistantPromptMessage(
    string Role,
    string Content
);

public sealed record OperationalAiCompletionResult(
    bool Success,
    bool AiUsed,
    string ModelUsed,
    string Content,
    string? FailureReason,
    long LatencyMs
);

public interface IOperationalVisaAssistantClient
{
    Task<OperationalAiCompletionResult> CompleteAssistantTurnAsync(
        string systemPrompt,
        IReadOnlyList<AssistantPromptMessage> messages,
        bool expectJson = true,
        CancellationToken ct = default);
}

public sealed record VisaAssistantToolResult(
    bool Success,
    string ToolName,
    string SummaryText,
    string RedactedJsonForModel,
    IReadOnlyList<VisaAssistantCardDto> Cards,
    IReadOnlyList<VisaAssistantClarificationOptionDto> ClarificationOptions,
    VisaCustomerReplyResponse? CustomerReplyDraft,
    VisaAssistantStatisticsDto? Statistics,
    bool OperationsReachable,
    IReadOnlyList<string> VerificationNotices,
    string? ErrorMessage = null,
    LiveVisaStatusResponse? LiveCheckResult = null
);

public interface IVisaAssistantToolDispatcher
{
    IReadOnlySet<string> AllowedTools { get; }

    Task<VisaAssistantToolResult> ExecuteToolAsync(
        long salesmanUserId,
        string toolName,
        JsonElement arguments,
        CancellationToken ct = default);
}

public interface IVisaAssistantService
{
    Task<VisaAssistantChatResponse> AskAsync(
        long salesmanUserId,
        VisaAssistantChatRequest request,
        CancellationToken ct = default);
}
