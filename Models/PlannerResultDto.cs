using System.Collections.Generic;

namespace MultiAgentOllamaWinForms.Models;

public sealed class PlannerResultDto
{
    public bool Success { get; set; }
    public string Assumptions { get; set; } = string.Empty;
    public string StrategySummary { get; set; } = string.Empty;
    public List<PlanStepDto> Steps { get; set; } = new();
    public string PlannerNotes { get; set; } = string.Empty;
    public string SupervisorNotes { get; set; } = string.Empty;
}
