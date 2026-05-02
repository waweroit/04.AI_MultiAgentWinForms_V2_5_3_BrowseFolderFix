using System.Collections.Generic;

namespace MultiAgentOllamaWinForms.Models;

public sealed class VerificationResultDto
{
    public bool Accepted { get; set; }
    public string Summary { get; set; } = string.Empty;
    public string Feedback { get; set; } = string.Empty;
    public List<string> ValidationNotes { get; set; } = new();
    public List<ToolExecutionTraceDto> ToolExecutions { get; set; } = new();
}
