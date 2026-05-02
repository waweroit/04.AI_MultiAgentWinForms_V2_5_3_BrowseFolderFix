using System;

namespace MultiAgentOllamaWinForms.Logging;

public sealed class AppLogger : IAppLogger
{
    public event Action<string, bool>? MessageLogged;

    public void Info(string message) => Write("INFO", message, false);
    public void Debug(string message) => Write("DEBUG", message, true);
    public void Error(string message) => Write("ERROR", message, false);

    private void Write(string level, string message, bool isDebug)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {level}: {message}";
        MessageLogged?.Invoke(line, isDebug);
    }
}
