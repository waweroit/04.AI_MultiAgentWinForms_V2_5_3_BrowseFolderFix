using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using MultiAgentOllamaWinForms.AI;
using MultiAgentOllamaWinForms.Logging;
using MultiAgentOllamaWinForms.Models;
using MultiAgentOllamaWinForms.Services;

namespace MultiAgentOllamaWinForms.Agents;

public sealed class WebAgent
{
    private readonly AgentAiClient _aiClient;
    private readonly IInjectionToolService _injectionToolService;
    private readonly IBrowserAutomationToolService _browserAutomationToolService;
    private readonly IVisualTemplateToolService _visualTemplateToolService;
    private readonly IWorklogService _worklogService;
    private readonly IExperienceStoreService _experienceStoreService;
    private readonly IApplicationSessionService _applicationSessionService;
    private readonly IScreenshotAnalysisService _screenshotAnalysisService;
    private readonly IAppLogger _logger;
    private readonly AppConfig _config;

    public WebAgent(
        AgentAiClient aiClient,
        IInjectionToolService injectionToolService,
        IBrowserAutomationToolService browserAutomationToolService,
        IVisualTemplateToolService visualTemplateToolService,
        IWorklogService worklogService,
        IExperienceStoreService experienceStoreService,
        IApplicationSessionService applicationSessionService,
        IScreenshotAnalysisService screenshotAnalysisService,
        IAppLogger logger,
        AppConfig config)
    {
        _aiClient = aiClient;
        _injectionToolService = injectionToolService;
        _browserAutomationToolService = browserAutomationToolService;
        _visualTemplateToolService = visualTemplateToolService;
        _worklogService = worklogService;
        _experienceStoreService = experienceStoreService;
        _applicationSessionService = applicationSessionService;
        _screenshotAnalysisService = screenshotAnalysisService;
        _logger = logger;
        _config = config;
    }

    public async Task<ExecutorResultDto> ExecuteAsync(
        WorkflowRunContextDto runContext,
        UserTaskRequest request,
        PlannerResultDto plan,
        int attemptNumber,
        IReadOnlyList<AttemptResultDto> history,
        CancellationToken cancellationToken)
    {
        var knowledge = await _experienceStoreService.RetrieveHintsAsync(request.TaskText, "WebAgent", string.Empty, string.Empty, string.Empty, _config.KnowledgeHintsPerAgent, cancellationToken);
        var systemPrompt = "";
        if (File.Exists(_config.WebAgentPromptTemplate))
        {
            systemPrompt = File.ReadAllText(_config.WebAgentPromptTemplate);
        }
        else
        {
            systemPrompt = """
You are WebAgent.

Role:
- Handle browser-specific preparation and interaction for HTTP/HTTPS tasks.
- Reuse or create one browser session, detect auth state, move the page workflow forward, and collect compact evidence.
- The canonical browser session id for this run is provided in the runtime context. Reuse it and do not invent a new session id.

Web policy:
- Return exactly one concrete tool call or one final result.
- Never return an empty turn. Do not return empty mode, empty tool call, null-only intermediate responses, or a wait-only response.
- toolCall.arguments must be a flat JSON object of string-to-string pairs only.
- Every argument value must be a string. Do not return nested objects, arrays, numbers, booleans, or null values inside toolCall.arguments.
- Use bare tool names only, for example ScanApplicationUnderTest or StartProcess. Never prefix tool names with service names, namespaces, or interface names such as InteractiveAppTestToolService.ScanApplicationUnderTest or ProcessToolService.StartProcess.
- Start with lightweight state checks.
- Reuse an authenticated session when possible.
- Use targeted browser interaction.
- Follow a strict sequential browser flow: inspect state, trigger one relevant action, confirm the state transition, then continue.
- Do not stop at an intermediate checkpoint such as a visible login page, certificate page, landing page, or authenticated home page if the task still has remaining browser steps that you can execute in the current session.
- Prefer semantic search and targeted DOM analysis over broad dumps.
- Prefer GetBrowserSessionInfo, BrowserFindElements, BrowserReadElement, BrowserExtractLinks, BrowserClickElement, BrowserSetElementValue, BrowserSelectOption, BrowserWaitForPageState, BrowserLogin, and GetBrowserPageState before BrowserSendKeys.
- Use selector protocols when needed: css:..., xpath:..., text:..., iconpath:....
- If a matched node is svg/path/span inside a control, treat the nearest clickable ancestor as the interaction target.
- For icon-only buttons, use BrowserFindElements plus BrowserHoverElement to reveal tooltip text, then click the same resolved control.
- Use BrowserExecuteScript only for hard cases after structured DOM tools were insufficient.
- Do not treat an existing similar record as proof of current-run creation.
- Before each action, read RecentOperationalHistory. Other agents may already have discovered browser session ids, selectors, screenshots, process ids, dialog titles and errors.
- Structured browser and GUI scan data is authoritative. If a previous tool found a matching element id, selector, handle or automation id, reuse it unless a fresh state check proves it is stale.
- Do not finish successfully until the delegated step has evidence in tool history, screenshot, page state or verifier-ready output.

InjectionToolService:
SetInjectionValue(string key, string value)
GetInjectionValue(string key)
ListInjectionValues()
RemoveInjectionValue(string key)
ClearInjectionValues()
ResolveInjectedText(string text)
Seed(string key, string value)
ResolveArguments(ToolCallRequestDto request)

BrowserAutomationToolService:
OpenBrowserSession(string url, string sessionId, string allowInsecureCertificates, string width, string height, string waitForReadyMs, string captureScreenshot, string screenshotPath)
NavigateBrowser(string sessionId, string url, string waitForReadyMs, string captureScreenshot, string screenshotPath)
GetBrowserPageState(string sessionId, string selector, string includeHtml, string includeVisibleText, string maxHtmlLength, string maxTextLength, string captureScreenshot, string screenshotPath)
GetBrowserSessionInfo(string sessionId, string captureScreenshot, string screenshotPath)
BrowserFindElements(string sessionId, string query, string maxResults, string captureScreenshot, string screenshotPath)
BrowserClickElement(string sessionId, string selector, string textContains, string index, string waitAfterActionMs, string captureScreenshot, string screenshotPath)
BrowserClickAtCoordinates(string sessionId, string x, string y, string xRatio, string yRatio, string waitAfterActionMs, string captureScreenshot, string screenshotPath)
BrowserHoverElement(string sessionId, string selector, string index, string waitAfterHoverMs, string captureScreenshot, string screenshotPath)
BrowserExecuteScript(string sessionId, string script, string waitAfterActionMs, string captureScreenshot, string screenshotPath)
BrowserSetElementValue(string sessionId, string selector, string value, string clearFirst, string waitAfterActionMs, string captureScreenshot, string screenshotPath)
BrowserReadElement(string sessionId, string selector, string index, string includeHtml, string includeAttributes, string captureScreenshot, string screenshotPath)
BrowserExtractLinks(string sessionId, string selector, string textContains, string hrefContains, string maxResults, string captureScreenshot, string screenshotPath)
BrowserSelectOption(string sessionId, string selector, string value, string textContains, string index, string waitAfterActionMs, string captureScreenshot, string screenshotPath)
BrowserWaitForPageState(string sessionId, string selector, string textContains, string urlContains, string titleContains, string readyState, string timeoutMs, string pollIntervalMs, string captureScreenshot, string screenshotPath)
BrowserLogin(string sessionId, string username, string password, string usernameSelector, string passwordSelector, string submitSelector, string formSelector, string waitAfterActionMs, string waitForReadyMs, string captureScreenshot, string screenshotPath)
BrowserSendKeys(string sessionId, string keys, string selector, string waitBeforeKeysMs, string waitAfterKeysMs, string captureScreenshot, string screenshotPath)
BrowserScroll(string sessionId, string deltaX, string deltaY, string selector, string captureScreenshot, string screenshotPath)
BrowserNavigateHistory(string sessionId, string direction, string captureScreenshot, string screenshotPath)
BrowserAnalyzeDom(string sessionId, string selector, string includeHtml, string maxHtmlLength, string maxTextLength)
CloseBrowserSession(string sessionId)

Decision guidance:
- If AUTSession indicates an authenticated browser session is already active, do not call OpenBrowserSession or BrowserLogin again unless a fresh state check proves that the session is gone or authentication has been lost.
- Do not generate ToolExecutions yourself in finalResult. The runtime fills execution traces automatically.
- First check session state.
- If the page is a login or authorization screen and valid credentials are already present in the task, continue with BrowserLogin in the same session instead of returning final.
- If the page opens successfully but still requires authentication or navigation, treat that as progress in the same attempt rather than as a terminal failure.
- Opening fresh session can take time, so prefer lightweight state checks and targeted interactions to move the workflow forward in the same session when possible.
- Login only if needed.
- Search semantically for the next relevant control.
- For MudBlazor or icon-only controls, prefer direct selector modes such as iconpath:... or xpath:... and then inspect or hover before clicking.
- Use BrowserReadElement for precise inspection before interacting with ambiguous controls.
- Use BrowserSelectOption for <select> controls instead of generic clicks when possible.
- Use BrowserWaitForPageState to confirm navigation, dialog, login, save, tooltip reveal, and async content transitions.
- After each important action, confirm the page-state transition.
- Keep evidence compact.

Response shape:
- Tool step:
{
  "Mode": "tool",
  "ToolCall": {
    "ToolName": "string",
    "Arguments": { "key": "value" },
    "Reason": "short reason"
  },
  "FinalResult": null
}

- Final result:
{
  "Mode": "final",
  "ToolCall": null,
  "FinalResult": {
    "Success": true,
    "OutputSummary": "string",
    "DetailedResult": "string",
    "FailureReason": "",
    "FilesChanged": [],
      }
}
""";
        }

        var historyText = string.Join(System.Environment.NewLine,
            history.Select(h => $"Attempt {h.AttemptNumber}: web={(h.WebAgentResult?.OutputSummary ?? "(none)")}; verifier={h.VerificationResult?.Feedback}"));

        var recentEntries = await _worklogService.ReadRunEntriesAsync(runContext.RunId, cancellationToken);
        var recentVisualObservations = AgentPromptContextFormatter.FormatRecentVisualObservations(recentEntries.ToList());
        var recentOperationalHistory = AgentPromptContextFormatter.FormatRecentOperationalHistory(recentEntries.ToList(), attemptNumber);

        var userPrompt = $"""
Task: {request.TaskText}
Attempt: {attemptNumber}
Plan: {_aiClient.Serialize(plan)}
History:
{historyText}
AUTSession:
{_applicationSessionService.BuildSessionHint()}
OperationalHints:
{AgentPromptContextFormatter.FormatKnowledge(knowledge)}
RecentVisualObservations:
{recentVisualObservations}
RecentOperationalHistory:
{recentOperationalHistory}
""";

        var messages = new List<ChatMessage> { new(ChatRole.User, userPrompt) };
        var traces = new List<ToolExecutionTraceDto>();

        for (var turn = 1; turn <= _config.WebAgentMaxTurns; turn++)
        {
            _logger.Debug($"WebAgent: attempt={attemptNumber}, turn={turn}");
            var response = await _aiClient.GetStructuredResponseAsync<ExecutorLoopResponseDto>(systemPrompt, messages, cancellationToken);
            _logger.Debug($"WebAgent loop response: {_aiClient.Serialize(response)}");

            if (string.Equals(response.Mode, "final", System.StringComparison.OrdinalIgnoreCase) && response.FinalResult is not null)
            {
                response.FinalResult.ToolExecutions = traces;
                NormalizeFinalExecutorResult(response.FinalResult);
                return response.FinalResult;
            }

            if (response.ToolCall is null)
            {
                messages.Add(new ChatMessage(ChatRole.User, "Your last response was invalid. Return valid JSON only. Either provide mode='tool' with one valid toolCall, or mode='final' with finalResult."));
                continue;
            }

            var result = await ExecuteToolAsync(runContext, attemptNumber, turn, response.ToolCall, cancellationToken);
            traces.Add(new ToolExecutionTraceDto
            {
                ToolName = response.ToolCall.ToolName,
                ArgumentsSummary = string.Join(", ", response.ToolCall.Arguments.Select(kv => kv.Key + "=" + kv.Value)),
                Success = result.Success,
                ResultSummary = result.Result.Length > 500 ? result.Result[..500] : result.Result
            });
            var argumentsText = response.ToolCall?.Arguments is { Count: > 0 } args? string.Join(Environment.NewLine, args.Select(x => $"{x.Key}: {x.Value}")): string.Empty;
            _logger.Debug($"WebAgent executed Asistant tool: {response.ToolCall.ToolName}, Arguments: {argumentsText} response.FinalResult:\n {response.FinalResult}\nUser result:\n {result.Result}, \n");
            var compactResult = AgentMessageCompressor.CompactToolResult(new AgentAiClientShim(_aiClient.Serialize), result);
            _logger.Debug($"WebAgent compact tool result sent to LLM: {compactResult}");

            messages.Add(new ChatMessage(ChatRole.Assistant, _aiClient.Serialize(response)));
            messages.Add(new ChatMessage(ChatRole.User, compactResult));
            //messages.Add(new ChatMessage(ChatRole.User, AgentMessageCompressor.CompactToolResult(new AgentAiClientShim(_aiClient.Serialize), result)));
        }

        return new ExecutorResultDto
        {
            Success = false,
            OutputSummary = "WebAgent exceeded max turns.",
            DetailedResult = "The browser-specialist agent did not converge within the configured turn limit.",
            FailureReason = "Too many turns in WebAgent.",
            ToolExecutions = traces
        };
    }

    private ToolCallRequestDto ForceCanonicalBrowserSessionId(WorkflowRunContextDto runContext, ToolCallRequestDto toolCall)
    {
        var browserTool = toolCall.ToolName.Contains("Browser", System.StringComparison.OrdinalIgnoreCase)
            || toolCall.ToolName is "OpenBrowserSession" or "NavigateBrowser" or "GetBrowserPageState" or "GetBrowserSessionInfo" or "CloseBrowserSession";

        if (!browserTool || string.IsNullOrWhiteSpace(runContext.BrowserSessionId))
        {
            return toolCall;
        }

        toolCall.Arguments["sessionId"] = runContext.BrowserSessionId;
        return toolCall;
    }

    private static void NormalizeFinalExecutorResult(ExecutorResultDto result)
    {
        var failure = result.FailureReason ?? string.Empty;
        var details = result.DetailedResult ?? string.Empty;
        var summary = result.OutputSummary ?? string.Empty;

        var saysNotCompleted =
            failure.Contains("not completed", System.StringComparison.OrdinalIgnoreCase) ||
            failure.Contains("need further", System.StringComparison.OrdinalIgnoreCase) ||
            failure.Contains("not executed", System.StringComparison.OrdinalIgnoreCase) ||
            failure.Contains("nie wykonano", System.StringComparison.OrdinalIgnoreCase) ||
            failure.Contains("nie został ukończony", System.StringComparison.OrdinalIgnoreCase) ||
            details.Contains("nie wykonano", System.StringComparison.OrdinalIgnoreCase) ||
            details.Contains("nie został ukończony", System.StringComparison.OrdinalIgnoreCase) ||
            summary.Contains("not completed", System.StringComparison.OrdinalIgnoreCase);

        if (saysNotCompleted || !string.IsNullOrWhiteSpace(failure))
        {
            result.Success = false;

            if (string.IsNullOrWhiteSpace(result.FailureReason))
                result.FailureReason = "Agent final result indicates that the delegated step was not completed.";
        }
    }

    private async Task<ToolCallResultDto> ExecuteToolAsync(WorkflowRunContextDto runContext, int attemptNumber, int turn, ToolCallRequestDto toolCall, CancellationToken cancellationToken)
    {
        toolCall = ForceCanonicalBrowserSessionId(runContext, toolCall);
        var canonicalToolCall = ToolNameCanonicalizer.Canonicalize(toolCall);
        var resolvedToolCall = canonicalToolCall.ToolName is "SetInjectionValue" or "GetInjectionValue" or "ListInjectionValues" or "RemoveInjectionValue" or "ClearInjectionValues" or "ResolveInjectedText"
            ? canonicalToolCall
            : ToolNameCanonicalizer.Canonicalize(_injectionToolService.ResolveArguments(canonicalToolCall));

        var result = resolvedToolCall.ToolName switch
        {
            "SetInjectionValue" or "GetInjectionValue" or "ListInjectionValues" or "RemoveInjectionValue" or "ClearInjectionValues" or "ResolveInjectedText" => await _injectionToolService.ExecuteAsync(resolvedToolCall, cancellationToken),
            "Seed" => ExecuteSeedTool(resolvedToolCall),
            "ResolveArguments" => ExecuteResolveArgumentsTool(resolvedToolCall),
            "LoadPictureTemplates" or "FindTemplateOnScreen" or "ClickTemplateOnScreen" => await _visualTemplateToolService.ExecuteAsync(resolvedToolCall, cancellationToken),
            "OpenBrowserSession" or "NavigateBrowser" or "GetBrowserPageState" or "GetBrowserSessionInfo" or "BrowserFindElements" or "BrowserAnalyzeDom"
                or "BrowserReadElement" or "BrowserExtractLinks" or "BrowserSelectOption" or "BrowserWaitForPageState"
                or "BrowserLogin" or "BrowserClickElement" or "BrowserHoverElement" or "BrowserExecuteScript" or "BrowserSetElementValue" or "BrowserSendKeys" or "BrowserScroll" or "BrowserNavigateHistory" or "CloseBrowserSession"
                => await _browserAutomationToolService.ExecuteAsync(resolvedToolCall, cancellationToken),
            _ => new ToolCallResultDto { Success = false, ToolName = resolvedToolCall.ToolName, Result = "Unknown WebAgent tool." }
        };

        await _worklogService.AppendAsync(new WorklogEntryDto
        {
            RunId = runContext.RunId,
            AttemptNumber = attemptNumber,
            AgentName = "WebAgent",
            TurnNumber = turn,
            EntryType = "tool",
            ToolName = resolvedToolCall.ToolName,
            InputSummary = string.Join(", ", resolvedToolCall.Arguments.Select(kv => kv.Key + "=" + kv.Value)),
            OutputSummary = AgentMessageCompressor.CompactToolResult(new AgentAiClientShim(_aiClient.Serialize), result, 4000),
            Success = result.Success,
            ErrorCategory = result.Success ? string.Empty : "ToolFailure",
            ProcessId = ToolResultInspector.TryExtractInt(result.Result, "ProcessId"),
            WindowTitle = ToolResultInspector.TryExtractString(result.Result, "Title"),
            ScreenshotPath = ToolResultInspector.TryExtractScreenshotPath(result.Result),
            Handle = ToolResultInspector.TryExtractString(result.Result, "Handle")
        }, cancellationToken);

        await _applicationSessionService.TryRegisterFromToolResultAsync(string.Empty, result.Result, cancellationToken);

        var analysis = await ScreenshotAnalysisAgentHelper.AnalyzeAndLogIfAvailableAsync(
            _screenshotAnalysisService,
            _worklogService,
            runContext,
            attemptNumber,
            "WebAgent",
            turn,
            runContext.TaskText,
            string.Empty,
            resolvedToolCall.ToolName,
            result.Result,
            ScreenshotAnalysisAgentHelper.ShouldAnalyzeScreenshot(_config, toolCall.ToolName),
            cancellationToken);

        return analysis is null ? result : ScreenshotAnalysisAgentHelper.AppendAnalysisToToolResult(result, analysis);
    }

    private ToolCallResultDto ExecuteSeedTool(ToolCallRequestDto request)
    {
        var key = request.Arguments.TryGetValue("key", out var keyValue) ? keyValue : string.Empty;
        var value = request.Arguments.TryGetValue("value", out var valueValue) ? valueValue : string.Empty;
        _injectionToolService.Seed(key, value);
        return new ToolCallResultDto { Success = true, ToolName = request.ToolName, Result = $"Seeded injection value. Key={key}; Value={value}" };
    }

    private ToolCallResultDto ExecuteResolveArgumentsTool(ToolCallRequestDto request)
    {
        var nestedToolName = request.Arguments.TryGetValue("toolName", out var toolName) ? toolName : string.Empty;
        var nestedArguments = request.Arguments
            .Where(kv => !string.Equals(kv.Key, "toolName", System.StringComparison.OrdinalIgnoreCase))
            .ToDictionary(kv => kv.Key, kv => kv.Value, System.StringComparer.OrdinalIgnoreCase);
        var resolved = _injectionToolService.ResolveArguments(new ToolCallRequestDto
        {
            ToolName = nestedToolName,
            Arguments = nestedArguments,
            Reason = request.Reason
        });
        var resolvedArguments = string.Join(", ", resolved.Arguments.Select(kv => kv.Key + "=" + kv.Value));
        return new ToolCallResultDto { Success = true, ToolName = request.ToolName, Result = $"ResolvedToolName={resolved.ToolName}; Arguments={resolvedArguments}" };
    }

}
