using System;

namespace MultiAgentOllamaWinForms.Models;

public sealed class WorklogEntryDto
{
    public string RunId { get; set; } = string.Empty;
    public int AttemptNumber { get; set; }
    public string AgentName { get; set; } = string.Empty;
    public int TurnNumber { get; set; }
    public string EntryType { get; set; } = string.Empty;
    public string ToolName { get; set; } = string.Empty;
    public string InputSummary { get; set; } = string.Empty;
    public string OutputSummary { get; set; } = string.Empty;
    public bool Success { get; set; }
    public string ErrorCategory { get; set; } = string.Empty;
    public string WindowTitle { get; set; } = string.Empty;
    public string ScreenshotPath { get; set; } = string.Empty;
    public int? ProcessId { get; set; }
    public string Handle { get; set; } = string.Empty;
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
}
