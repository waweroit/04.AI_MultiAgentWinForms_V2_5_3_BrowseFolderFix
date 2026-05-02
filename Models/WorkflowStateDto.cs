using System.Collections.Generic;

namespace MultiAgentOllamaWinForms.Models;

public sealed class WorkflowStateDto
{
    public string RunId { get; set; } = string.Empty;
    public int AttemptNumber { get; set; }
    public string UserTask { get; set; } = string.Empty;
    public List<PlanStepDto> Steps { get; set; } = new();
    public int CurrentStepIndex { get; set; }
    public List<StepExecutionRecordDto> History { get; set; } = new();
    public List<string> KnownFailures { get; set; } = new();
    public bool VerificationRequested { get; set; }
    public bool Completed { get; set; }
}
