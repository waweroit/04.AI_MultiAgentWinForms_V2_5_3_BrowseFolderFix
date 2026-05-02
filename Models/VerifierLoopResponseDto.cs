using System.Collections.Generic;
using System.Text.Json;

namespace MultiAgentOllamaWinForms.Models;

public sealed class VerifierLoopResponseDto
{
    public string Mode { get; set; } = string.Empty;
    public ToolCallRequestDto? ToolCall { get; set; }
    public VerificationResultDto? FinalResult { get; set; }

    // Compatibility for models that return a bare tool call instead of the required envelope:
    // { "ToolName": "...", "Arguments": { ... }, "Reason": "..." }
    public string ToolName { get; set; } = string.Empty;
    public Dictionary<string, JsonElement> Arguments { get; set; } = new();
    public string Reason { get; set; } = string.Empty;
}
