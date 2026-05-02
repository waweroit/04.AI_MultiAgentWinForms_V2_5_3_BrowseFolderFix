namespace MultiAgentOllamaWinForms.Models;

public sealed class StepExecutionRecordDto
{
    public int StepNumber { get; set; }
    public string Title { get; set; } = string.Empty;
    public string AssignedAgent { get; set; } = string.Empty;
    public int AttemptNumber { get; set; }
    public int StepTryNumber { get; set; }
    public string Status { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string FailureReason { get; set; } = string.Empty;
}
