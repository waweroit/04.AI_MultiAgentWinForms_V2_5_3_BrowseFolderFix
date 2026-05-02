namespace MultiAgentOllamaWinForms.Models;

public sealed class SupervisorDecisionDto
{
    public string DecisionType { get; set; } = string.Empty;
    public int StepNumber { get; set; }
    public string AssignedAgent { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
}
