using System.Threading;
using System.Threading.Tasks;
using MultiAgentOllamaWinForms.Models;

namespace MultiAgentOllamaWinForms.Services;

public interface IApplicationSessionService
{
    AutSessionDto? Current { get; }
    void Clear();
    Task<bool> TryRegisterFromToolResultAsync(string executablePath, string toolResult, CancellationToken cancellationToken);
    bool HasReusableAuthenticatedBrowserSession();
    bool HasAnyReusableBrowserSession();
    string GetPreferredBrowserSessionId();
    string BuildSessionHint();
}
