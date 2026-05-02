using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MultiAgentOllamaWinForms.Models;
using MultiAgentOllamaWinForms.Services;

namespace MultiAgentOllamaWinForms.Agents;

internal static class ScreenshotAnalysisAgentHelper
{
    public static async Task<ScreenshotAnalysisResultDto?> AnalyzeAndLogIfAvailableAsync(
        IScreenshotAnalysisService screenshotAnalysisService,
        IWorklogService worklogService,
        WorkflowRunContextDto runContext,
        int attemptNumber,
        string agentName,
        int turn,
        string taskText,
        string executablePathHint,
        string toolName,
        string toolResult,
        bool analyzeEnabledForTool,
        CancellationToken cancellationToken)
    {
        if (!analyzeEnabledForTool) return null;

        var screenshotPath = ToolResultInspector.TryExtractScreenshotPath(toolResult);
        if (string.IsNullOrWhiteSpace(screenshotPath)) return null;

        ScreenshotAnalysisResultDto? analysis;
        try
        {
            analysis = await screenshotAnalysisService.AnalyzeAsync(screenshotPath, taskText, executablePathHint, agentName, toolName, cancellationToken);
        }
        catch (Exception ex)
        {
            await worklogService.AppendAsync(new WorklogEntryDto
            {
                RunId = runContext.RunId,
                AttemptNumber = attemptNumber,
                AgentName = agentName,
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

        await worklogService.AppendAsync(new WorklogEntryDto
        {
            RunId = runContext.RunId,
            AttemptNumber = attemptNumber,
            AgentName = agentName,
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

        return analysis;
    }

    public static ToolCallResultDto AppendAnalysisToToolResult(ToolCallResultDto result, ScreenshotAnalysisResultDto analysis)
    {
        object? originalPayload;
        try
        {
            originalPayload = JsonSerializer.Deserialize<object>(string.IsNullOrWhiteSpace(result.Result) ? "{}" : result.Result);
        }
        catch
        {
            originalPayload = result.Result ?? string.Empty;
        }

        var analysisPayload = new
        {
            Provider = analysis.Provider,
            Success = analysis.Success,
            Summary = analysis.Summary,
            PrimaryWindowTitle = analysis.PrimaryWindowTitle,
            DialogTitle = analysis.DialogTitle,
            ModalDialogLikely = analysis.ModalDialogLikely,
            ErrorMessageLikely = analysis.ErrorMessageLikely,
            SuggestedNextAction = analysis.SuggestedNextAction,
            Observations = analysis.Observations
        };

        var combinedPayload = new
        {
            ToolResult = originalPayload,
            AutoScreenshotAnalysis = analysisPayload
        };

        return new ToolCallResultDto
        {
            Success = result.Success,
            ToolName = result.ToolName,
            Result = JsonSerializer.Serialize(combinedPayload, new JsonSerializerOptions { WriteIndented = true })
        };
    }

    public static bool ShouldAnalyzeScreenshot(AppConfig config, string toolName)
    {
        if (toolName == "ScanApplicationUnderTest" || toolName == "GetBrowserPageState") return config.ScreenshotAnalyzeOnScan;
        return toolName is "RunInteractiveAppTest" or "ClickApplicationElement" or "SetApplicationElementText" or "SelectApplicationElementItem" or "SendKeysToApplicationUnderTest"
            or "OpenBrowserSession" or "NavigateBrowser" or "BrowserClickElement" or "BrowserClickAtCoordinates" or "BrowserHoverElement" or "BrowserExecuteScript" or "BrowserSetElementValue" or "BrowserSendKeys" or "BrowserScroll" or "BrowserNavigateHistory";
    }
}
