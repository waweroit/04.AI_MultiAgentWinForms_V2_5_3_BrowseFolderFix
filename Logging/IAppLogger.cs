using System;

namespace MultiAgentOllamaWinForms.Logging;

public interface IAppLogger
{
    event Action<string, bool>? MessageLogged;
    void Info(string message);
    void Debug(string message);
    void Error(string message);
}
