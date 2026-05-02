using System.Collections.Generic;

namespace MultiAgentOllamaWinForms.Models;

public sealed class ExecutorResultDto
{
    public bool Success { get; set; }
    public string OutputSummary { get; set; } = string.Empty;
    public string DetailedResult { get; set; } = string.Empty;
    public string FailureReason { get; set; } = string.Empty;
    public List<string> FilesChanged { get; set; } = new();
    public List<ToolExecutionTraceDto> ToolExecutions { get; set; } = new();
}
