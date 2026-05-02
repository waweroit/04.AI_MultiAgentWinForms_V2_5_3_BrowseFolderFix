using System.Collections.Generic;

namespace MultiAgentOllamaWinForms.Models;

public sealed class PlanStepDto
{
    public int StepNumber { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string AssignedAgent { get; set; } = string.Empty;
    public List<string> SuccessCriteria { get; set; } = new();
    public List<string> AllowedTools { get; set; } = new();
    public int MaxRetries { get; set; } = 2;
    public int RetryCount { get; set; }
    public int ExecutionCount { get; set; }
    public bool RollbackAttempted { get; set; }
    public string Status { get; set; } = "Pending";
}
