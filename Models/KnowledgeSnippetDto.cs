namespace MultiAgentOllamaWinForms.Models;

public sealed class KnowledgeSnippetDto
{
    public string Category { get; set; } = string.Empty;
    public string Guidance { get; set; } = string.Empty;
    public double Score { get; set; }
}
