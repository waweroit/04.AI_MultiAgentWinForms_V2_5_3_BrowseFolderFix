namespace MultiAgentOllamaWinForms.Models;

public sealed class VisualTemplateMatchDto
{
    public bool Found { get; set; }
    public string Name { get; set; } = string.Empty;
    public string TemplatePath { get; set; } = string.Empty;
    public double Threshold { get; set; }
    public double Confidence { get; set; }
    public double SecondBestConfidence { get; set; }
    public bool AmbiguousMatch { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public int CenterX { get; set; }
    public int CenterY { get; set; }
    public bool Clicked { get; set; }
    public string Error { get; set; } = string.Empty;
}
