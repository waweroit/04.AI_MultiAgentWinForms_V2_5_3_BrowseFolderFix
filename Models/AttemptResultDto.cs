namespace MultiAgentOllamaWinForms.Models;

public sealed class AttemptResultDto
{
    public int AttemptNumber { get; set; }
    public PlannerResultDto? PlannerResult { get; set; }
    public ExecutorResultDto? WebAgentResult { get; set; }
    public ExecutorResultDto? ExecutorResult { get; set; }
    public TesterResultDto? TesterResult { get; set; }
    public VerificationResultDto? VerificationResult { get; set; }
    public bool Success => VerificationResult?.Accepted == true;
    public string WorklogRunId { get; set; } = string.Empty;
}
