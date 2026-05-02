namespace MultiAgentOllamaWinForms.Models;

public sealed class ToolCallResultDto
{
    public bool Success { get; set; }
    public string ToolName { get; set; } = string.Empty;
    public string Result { get; set; } = string.Empty;
}
