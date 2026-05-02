using System.Collections.Generic;

namespace MultiAgentOllamaWinForms.Models;

public sealed class WorkflowResultDto
{
    public bool Success { get; set; }
    public int AttemptsUsed { get; set; }
    public string FinalMessage { get; set; } = string.Empty;
    public string FinalOutput { get; set; } = string.Empty;
    public string RunId { get; set; } = string.Empty;
    public List<AttemptResultDto> Attempts { get; set; } = new();
}
