namespace MultiAgentOllamaWinForms.Models;

public sealed class UserTaskRequest
{
    public string TaskText { get; set; } = string.Empty;
    public string WorkspaceRoot { get; set; } = string.Empty;
}
