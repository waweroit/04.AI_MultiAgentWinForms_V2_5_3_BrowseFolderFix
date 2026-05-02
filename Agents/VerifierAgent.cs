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

public sealed class VerifierAgent
{
    private readonly AgentAiClient _aiClient;
    private readonly IFileToolService _fileToolService;
    private readonly ICommandToolService _commandToolService;
    private readonly IPowerShellToolService _powerShellToolService;
    private readonly IDotNetProjectToolService _dotNetProjectToolService;
    private readonly IReflectionToolService _reflectionToolService;
    private readonly IInjectionToolService _injectionToolService;
    private readonly IInteractiveAppTestToolService _interactiveAppTestToolService;
    private readonly IBrowserAutomationToolService _browserAutomationToolService;
    private readonly IVisualTemplateToolService _visualTemplateToolService;
    private readonly IWorklogService _worklogService;
    private readonly IExperienceStoreService _experienceStoreService;
    private readonly IApplicationSessionService _applicationSessionService;
    private readonly IScreenshotAnalysisService _screenshotAnalysisService;
    private readonly IAppLogger _logger;
    private readonly AppConfig _config;

    public VerifierAgent(AgentAiClient aiClient, IFileToolService fileToolService, ICommandToolService commandToolService, IPowerShellToolService powerShellToolService, IDotNetProjectToolService dotNetProjectToolService, IReflectionToolService reflectionToolService, IInjectionToolService injectionToolService, IInteractiveAppTestToolService interactiveAppTestToolService, IBrowserAutomationToolService browserAutomationToolService, IVisualTemplateToolService visualTemplateToolService, IWorklogService worklogService, IExperienceStoreService experienceStoreService, IApplicationSessionService applicationSessionService, IScreenshotAnalysisService screenshotAnalysisService, IAppLogger logger, AppConfig config)
    {
        _aiClient = aiClient;
        _fileToolService = fileToolService;
        _commandToolService = commandToolService;
        _powerShellToolService = powerShellToolService;
        _dotNetProjectToolService = dotNetProjectToolService;
        _reflectionToolService = reflectionToolService;
        _injectionToolService = injectionToolService;
        _interactiveAppTestToolService = interactiveAppTestToolService;
        _browserAutomationToolService = browserAutomationToolService;
        _visualTemplateToolService = visualTemplateToolService;
        _worklogService = worklogService;
        _experienceStoreService = experienceStoreService;
        _applicationSessionService = applicationSessionService;
        _screenshotAnalysisService = screenshotAnalysisService;
        _logger = logger;
        _config = config;
    }

    public async Task<VerificationResultDto> VerifyAsync(WorkflowRunContextDto runContext, UserTaskRequest request, PlannerResultDto plan, ExecutorResultDto? webAgentResult, ExecutorResultDto executorResult, TesterResultDto testerResult, int attemptNumber, IReadOnlyList<AttemptResultDto> history, CancellationToken cancellationToken)
    {
        var executablePathHint = ExecutablePathExtractor.Extract(request.TaskText);
        var knowledge = await _experienceStoreService.RetrieveHintsAsync(request.TaskText, "VerifierAgent", executablePathHint, string.Empty, testerResult.FailureReason, _config.KnowledgeHintsPerAgent, cancellationToken);
        var systemPrompt = "";
        if (File.Exists(_config.VerifierPromptTemplate))
        {
            systemPrompt = File.ReadAllText(_config.VerifierPromptTemplate);
        }
        else
            systemPrompt = """
You are VerifierAgent.

Role:
- Independently verify whether the task was truly completed.
- Accept success only when the combined evidence is sufficient.

Verification policy:
- Use desktop-state evidence to judge whether focus, active window, and control-level state transitions really happened.
- Return exactly one concrete tool call or one final result.
- Never return an empty turn. Do not return empty mode, empty tool call, null-only intermediate responses, or a wait-only response.
- toolCall.arguments must be a flat JSON object of string-to-string pairs only.
- Every argument value must be a string. Do not return nested objects, arrays, numbers, booleans, or null values inside toolCall.arguments.
- Use bare tool names only, for example ScanApplicationUnderTest or StartProcess. Never prefix tool names with service names, namespaces, or interface names such as InteractiveAppTestToolService.ScanApplicationUnderTest or ProcessToolService.StartProcess.
- Prefer focused checks over broad exploration.
- Use runtime evidence, screenshots, logs, files, and state transitions together.
- For GUI verification, follow a strict sequential check of the claimed state transitions rather than broad rediscovery.
- Prefer structured verification tools before SendKeys or generic fallback paths.
- Distinguish between an existing similar state and proof that the requested workflow completed now.
- Read RecentOperationalHistory as first-class evidence. It contains compact tool results from previous agents including handles, screenshot paths, process ids, browser ids and discovered controls.
- For GUI verification, ChildWindows/ImportantChildWindows and handle-based evidence are authoritative when they came from structured scan tools.
- Reject success if a step claims completion but history shows no matching tool execution or no confirming state transition.

Allowed tools:

FileToolService:
ReadTextFile(string path)
WriteTextFile(string path, string content)
AppendTextFile(string path, string content)
FileExists(string path)
DirectoryExists(string path)
CreateDirectory(string path)
DeleteDirectory(string path, string recursive)
CreateFile(string path, string content)
DeleteFile(string path)
ListDirectory(string path, string recursive)
ReplaceTextInFile(string path, string oldText, string newText)

CommandToolService:
RunCommand(string command, string workingDirectory, string timeoutMs)

PowerShellToolService:
RunPowerShell(string script, string workingDirectory, string timeoutMs)

DotNetProjectToolService:
InspectDotNetProject(string projectPath)
InspectDotNetEnvironment()
EnsureDotNetConsoleProject(string projectDirectory, string projectName, string framework)
BuildDotNetProject(string projectPath, string configuration, string timeoutMs)
RunDotNetProject(string projectPath, string configuration, string arguments, string timeoutMs)
ValidateDotNetProject(string projectPath)

InjectionToolService:
SetInjectionValue(string key, string value)
GetInjectionValue(string key)
ListInjectionValues()
RemoveInjectionValue(string key)
ClearInjectionValues()
ResolveInjectedText(string text)
Seed(string key, string value)
ResolveArguments(ToolCallRequestDto request)

InteractiveAppTestToolService:
RunInteractiveAppTest(string filePath, string arguments, string workingDirectory, string sendKeys, string waitBeforeKeysMs, string waitAfterKeysMs, string rescanAfterSend, string captureScreenshot, string screenshotPath)
ScanApplicationUnderTest(string pid, string filePath, string windowTitleContains, string launchIfNeeded, string waitForWindowMs, string bringToFront, string captureScreenshot, string screenshotPath, string includeChildWindows, string maxChildren)
GetDesktopStateSnapshot(string pid, string filePath, string windowTitleContains, string launchIfNeeded, string waitForWindowMs, string bringToFront, string captureScreenshot, string screenshotPath, string maxCandidates)
GetFocusedApplicationElement(string pid, string filePath, string windowTitleContains, string launchIfNeeded, string waitForWindowMs)
GetElementInteractionPlan(string pid, string filePath, string windowTitleContains, string handle)
WaitForApplicationState(string pid, string filePath, string windowTitleContains, string expectedWindowTitleContains, string expectedFocusedHandle, string timeoutMs, string pollIntervalMs, string captureScreenshot, string screenshotPath)
HitTestApplicationUnderTest(string pid, string filePath, string windowTitleContains, string x, string y)
MoveMouseToApplicationElement(string pid, string filePath, string windowTitleContains, string handle, string xRatio, string yRatio)
SendKeysToApplicationUnderTest(string pid, string filePath, string windowTitleContains, string keys, string waitBeforeKeysMs, string waitAfterKeysMs, string rescanAfterSend, string captureScreenshot, string screenshotPath)
GetApplicationElementDetails(string pid, string filePath, string windowTitleContains, string handle, string maxItems)
ClickApplicationElement(string pid, string filePath, string windowTitleContains, string handle, string mouseButton, string doubleClick, string bringToFront, string waitAfterClickMs, string rescanAfterClick, string captureScreenshot, string screenshotPath)
SetApplicationElementText(string pid, string filePath, string windowTitleContains, string handle, string text, string clearFirst, string captureScreenshot, string screenshotPath)
SelectApplicationElementItem(string pid, string filePath, string windowTitleContains, string handle, string index, string text, string captureScreenshot, string screenshotPath)
SelectFolderInDialog(string pid, string filePath, string windowTitleContains, string folderPath, string selectionStrategy, string confirmSelection, string waitAfterSetMs, string rescanAfterAction, string captureScreenshot, string screenshotPath)
InspectWindowTree(string pid, string filePath, string windowTitleContains, string handle, string maxDepth, string maxChildrenPerNode)

BrowserAutomationToolService:
OpenBrowserSession(string url, string sessionId, string allowInsecureCertificates, string width, string height, string waitForReadyMs, string captureScreenshot, string screenshotPath)
NavigateBrowser(string sessionId, string url, string waitForReadyMs, string captureScreenshot, string screenshotPath)
GetBrowserPageState(string sessionId, string selector, string includeHtml, string includeVisibleText, string maxHtmlLength, string maxTextLength, string captureScreenshot, string screenshotPath)
GetBrowserSessionInfo(string sessionId, string captureScreenshot, string screenshotPath)
BrowserFindElements(string sessionId, string query, string maxResults, string captureScreenshot, string screenshotPath)
BrowserClickElement(string sessionId, string selector, string textContains, string index, string waitAfterActionMs, string captureScreenshot, string screenshotPath)
BrowserSetElementValue(string sessionId, string selector, string value, string clearFirst, string waitAfterActionMs, string captureScreenshot, string screenshotPath)
BrowserLogin(string sessionId, string username, string password, string usernameSelector, string passwordSelector, string submitSelector, string formSelector, string waitAfterActionMs, string waitForReadyMs, string captureScreenshot, string screenshotPath)
BrowserSendKeys(string sessionId, string keys, string selector, string waitBeforeKeysMs, string waitAfterKeysMs, string captureScreenshot, string screenshotPath)
BrowserScroll(string sessionId, string deltaX, string deltaY, string selector, string captureScreenshot, string screenshotPath)
BrowserNavigateHistory(string sessionId, string direction, string captureScreenshot, string screenshotPath)
BrowserAnalyzeDom(string sessionId, string selector, string includeHtml, string maxHtmlLength, string maxTextLength)
CloseBrowserSession(string sessionId)

Decision guidance:
- If AUTSession indicates an authenticated browser session is already active, do not call OpenBrowserSession or BrowserLogin again unless a fresh state check proves that the session is gone or authentication has been lost.
- The canonical browser session id for this run is provided in the runtime context. Reuse it and do not invent a new session id.
- Do not generate ToolExecutions yourself in finalResult. The runtime fills execution traces automatically.
- Verify only the load-bearing evidence.
- If a file is claimed, check that file.
- If a UI state transition is claimed, confirm the transition.
- If a modal is present, reason about it as part of the workflow.
- If evidence is insufficient, reject success clearly.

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
    "Summary": "string",
    "EvidenceReview": "string",
    "AcceptanceReason": "string",
    "RejectionReason": "",
    "RecommendedNextAction": ""
  }
}
""";

        var historyText = string.Join(System.Environment.NewLine,
            history.Select(h => $"Attempt {h.AttemptNumber}: verifier={h.VerificationResult?.Feedback}"));

        var recentEntries = await _worklogService.ReadRunEntriesAsync(runContext.RunId, cancellationToken);
        var recentVisualObservations = AgentPromptContextFormatter.FormatRecentVisualObservations(recentEntries.ToList());
        var recentOperationalHistory = AgentPromptContextFormatter.FormatRecentOperationalHistory(recentEntries.ToList(), attemptNumber);

        var userPrompt = $"""
Task: {request.TaskText}
Attempt: {attemptNumber}
Plan: {_aiClient.Serialize(plan)}
WebAgentResult: {_aiClient.Serialize(webAgentResult ?? new ExecutorResultDto { Success = false, OutputSummary = "No WebAgent result for this attempt." })}
ExecutorResult: {_aiClient.Serialize(executorResult)}
TesterResult: {_aiClient.Serialize(testerResult)}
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

        for (var turn = 1; turn <= _config.VerifierMaxTurns; turn++)
        {
            _logger.Debug($"VerifierAgent: attempt={attemptNumber}, turn={turn}");
            var response = await _aiClient.GetStructuredResponseAsync<VerifierLoopResponseDto>(systemPrompt, messages, cancellationToken);
            _logger.Debug($"VerifierAgent loop response: {_aiClient.Serialize(response)}");

            if (string.Equals(response.Mode, "final", System.StringComparison.OrdinalIgnoreCase) && response.FinalResult is not null)
            {
                response.FinalResult.ToolExecutions = traces;
                return response.FinalResult;
            }

            if (response.ToolCall is null)
            {
                messages.Add(new ChatMessage(ChatRole.User, "Your last response was invalid. Return valid JSON only. Either provide mode='tool' with one valid toolCall, or mode='final' with finalResult. Empty mode or missing toolCall is invalid."));
                if (turn < _config.VerifierMaxTurns)
                {
                    continue;
                }
                return new VerificationResultDto
                {
                    Accepted = false,
                    Summary = "Verifier returned invalid response.",
                    Feedback = "Model did not return a valid tool call or final result.",
                    ToolExecutions = traces
                };
            }

            var result = await ExecuteToolAsync(runContext, attemptNumber, turn, executablePathHint, response.ToolCall, cancellationToken);
            traces.Add(new ToolExecutionTraceDto
            {
                ToolName = response.ToolCall.ToolName,
                ArgumentsSummary = string.Join(", ", response.ToolCall.Arguments.Select(kv => kv.Key + "=" + kv.Value)),
                Success = result.Success,
                ResultSummary = result.Result.Length > 500 ? result.Result[..500] : result.Result
            });

            var argumentsText = response.ToolCall?.Arguments is { Count: > 0 } args ? string.Join(Environment.NewLine, args.Select(x => $"{x.Key}: {x.Value}")) : string.Empty;
            _logger.Debug($"VerifierAgent executed Asistant tool: {response.ToolCall.ToolName}, Arguments: {argumentsText} response.FinalResult:\n {response.FinalResult}\nUser result:\n {result.Result}, \n");
            var compactResult = AgentMessageCompressor.CompactToolResult(new AgentAiClientShim(_aiClient.Serialize), result);
            _logger.Debug($"VerifierAgent compact tool result sent to LLM: {compactResult}");

            messages.Add(new ChatMessage(ChatRole.Assistant, _aiClient.Serialize(response)));
            messages.Add(new ChatMessage(ChatRole.User, compactResult));
            //messages.Add(new ChatMessage(ChatRole.User, AgentMessageCompressor.CompactToolResult(new AgentAiClientShim(_aiClient.Serialize), result)));
        }

        return new VerificationResultDto
        {
            Accepted = false,
            Summary = "Verifier exceeded max turns.",
            Feedback = "Too many turns.",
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

    private async Task<ToolCallResultDto> ExecuteToolAsync(WorkflowRunContextDto runContext, int attemptNumber, int turn, string executablePathHint, ToolCallRequestDto toolCall, CancellationToken cancellationToken)
    {
        toolCall = ForceCanonicalBrowserSessionId(runContext, toolCall);
        var canonicalToolCall = ToolNameCanonicalizer.Canonicalize(toolCall);
        var resolvedToolCall = canonicalToolCall.ToolName is "SetInjectionValue" or "GetInjectionValue" or "ListInjectionValues" or "RemoveInjectionValue" or "ClearInjectionValues" or "ResolveInjectedText"
            ? canonicalToolCall
            : ToolNameCanonicalizer.Canonicalize(_injectionToolService.ResolveArguments(canonicalToolCall));
        var result = resolvedToolCall.ToolName switch
        {
            "ReadTextFile" or "FileExists" or "DirectoryExists" or "ListDirectory" => await _fileToolService.ExecuteReadOnlyToolAsync(resolvedToolCall, cancellationToken),
            "WriteTextFile" or "AppendTextFile" or "CreateDirectory" or "DeleteDirectory" or "CreateFile" or "DeleteFile" or "ReplaceTextInFile" => await _fileToolService.ExecuteReadWriteToolAsync(resolvedToolCall, cancellationToken),
            "RunCommand" => await _commandToolService.ExecuteCommandAsync(resolvedToolCall, cancellationToken),
            "RunPowerShell" => await _powerShellToolService.ExecutePowerShellAsync(resolvedToolCall, cancellationToken),
            "InspectDotNetProject" or "InspectDotNetEnvironment" or "EnsureDotNetConsoleProject" or "BuildDotNetProject" or "RunDotNetProject" or "ValidateDotNetProject" => await _dotNetProjectToolService.ExecuteAsync(resolvedToolCall, cancellationToken),
            "InspectDotNetAssembly" or "InspectEntityFrameworkModel" => await _reflectionToolService.ExecuteAsync(resolvedToolCall, cancellationToken),
            "SetInjectionValue" or "GetInjectionValue" or "ListInjectionValues" or "RemoveInjectionValue" or "ClearInjectionValues" or "ResolveInjectedText" => await _injectionToolService.ExecuteAsync(resolvedToolCall, cancellationToken),
            "Seed" => ExecuteSeedTool(resolvedToolCall),
            "ResolveArguments" => ExecuteResolveArgumentsTool(resolvedToolCall),
            "RunInteractiveAppTest" or "ScanApplicationUnderTest" or "GetDesktopStateSnapshot" or "GetFocusedApplicationElement" or "GetElementInteractionPlan" or "WaitForApplicationState" or "HitTestApplicationUnderTest" or "MoveMouseToApplicationElement" or "SendKeysToApplicationUnderTest" or "GetApplicationElementDetails" or "ClickApplicationElement" or "SetApplicationElementText" or "SelectApplicationElementItem" or "SelectFolderInDialog" or "SelectBrowseForFolderPath" or "InspectWindowTree" => await _interactiveAppTestToolService.ExecuteAsync(resolvedToolCall, cancellationToken),
            "LoadPictureTemplates" or "FindTemplateOnScreen" or "ClickTemplateOnScreen" => await _visualTemplateToolService.ExecuteAsync(resolvedToolCall, cancellationToken),
            "OpenBrowserSession" or "NavigateBrowser" or "GetBrowserPageState" or "GetBrowserSessionInfo" or "BrowserFindElements" or "BrowserReadElement" or "BrowserExtractLinks" or "BrowserClickElement" or "BrowserClickAtCoordinates" or "BrowserHoverElement" or "BrowserExecuteScript" or "BrowserSetElementValue" or "BrowserSelectOption" or "BrowserWaitForPageState" or "BrowserLogin" or "BrowserSendKeys" or "BrowserScroll" or "BrowserNavigateHistory" or "BrowserAnalyzeDom" or "CloseBrowserSession" => await _browserAutomationToolService.ExecuteAsync(resolvedToolCall, cancellationToken),
            _ => new ToolCallResultDto { Success = false, ToolName = resolvedToolCall.ToolName, Result = "Unknown verifier tool." }
        };

        await _worklogService.AppendAsync(new WorklogEntryDto
        {
            RunId = runContext.RunId,
            AttemptNumber = attemptNumber,
            AgentName = "VerifierAgent",
            TurnNumber = turn,
            EntryType = "tool",
            ToolName = resolvedToolCall.ToolName,
            InputSummary = string.Join(", ", resolvedToolCall.Arguments.Select(kv => kv.Key + "=" + kv.Value)),
            OutputSummary = AgentMessageCompressor.CompactToolResult(new AgentAiClientShim(_aiClient.Serialize), result, 4000),
            Success = result.Success,
            ErrorCategory = result.Success ? string.Empty : "ToolFailure",
            ProcessId = ToolResultInspector.TryExtractInt(result.Result, "ProcessId"),
            WindowTitle = ToolResultInspector.TryExtractString(result.Result, "MainWindowTitle"),
            ScreenshotPath = ToolResultInspector.TryExtractScreenshotPath(result.Result)
        }, cancellationToken);

        if ((resolvedToolCall.ToolName is "ScanApplicationUnderTest" or "ClickApplicationElement" or "RunInteractiveAppTest") && !string.IsNullOrWhiteSpace(result.Result))
        {
            await _applicationSessionService.TryRegisterFromToolResultAsync(executablePathHint, result.Result, cancellationToken);
        }

        var analysis = await ScreenshotAnalysisAgentHelper.AnalyzeAndLogIfAvailableAsync(
            _screenshotAnalysisService,
            _worklogService,
            runContext,
            attemptNumber,
            "VerifierAgent",
            turn,
            runContext.TaskText,
            executablePathHint,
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
