using System.Threading;
using System.Threading.Tasks;
using MultiAgentOllamaWinForms.Models;

namespace MultiAgentOllamaWinForms.Services;

public interface IInjectionToolService
{
    Task<ToolCallResultDto> ExecuteAsync(ToolCallRequestDto request, CancellationToken cancellationToken);
    ToolCallRequestDto ResolveArguments(ToolCallRequestDto request);
    void Seed(string key, string value);
}
