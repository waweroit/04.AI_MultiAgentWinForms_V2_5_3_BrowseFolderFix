using System.Threading;
using System.Threading.Tasks;
using MultiAgentOllamaWinForms.Models;

namespace MultiAgentOllamaWinForms.Services
{
    public interface IPowerShellToolService
    {
        Task<ToolCallResultDto> ExecutePowerShellAsync(ToolCallRequestDto request, CancellationToken cancellationToken);
    }
}