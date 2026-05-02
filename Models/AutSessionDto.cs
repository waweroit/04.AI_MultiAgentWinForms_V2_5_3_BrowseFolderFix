using System;

namespace MultiAgentOllamaWinForms.Models;

public sealed class AutSessionDto
{
    public string SessionId { get; set; } = Guid.NewGuid().ToString("N");
    public string ExecutablePath { get; set; } = string.Empty;
    public int ProcessId { get; set; }
    public string MainWindowTitle { get; set; } = string.Empty;
    public string MainWindowHandle { get; set; } = string.Empty;
    public string CurrentTopWindowTitle { get; set; } = string.Empty;
    public string CurrentTopWindowHandle { get; set; } = string.Empty;
    public bool HasModalDialog { get; set; }
    public string ModalWindowTitle { get; set; } = string.Empty;
    public string ModalWindowHandle { get; set; } = string.Empty;
    public DateTimeOffset StartedUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastSeenUtc { get; set; } = DateTimeOffset.UtcNow;

    public bool BrowserSessionActive { get; set; }
    public string BrowserSessionId { get; set; } = string.Empty;
    public string BrowserUrl { get; set; } = string.Empty;
    public string BrowserTitle { get; set; } = string.Empty;
    public bool BrowserAuthLikely { get; set; }
    public bool BrowserLoginScreenVisible { get; set; }
    public string BrowserVisibleTextSample { get; set; } = string.Empty;
}
