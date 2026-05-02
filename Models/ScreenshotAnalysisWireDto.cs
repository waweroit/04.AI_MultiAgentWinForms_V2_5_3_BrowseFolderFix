using System.Collections.Generic;

namespace MultiAgentOllamaWinForms.Models;

public sealed class ScreenshotAnalysisWireDto
{
    public string Summary { get; set; } = string.Empty;
    public string PrimaryWindowTitle { get; set; } = string.Empty;
    public string DialogTitle { get; set; } = string.Empty;
    public bool ModalDialogLikely { get; set; }
    public bool ErrorMessageLikely { get; set; }
    public string VisibleControlsSummary { get; set; } = string.Empty;
    public string SuggestedNextAction { get; set; } = string.Empty;
    public List<string> Observations { get; set; } = new();
}
