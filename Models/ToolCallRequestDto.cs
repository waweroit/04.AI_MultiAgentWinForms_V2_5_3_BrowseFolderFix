using System.Collections.Generic;

namespace MultiAgentOllamaWinForms.Models;

public sealed class ToolCallRequestDto
{
    public string ToolName { get; set; } = string.Empty;
    public Dictionary<string, string> Arguments { get; set; } = new();
    public string Reason { get; set; } = string.Empty;
}
