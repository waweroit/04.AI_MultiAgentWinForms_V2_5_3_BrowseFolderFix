using System.Collections.Generic;

namespace MultiAgentOllamaWinForms.Models;

public sealed class DesktopSnapshotDto
{
    public int ProcessId { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public bool StartedProcess { get; set; }
    public string ScreenshotPath { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public DesktopMouseStateDto Mouse { get; set; } = new();
    public DesktopWindowStateDto? ActiveWindow { get; set; }
    public DesktopElementStateDto? FocusedElement { get; set; }
    public List<DesktopWindowStateDto> TopLevelWindows { get; set; } = new();
    public List<DesktopElementStateDto> CandidateElements { get; set; } = new();
}

public sealed class DesktopMouseStateDto
{
    public int X { get; set; }
    public int Y { get; set; }
}

public sealed class DesktopWindowStateDto
{
    public string Handle { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string ClassName { get; set; } = string.Empty;
    public bool Visible { get; set; }
    public bool Enabled { get; set; }
    public bool IsForegroundWindow { get; set; }
    public bool IsMainWindow { get; set; }
    public int Left { get; set; }
    public int Top { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
}

public sealed class DesktopElementStateDto
{
    public string Handle { get; set; } = string.Empty;
    public string ParentHandle { get; set; } = string.Empty;
    public string RootHandle { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public string ClassName { get; set; } = string.Empty;
    public string ControlType { get; set; } = string.Empty;
    public string AutomationId { get; set; } = string.Empty;
    public bool IsVisible { get; set; }
    public bool IsEnabled { get; set; }
    public bool IsKeyboardFocusable { get; set; }
    public bool IsFocused { get; set; }
    public bool IsOffscreen { get; set; }
    public bool SupportsInvoke { get; set; }
    public bool SupportsValue { get; set; }
    public bool SupportsSelectionItem { get; set; }
    public bool SupportsExpandCollapse { get; set; }
    public bool SupportsToggle { get; set; }
    public string PreferredAction { get; set; } = string.Empty;
    public int Left { get; set; }
    public int Top { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
}
