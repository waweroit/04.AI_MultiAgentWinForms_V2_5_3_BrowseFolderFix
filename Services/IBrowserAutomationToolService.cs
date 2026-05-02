using System.Threading;
using System.Threading.Tasks;
using MultiAgentOllamaWinForms.Models;

namespace MultiAgentOllamaWinForms.Services;

public interface IBrowserAutomationToolService
{
    Task<ToolCallResultDto> ExecuteAsync(ToolCallRequestDto request, CancellationToken cancellationToken);
}
