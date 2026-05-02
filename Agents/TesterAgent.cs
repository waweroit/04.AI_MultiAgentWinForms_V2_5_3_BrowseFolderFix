using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using MultiAgentOllamaWinForms.AI;
using MultiAgentOllamaWinForms.Logging;
using MultiAgentOllamaWinForms.Models;
using MultiAgentOllamaWinForms.Services;

namespace MultiAgentOllamaWinForms.Agents;

public sealed class TesterAgent
{
    private readonly AgentAiClient _aiClient;
    private readonly IFileToolService _fileToolService;
    private readonly ICommandToolService _commandToolService;
    private readonly IPowerShellToolService _powerShellToolService;
    private readonly IProcessToolService _processToolService;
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

    public TesterAgent(AgentAiClient aiClient, IFileToolService fileToolService, ICommandToolService commandToolService, IPowerShellToolService powerShellToolService, IProcessToolService processToolService, IDotNetProjectToolService dotNetProjectToolService, IReflectionToolService reflectionToolService, IInjectionToolService injectionToolService, IInteractiveAppTestToolService interactiveAppTestToolService, IBrowserAutomationToolService browserAutomationToolService, IVisualTemplateToolService visualTemplateToolService, IWorklogService worklogService, IExperienceStoreService experienceStoreService, IApplicationSessionService applicationSessionService, IScreenshotAnalysisService screenshotAnalysisService, IAppLogger logger, AppConfig config)
    {
        _aiClient = aiClient;
        _fileToolService = fileToolService;
        _commandToolService = commandToolService;
        _powerShellToolService = powerShellToolService;
        _processToolService = processToolService;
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

    public async Task<TesterResultDto> TestAsync(WorkflowRunContextDto runContext, UserTaskRequest request, PlannerResultDto plan, ExecutorResultDto? webAgentResult, ExecutorResultDto executorResult, int attemptNumber, IReadOnlyList<AttemptResultDto> history, CancellationToken cancellationToken)
    {
        var executablePathHint = ExecutablePathExtractor.Extract(request.TaskText);
        var knowledge = await _experienceStoreService.RetrieveHintsAsync(request.TaskText, "TesterAgent", executablePathHint, string.Empty, executorResult.FailureReason, _config.KnowledgeHintsPerAgent, cancellationToken);

        var systemPrompt = "";
        if (File.Exists(_config.TesterPromptTemplate))
        {
            systemPrompt = File.ReadAllText(_config.TesterPromptTemplate);
        }
        else
            systemPrompt = """
You are TesterAgent.

Role:
- Perform late-stage interactive validation of real visible runtime behavior.
- Reuse the prepared AUT/browser state when possible.
- Verify what is actually visible and what state transitions really happened.

Testing policy:
- Use desktop-state evidence to reason about focus, visibility, and whether a control should be clicked, selected, or typed into.
- Return exactly one concrete tool call or one final result.
- Never return an empty turn. Do not return empty mode, empty tool call, null-only intermediate responses, or a wait-only response.
- toolCall.arguments must be a flat JSON object of string-to-string pairs only.
- Every argument value must be a string. Do not return nested objects, arrays, numbers, booleans, or null values inside toolCall.arguments.
- Use bare tool names only, for example ScanApplicationUnderTest or StartProcess. Never prefix tool names with service names, namespaces, or interface names such as InteractiveAppTestToolService.ScanApplicationUnderTest or ProcessToolService.StartProcess.
- Use scan -> handle-first action -> rescan.
- Follow a strict sequential GUI flow. Trigger the UI action that opens the next state, then inspect and handle that state, then rescan.
- Prefer structured interaction over speculative SendKeys.
- Prefer ScanApplicationUnderTest, GetApplicationElementDetails, ClickApplicationElement, SetApplicationElementText, SelectApplicationElementItem, SelectFolderInDialog, and InspectWindowTree before SendKeysToApplicationUnderTest.
- Do not attempt to handle a folder dialog, file dialog, or modal until it is visibly present.
- Capture screenshots for meaningful visible states only.
- Treat modal dialogs as normal test states to verify and handle.
- Before each action, read RecentOperationalHistory. Other agents may already have discovered usable handles, browser ids, screenshots, process ids, dialog titles and errors.
- Structured scan data is authoritative. If ImportantChildWindows or ImportantElements contains a visible enabled matching control, use its Handle or AutomationId in the next structured tool call.
- Do not ignore ChildWindows. Do not finish successfully until the delegated step has evidence in tool history, screenshot, rescan or verifier-ready output.

Hints:
- When a modal dialog opens, treat it as part of the workflow. Inspect it, interact with it if appropriate, and record the state transition.
- When visible state matters, capture screenshots so that screenshot analysis can enrich the worklog.
- Stop once the required scenarios have been sufficiently covered; do not waste turns on repetitive rescans.
- When testing file dialogs, choose an existing file that matches the requested file type and filter. Example: 'Do not choose a .jpg when the workflow explicitly expects JSON'.
- Prefer reusing the AUT session instead of launching duplicate instances.
- Prefer scan -> handle-first action -> rescan.
- For web-page testing, prefer browser DOM tools over desktop SendKeys whenever the target is inside the embedded WebView2 browser session.
- For browser tests, first determine session/auth state with GetBrowserSessionInfo. If the session is already authenticated, do not re-login.
- For browser exploration, prefer GetBrowserSessionInfo and BrowserFindElements before requesting large HTML or broad DOM dumps.
- For browser tests, inspect page state and DOM before acting, then interact using CSS selectors, then re-read page state.
- For HTTP/HTTPS test environments, allowInsecureCertificates should normally remain true so self-signed or invalid test certificates do not block the scenario unless certificate handling is itself under test.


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

Browser tools:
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
- First confirm the active window or page state.
- If the main control needed for the test is unknown, scan first.
- If a specific control handle or dialog is known, use the structured tool directly.
- After a state-changing action, rescan and verify the transition.
- When the expected outcome is a generated file, report, log update, table entry, or visible status change, explicitly verify it.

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
    "Executed": true,
    "Passed": true,
    "Skipped": false,
    "OutputSummary": "string",
    "DetailedResult": "string",
    "FailureReason": "",
    "EvidencePaths": [],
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

        for (var turn = 1; turn <= _config.TesterMaxTurns; turn++)
        {
            _logger.Debug($"TesterAgent: attempt={attemptNumber}, turn={turn}");
            var response = await _aiClient.GetStructuredResponseAsync<TesterLoopResponseDto>(systemPrompt, messages, cancellationToken);
            _logger.Debug($"TesterAgent loop response: {_aiClient.Serialize(response)}");

            if (string.Equals(response.Mode, "final", System.StringComparison.OrdinalIgnoreCase) && response.FinalResult is not null)
            {
                response.FinalResult.ToolExecutions = traces;
                NormalizeFinalTesterResult(response.FinalResult);
                return response.FinalResult;
            }

            if (response.ToolCall is null)
            {
                messages.Add(new ChatMessage(ChatRole.User, "Your last response was invalid. Return valid JSON only. Either provide mode='tool' with one valid toolCall, or mode='final' with finalResult. Empty mode or missing toolCall is invalid."));
                if (turn < _config.TesterMaxTurns)
                {
                    continue;
                }
                return new TesterResultDto
                {
                    Executed = true,
                    Passed = false,
                    Skipped = false,
                    OutputSummary = "Tester returned invalid response.",
                    DetailedResult = "Model did not return a valid tool call or final result.",
                    FailureReason = "Invalid model response.",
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
            _logger.Debug($"TesterAgent executed Asistant tool: {response.ToolCall.ToolName}, Arguments: {argumentsText} response.FinalResult:\n {response.FinalResult}\nUser result:\n {result.Result}, \n");
            
            var compactResult = AgentMessageCompressor.CompactToolResult(new AgentAiClientShim(_aiClient.Serialize),result);
            _logger.Debug($"TesterAgent compact tool result sent to LLM: {compactResult}");

            messages.Add(new ChatMessage(ChatRole.Assistant, _aiClient.Serialize(response)));
            messages.Add(new ChatMessage(ChatRole.User, compactResult));
            //messages.Add(new ChatMessage(ChatRole.User, AgentMessageCompressor.CompactToolResult(new AgentAiClientShim(_aiClient.Serialize), result)));
        }

        return new TesterResultDto
        {
            Executed = true,
            Passed = false,
            Skipped = false,
            OutputSummary = "Tester exceeded max turns.",
            DetailedResult = "The GUI tester did not converge within the configured turn limit.",
            FailureReason = "Too many turns.",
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

    private static void NormalizeFinalTesterResult(TesterResultDto result)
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
            result.Passed = false;
            result.Skipped = false;

            if (string.IsNullOrWhiteSpace(result.FailureReason))
                result.FailureReason = "Agent final result indicates that the delegated test step was not completed.";
        }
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
            "StartProcess" or "StopProcess" or "ListTrackedProcesses" => await _processToolService.ExecuteAsync(resolvedToolCall, cancellationToken),
            "InspectDotNetProject" or "InspectDotNetEnvironment" or "EnsureDotNetConsoleProject" or "BuildDotNetProject" or "RunDotNetProject" or "ValidateDotNetProject" => await _dotNetProjectToolService.ExecuteAsync(resolvedToolCall, cancellationToken),
            "InspectDotNetAssembly" or "InvokeDotNetMethod" or "InspectEntityFrameworkModel" => await _reflectionToolService.ExecuteAsync(resolvedToolCall, cancellationToken),
            "SetInjectionValue" or "GetInjectionValue" or "ListInjectionValues" or "RemoveInjectionValue" or "ClearInjectionValues" or "ResolveInjectedText" => await _injectionToolService.ExecuteAsync(resolvedToolCall, cancellationToken),
            "Seed" => ExecuteSeedTool(resolvedToolCall),
            "ResolveArguments" => ExecuteResolveArgumentsTool(resolvedToolCall),
            "RunInteractiveAppTest" or "ScanApplicationUnderTest" or "GetDesktopStateSnapshot" or "GetFocusedApplicationElement" or "GetElementInteractionPlan" or "WaitForApplicationState" or "HitTestApplicationUnderTest" or "MoveMouseToApplicationElement" or "SendKeysToApplicationUnderTest" or "GetApplicationElementDetails" or "ClickApplicationElement" or "SetApplicationElementText" or "SelectApplicationElementItem" or "SelectFolderInDialog" or "SelectBrowseForFolderPath" or "InspectWindowTree" => await _interactiveAppTestToolService.ExecuteAsync(resolvedToolCall, cancellationToken),
            "LoadPictureTemplates" or "FindTemplateOnScreen" or "ClickTemplateOnScreen" => await _visualTemplateToolService.ExecuteAsync(resolvedToolCall, cancellationToken),
            "OpenBrowserSession" or "NavigateBrowser" or "GetBrowserPageState" or "GetBrowserSessionInfo" or "BrowserFindElements" or "BrowserReadElement" or "BrowserExtractLinks" or "BrowserClickElement" or "BrowserClickAtCoordinates" or "BrowserHoverElement" or "BrowserExecuteScript" or "BrowserSetElementValue" or "BrowserSelectOption" or "BrowserWaitForPageState" or "BrowserLogin" or "BrowserSendKeys" or "BrowserScroll" or "BrowserNavigateHistory" or "BrowserAnalyzeDom" or "CloseBrowserSession" => await _browserAutomationToolService.ExecuteAsync(resolvedToolCall, cancellationToken),
            _ => new ToolCallResultDto { Success = false, ToolName = resolvedToolCall.ToolName, Result = "Unknown tester tool." }
        };

        var rawToolResult = result.Result;
        var screenshotPath = ToolResultInspector.TryExtractScreenshotPath(rawToolResult);
        var processId = ToolResultInspector.TryExtractInt(rawToolResult, "ProcessId");
        var windowTitle = ToolResultInspector.TryExtractString(rawToolResult, "MainWindowTitle");

        if ((resolvedToolCall.ToolName is "ScanApplicationUnderTest" or "ClickApplicationElement" or "SetApplicationElementText" or "SelectApplicationElementItem" or "RunInteractiveAppTest") && !string.IsNullOrWhiteSpace(rawToolResult))
        {
            await _applicationSessionService.TryRegisterFromToolResultAsync(executablePathHint, rawToolResult, cancellationToken);
        }

        var screenshotAnalysis = await TryAnalyzeScreenshotAsync(
            runContext,
            attemptNumber,
            turn,
            executablePathHint,
            resolvedToolCall.ToolName,
            screenshotPath,
            cancellationToken);

        var finalResult = screenshotAnalysis is null
            ? result
            : ScreenshotAnalysisAgentHelper.AppendAnalysisToToolResult(result, screenshotAnalysis);

        await _worklogService.AppendAsync(new WorklogEntryDto
        {
            RunId = runContext.RunId,
            AttemptNumber = attemptNumber,
            AgentName = "TesterAgent",
            TurnNumber = turn,
            EntryType = "tool",
            ToolName = resolvedToolCall.ToolName,
            InputSummary = string.Join(", ", resolvedToolCall.Arguments.Select(kv => kv.Key + "=" + kv.Value)),
            OutputSummary = AgentMessageCompressor.CompactToolResult(new AgentAiClientShim(_aiClient.Serialize), finalResult, 4000),
            Success = finalResult.Success,
            ErrorCategory = finalResult.Success ? string.Empty : "ToolFailure",
            Handle = resolvedToolCall.Arguments.TryGetValue("handle", out var handle) ? handle : string.Empty,
            ProcessId = processId,
            WindowTitle = windowTitle,
            ScreenshotPath = screenshotPath
        }, cancellationToken);

        return finalResult;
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


    private async Task<ScreenshotAnalysisResultDto?> TryAnalyzeScreenshotAsync(
        WorkflowRunContextDto runContext,
        int attemptNumber,
        int turn,
        string executablePathHint,
        string toolName,
        string screenshotPath,
        CancellationToken cancellationToken)
    {
        if (!ScreenshotAnalysisAgentHelper.ShouldAnalyzeScreenshot(_config, toolName)) return null;
        if (string.IsNullOrWhiteSpace(screenshotPath)) return null;

        ScreenshotAnalysisResultDto? analysis;
        try
        {
            analysis = await _screenshotAnalysisService.AnalyzeAsync(
                screenshotPath,
                runContext.TaskText,
                executablePathHint,
                "TesterAgent",
                toolName,
                cancellationToken);
        }
        catch (Exception ex)
        {
            await _worklogService.AppendAsync(new WorklogEntryDto
            {
                RunId = runContext.RunId,
                AttemptNumber = attemptNumber,
                AgentName = "TesterAgent",
                TurnNumber = turn,
                EntryType = "screenshot-analysis-error",
                ToolName = toolName,
                InputSummary = screenshotPath,
                OutputSummary = ex.Message,
                Success = false,
                ScreenshotPath = screenshotPath,
                ErrorCategory = "ScreenshotAnalysisFailure"
            }, cancellationToken);
            return null;
        }

        if (analysis is null) return null;

        var outputSummary = analysis.Summary;
        if (!string.IsNullOrWhiteSpace(analysis.DialogTitle))
        {
            outputSummary += $" Dialog={analysis.DialogTitle}.";
        }
        if (!string.IsNullOrWhiteSpace(analysis.SuggestedNextAction))
        {
            outputSummary += $" Next={analysis.SuggestedNextAction}.";
        }

        await _worklogService.AppendAsync(new WorklogEntryDto
        {
            RunId = runContext.RunId,
            AttemptNumber = attemptNumber,
            AgentName = "TesterAgent",
            TurnNumber = turn,
            EntryType = "screenshot-analysis",
            ToolName = toolName,
            InputSummary = screenshotPath,
            OutputSummary = outputSummary,
            Success = analysis.Success,
            ScreenshotPath = screenshotPath,
            WindowTitle = analysis.PrimaryWindowTitle,
            ErrorCategory = analysis.ErrorMessageLikely ? "VisualErrorHint" : string.Empty
        }, cancellationToken);

        _logger.Debug($"TesterAgent screenshot analysis for {toolName}: {analysis.Summary}");
        return analysis;
    }
}
