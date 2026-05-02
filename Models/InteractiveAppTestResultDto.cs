namespace MultiAgentOllamaWinForms.Models;

public sealed class InteractiveAppTestResultDto
{
    public bool Started { get; set; }
    public bool Exited { get; set; }
    public int? ProcessId { get; set; }
    public int? ExitCode { get; set; }
    public string Notes { get; set; } = string.Empty;
}
