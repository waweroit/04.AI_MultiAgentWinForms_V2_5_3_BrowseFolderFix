using System;

namespace MultiAgentOllamaWinForms.Models;

public sealed class WorkflowRunContextDto
{
    public string RunId { get; set; } = Guid.NewGuid().ToString("N");
    public string TaskId { get; set; } = Guid.NewGuid().ToString("N");
    public string TaskText { get; set; } = string.Empty;
    public string WorkspaceRoot { get; set; } = string.Empty;
    public TaskKind TaskKind { get; set; } = TaskKind.Unknown;
    public string PrimaryTargetPath { get; set; } = string.Empty;
    public DateTimeOffset StartedUtc { get; set; } = DateTimeOffset.UtcNow;
    public string BrowserSessionId { get; set; } = string.Empty;
    public string CurrentAssignedAgent { get; set; } = "Supervisor";
    public string CurrentStepTitle { get; set; } = string.Empty;
}
