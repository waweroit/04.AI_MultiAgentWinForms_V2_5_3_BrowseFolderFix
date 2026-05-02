using System.Collections.Generic;

namespace MultiAgentOllamaWinForms.Models;

public sealed class TesterResultDto
{
    public bool Executed { get; set; }
    public bool Passed { get; set; }
    public bool Skipped { get; set; }
    public string OutputSummary { get; set; } = string.Empty;
    public string DetailedResult { get; set; } = string.Empty;
    public string FailureReason { get; set; } = string.Empty;
    public List<string> EvidencePaths { get; set; } = new();
    public List<ToolExecutionTraceDto> ToolExecutions { get; set; } = new();
}
