using System;

namespace MultiAgentOllamaWinForms.Models;

public sealed class KnowledgeEntryDto
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Category { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Guidance { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public string ToolName { get; set; } = string.Empty;
    public string ErrorSignature { get; set; } = string.Empty;
    public string WindowClassName { get; set; } = string.Empty;
    public string WindowTitle { get; set; } = string.Empty;
    public int SuccessCount { get; set; }
    public int FailureCount { get; set; }
    public double Score { get; set; }
    public bool Approved { get; set; } = true;
    public DateTimeOffset LastSeenUtc { get; set; } = DateTimeOffset.UtcNow;
}
