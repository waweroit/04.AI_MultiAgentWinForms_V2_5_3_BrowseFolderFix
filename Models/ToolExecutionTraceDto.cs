namespace MultiAgentOllamaWinForms.Models;

public sealed class ToolExecutionTraceDto
{
    public string ToolName { get; set; } = string.Empty;
    public string ArgumentsSummary { get; set; } = string.Empty;
    public bool Success { get; set; }
    public string ResultSummary { get; set; } = string.Empty;
}
