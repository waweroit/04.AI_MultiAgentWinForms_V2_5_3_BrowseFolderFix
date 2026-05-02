using System.Collections.Generic;

namespace MultiAgentOllamaWinForms.Models;

public sealed class ApplicationScanResultDto
{
    public bool StartedProcess { get; set; }
    public int? ProcessId { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public string MainWindowTitle { get; set; } = string.Empty;
    public string ActiveWindowTitle { get; set; } = string.Empty;
    public string ScreenshotPath { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public ApplicationWindowInfoDto? MainWindow { get; set; }
    public ApplicationWindowInfoDto? ActiveWindow { get; set; }
    public List<ApplicationWindowInfoDto> TopLevelWindows { get; set; } = new();
    public List<ApplicationWindowInfoDto> ChildWindows { get; set; } = new();
}
