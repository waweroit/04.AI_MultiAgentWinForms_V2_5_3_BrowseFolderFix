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

public sealed class ExecutorAgent
{
    private static readonly HashSet<string> ReadOnlyFileTools = new(System.StringComparer.OrdinalIgnoreCase)
    {
        "ReadTextFile", "FileExists", "DirectoryExists", "ListDirectory"
    };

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
    private readonly string _agentName;
    private readonly string _promptTemplatePath;
    private readonly int _maxTurns;

    public ExecutorAgent(AgentAiClient aiClient, IFileToolService fileToolService, ICommandToolService commandToolService, IPowerShellToolService powerShellToolService, IProcessToolService processToolService, IDotNetProjectToolService dotNetProjectToolService, IReflectionToolService reflectionToolService, IInjectionToolService injectionToolService, IInteractiveAppTestToolService interactiveAppTestToolService, IBrowserAutomationToolService browserAutomationToolService, IVisualTemplateToolService visualTemplateToolService, IWorklogService worklogService, IExperienceStoreService experienceStoreService, IApplicationSessionService applicationSessionService, IScreenshotAnalysisService screenshotAnalysisService, IAppLogger logger, AppConfig config, string? agentName = null, string? promptTemplatePath = null, int? maxTurns = null)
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
        _agentName = string.IsNullOrWhiteSpace(agentName) ? "ExecutorAgent" : agentName;
        _promptTemplatePath = string.IsNullOrWhiteSpace(promptTemplatePath) ? _config.ExecutorPromptTemplate : promptTemplatePath;
        _maxTurns = maxTurns.GetValueOrDefault(_config.ExecutorMaxTurns);
    }

    public async Task<ExecutorResultDto> ExecuteAsync(WorkflowRunContextDto runContext, UserTaskRequest request, PlannerResultDto plan, ExecutorResultDto? webAgentResult, int attemptNumber, IReadOnlyList<AttemptResultDto> history, CancellationToken cancellationToken)
    {
        var executablePathHint = ExecutablePathExtractor.Extract(request.TaskText);
        var knowledge = await _experienceStoreService.RetrieveHintsAsync(request.TaskText, _agentName, executablePathHint, string.Empty, string.Empty, _config.KnowledgeHintsPerAgent, cancellationToken);

        var systemPrompt = "";
        if (File.Exists(_promptTemplatePath))
        {
            systemPrompt = File.ReadAllText(_promptTemplatePath);
        }
        else
            systemPrompt = BuildFallbackSystemPrompt();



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

        for (var turn = 1; turn <= _maxTurns; turn++)
        {
            _logger.Debug($"{_agentName}: attempt={attemptNumber}, turn={turn}");
            var response = await _aiClient.GetStructuredResponseAsync<ExecutorLoopResponseDto>(systemPrompt, messages, cancellationToken);
            _logger.Debug($"{_agentName} loop response: {_aiClient.Serialize(response)}");

            if (string.Equals(response.Mode, "final", System.StringComparison.OrdinalIgnoreCase) && response.FinalResult is not null)
            {
                response.FinalResult.ToolExecutions = traces;
                NormalizeFinalExecutorResult(response.FinalResult);
                return response.FinalResult;
            }

            if (response.ToolCall is null)
            {
                messages.Add(new ChatMessage(ChatRole.User, "Your last response was invalid. Return valid JSON only. Either provide mode='tool' with one valid toolCall, or mode='final' with finalResult. Empty mode or missing toolCall is invalid."));
                if (turn < _maxTurns)
                {
                    continue;
                }
                return new ExecutorResultDto
                {
                    Success = false,
                    OutputSummary = "Executor returned invalid response.",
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
            _logger.Debug($"ExecutorAgent executed Asistant tool: {response.ToolCall.ToolName}, Arguments: {argumentsText} response.FinalResult:\n {response.FinalResult}\nUser result:\n {result.Result}, \n");

            var compactResult = AgentMessageCompressor.CompactToolResult(new AgentAiClientShim(_aiClient.Serialize), result);
            _logger.Debug($"ExecutorAgent compact tool result sent to LLM: {compactResult}"); 

            messages.Add(new ChatMessage(ChatRole.Assistant, _aiClient.Serialize(response)));
            messages.Add(new ChatMessage(ChatRole.User, compactResult));
            //messages.Add(new ChatMessage(ChatRole.User, AgentMessageCompressor.CompactToolResult(new AgentAiClientShim(_aiClient.Serialize), result)));
        }

        return new ExecutorResultDto
        {
            Success = false,
            OutputSummary = $"{_agentName} exceeded max turns.",
            DetailedResult = "The agent did not converge within the configured turn limit.",
            FailureReason = $"Too many turns in {_agentName}.",
            ToolExecutions = traces
        };
    }


    private string BuildFallbackSystemPrompt()
    {
        return $$"""
You are {{_agentName}}.

Role:
- Execute the current plan using tools.
- Produce exactly one tool call or one final result per turn.
- Use tool outputs as the source of truth.
- Previous agents may have already discovered handles, browser ids, screenshots, process ids, dialog titles and errors. Read RecentOperationalHistory before choosing the next action.
- For GUI work, structured scan data is authoritative: if ImportantChildWindows or ImportantElements contains a visible enabled matching control, use its Handle/AutomationId in the next structured tool call.
- Do not ignore ChildWindows. Do not finish successfully until the delegated step has evidence in tool history, screenshot, rescan or verifier-ready output.

Rules:
- Return JSON only.
- toolCall.arguments must be a flat dictionary of string keys and string values.
- Prefer structured tools before SendKeys.
- Work sequentially and confirm state changes before moving on.
- Reuse existing browser/AUT sessions when possible.
- For .NET tools use these actual argument names:
  * EnsureDotNetConsoleProject(path, projectName, targetFramework, implicitUsings, nullable, forceProgramCs, useTopLevelStatements)
  * InspectDotNetProject(path)
  * BuildDotNetProject(path, configuration, timeoutMs)
  * RunDotNetProject(path, programArguments, timeoutMs)
  * ValidateDotNetProject(path, expectedTargetFramework)
- For desktop navigation prefer ScanApplicationUnderTest, GetDesktopStateSnapshot, GetFocusedApplicationElement, GetElementInteractionPlan, ClickApplicationElement, SetApplicationElementText, SelectApplicationElementItem, SelectFolderInDialog, SelectBrowseForFolderPath, InspectWindowTree, WaitForApplicationState, MoveMouseToApplicationElement, HitTestApplicationUnderTest.
- Never invent tool results.

Return shape:
{
  "Mode": "tool" | "final",
  "ToolCall": {
    "ToolName": "string",
    "Arguments": { "key": "value" },
    "Reason": "string"
  },
  "FinalResult": {
    "Success": bool,
    "OutputSummary": "string",
    "DetailedResult": "string",
    "FailureReason": "",
    "FilesChanged": [],
    "ToolExecutions": []
  }
}
""";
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


    private ToolCallRequestDto NormalizeToolCall(ToolCallRequestDto toolCall)
    {
        toolCall.Arguments ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (toolCall.Arguments.Count == 0 && RequiresArguments(toolCall.ToolName))
        {
            return new ToolCallRequestDto
            {
                ToolName = toolCall.ToolName,
                Reason = toolCall.Reason,
                Arguments = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["__invalid"] = "Tool arguments were empty. Provide explicit arguments as Dictionary<string,string>."
                }
            };
        }

        if (toolCall.ToolName.Equals("RunPowerShell", StringComparison.OrdinalIgnoreCase) &&
            toolCall.Arguments.TryGetValue("script", out var script) &&
            script.Length > _config.MaxInlinePowerShellLength)
        {
            return BuildGuardedToolCallFailure(toolCall, $"PowerShell script length {script.Length} exceeds MaxInlinePowerShellLength={_config.MaxInlinePowerShellLength}. Split the work into smaller WriteTextFile/AppendTextFile/RunPowerShell steps.");
        }

        if (toolCall.ToolName.Equals("RunCommand", StringComparison.OrdinalIgnoreCase) &&
            toolCall.Arguments.TryGetValue("command", out var command) &&
            command.Length > _config.MaxInlineCommandLength)
        {
            return BuildGuardedToolCallFailure(toolCall, $"Command length {command.Length} exceeds MaxInlineCommandLength={_config.MaxInlineCommandLength}. Split the work into smaller atomic steps.");
        }

        var desktopTool = toolCall.ToolName is "RunInteractiveAppTest" or "ScanApplicationUnderTest" or "GetDesktopStateSnapshot" or "GetFocusedApplicationElement" or "GetElementInteractionPlan" or "WaitForApplicationState" or "HitTestApplicationUnderTest" or "MoveMouseToApplicationElement" or "SendKeysToApplicationUnderTest" or "GetApplicationElementDetails" or "ClickApplicationElement" or "SetApplicationElementText" or "SelectApplicationElementItem" or "SelectFolderInDialog" or "SelectBrowseForFolderPath" or "InspectWindowTree";
        if (desktopTool && toolCall.Arguments.TryGetValue("filePath", out var filePath) && Uri.TryCreate(filePath, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            return BuildGuardedToolCallFailure(toolCall, $"Desktop tool '{toolCall.ToolName}' cannot target URL '{filePath}'. Use BrowserAutomationToolService tools for http/https targets.");
        }

        return toolCall;
    }

    private static bool RequiresArguments(string toolName)
        => !(toolName is "InspectDotNetEnvironment" or "ListInjectionValues");

    private static ToolCallRequestDto BuildGuardedToolCallFailure(ToolCallRequestDto original, string message)
    {
        return new ToolCallRequestDto
        {
            ToolName = original.ToolName,
            Reason = original.Reason,
            Arguments = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["__invalid"] = message
            }
        };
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

    private async Task<ToolCallResultDto> ExecuteToolAsync(WorkflowRunContextDto runContext, int attemptNumber, int turn, string executablePathHint, ToolCallRequestDto toolCall, CancellationToken cancellationToken)
    {
        toolCall = ForceCanonicalBrowserSessionId(runContext, toolCall);
        toolCall = NormalizeToolCall(toolCall);
        var canonicalToolCall = ToolNameCanonicalizer.Canonicalize(toolCall);
        var resolvedToolCall = canonicalToolCall.ToolName is "SetInjectionValue" or "GetInjectionValue" or "ListInjectionValues" or "RemoveInjectionValue" or "ClearInjectionValues" or "ResolveInjectedText"
            ? canonicalToolCall
            : ToolNameCanonicalizer.Canonicalize(_injectionToolService.ResolveArguments(canonicalToolCall));
        ToolCallResultDto result;

        if (resolvedToolCall.Arguments.TryGetValue("__invalid", out var invalidMessage))
        {
            result = new ToolCallResultDto
            {
                Success = false,
                ToolName = resolvedToolCall.ToolName,
                Result = invalidMessage
            };
            await AppendToolWorklogAsync(runContext, attemptNumber, turn, resolvedToolCall, result, cancellationToken);
            return result;
        }

        if (ReadOnlyFileTools.Contains(resolvedToolCall.ToolName))
        {
            result = await _fileToolService.ExecuteReadOnlyToolAsync(resolvedToolCall, cancellationToken);
        }
        else
        {
            result = resolvedToolCall.ToolName switch
            {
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
                "OpenBrowserSession" or "NavigateBrowser" or "GetBrowserPageState" or "GetBrowserSessionInfo" or "BrowserFindElements" or "BrowserReadElement" or "BrowserExtractLinks" or "BrowserAnalyzeDom" or "BrowserLogin" or "BrowserClickElement" or "BrowserClickAtCoordinates" or "BrowserHoverElement" or "BrowserExecuteScript" or "BrowserSetElementValue" or "BrowserSelectOption" or "BrowserWaitForPageState" or "BrowserSendKeys" or "BrowserScroll" or "BrowserNavigateHistory" or "CloseBrowserSession" => await _browserAutomationToolService.ExecuteAsync(resolvedToolCall, cancellationToken),
                "LoadPictureTemplates" or "FindTemplateOnScreen" or "ClickTemplateOnScreen" => await _visualTemplateToolService.ExecuteAsync(resolvedToolCall, cancellationToken),
                "AnalyzeAsync" => await ExecuteScreenshotAnalysisToolAsync(runContext, resolvedToolCall, executablePathHint, _agentName, cancellationToken),
                "AnalyzeImageFileAsync" => await ExecuteImageFileAnalysisToolAsync(runContext, resolvedToolCall, _agentName, cancellationToken),
                _ => new ToolCallResultDto { Success = false, ToolName = resolvedToolCall.ToolName, Result = "Unknown executor tool." }
            };
        }

        await AppendToolWorklogAsync(runContext, attemptNumber, turn, resolvedToolCall, result, cancellationToken);

        if ((resolvedToolCall.ToolName is "StartProcess" or "ScanApplicationUnderTest") && !string.IsNullOrWhiteSpace(result.Result))
        {
            await _applicationSessionService.TryRegisterFromToolResultAsync(executablePathHint, result.Result, cancellationToken);
        }

        var analysis = await ScreenshotAnalysisAgentHelper.AnalyzeAndLogIfAvailableAsync(
            _screenshotAnalysisService,
            _worklogService,
            runContext,
            attemptNumber,
            _agentName,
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

    private async Task<ToolCallResultDto> ExecuteScreenshotAnalysisToolAsync(WorkflowRunContextDto runContext, ToolCallRequestDto request, string executablePathHint, string agentName, CancellationToken cancellationToken)
    {
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var screenshotValue) ? screenshotValue : string.Empty;
        var taskText = request.Arguments.TryGetValue("taskText", out var taskValue) && !string.IsNullOrWhiteSpace(taskValue)
            ? taskValue
            : runContext.TaskText;
        var toolName = request.Arguments.TryGetValue("toolName", out var toolValue) && !string.IsNullOrWhiteSpace(toolValue)
            ? toolValue
            : request.ToolName;

        var analysis = await _screenshotAnalysisService.AnalyzeAsync(screenshotPath, taskText, executablePathHint, agentName, toolName, cancellationToken);
        return new ToolCallResultDto
        {
            Success = analysis is not null,
            ToolName = request.ToolName,
            Result = analysis is null ? "No screenshot analysis result." : analysis.Summary
        };
    }

    private async Task<ToolCallResultDto> ExecuteImageFileAnalysisToolAsync(WorkflowRunContextDto runContext, ToolCallRequestDto request, string agentName, CancellationToken cancellationToken)
    {
        var imagePath = request.Arguments.TryGetValue("imagePath", out var imageValue) ? imageValue : string.Empty;
        var taskText = request.Arguments.TryGetValue("taskText", out var taskValue) && !string.IsNullOrWhiteSpace(taskValue)
            ? taskValue
            : runContext.TaskText;

        var analysis = await _screenshotAnalysisService.AnalyzeImageFileAsync(imagePath, taskText, agentName, cancellationToken);
        return new ToolCallResultDto
        {
            Success = analysis is not null,
            ToolName = request.ToolName,
            Result = analysis is null ? "No image analysis result." : analysis.Summary
        };
    }


    private async Task AppendToolWorklogAsync(WorkflowRunContextDto runContext, int attemptNumber, int turn, ToolCallRequestDto toolCall, ToolCallResultDto result, CancellationToken cancellationToken)
    {
        var inputSummary = string.Join(", ", toolCall.Arguments.Select(kv => kv.Key + "=" + kv.Value));
        if (inputSummary.Length > 2000)
        {
            inputSummary = inputSummary[..2000];
        }

        var outputSummary = AgentMessageCompressor.CompactToolResult(new AgentAiClientShim(_aiClient.Serialize), result, 4000);

        await _worklogService.AppendAsync(new WorklogEntryDto
        {
            RunId = runContext.RunId,
            AttemptNumber = attemptNumber,
            AgentName = _agentName,
            TurnNumber = turn,
            EntryType = "ToolExecution",
            ToolName = toolCall.ToolName,
            InputSummary = inputSummary,
            OutputSummary = outputSummary,
            Success = result.Success,
            ErrorCategory = result.Success ? string.Empty : InferErrorCategory(result.Result ?? string.Empty),
            CreatedUtc = DateTimeOffset.UtcNow
        }, cancellationToken);
    }


    private static string InferErrorCategory(string result)
    {
        if (result.Contains("Missing target selector", System.StringComparison.OrdinalIgnoreCase)) return "ToolContract";
        if (result.Contains("Missing required argument", System.StringComparison.OrdinalIgnoreCase)) return "MissingArgument";
        if (result.Contains("Keyword", System.StringComparison.OrdinalIgnoreCase)) return "InvalidKeySyntax";
        return "ToolFailure";
    }

}