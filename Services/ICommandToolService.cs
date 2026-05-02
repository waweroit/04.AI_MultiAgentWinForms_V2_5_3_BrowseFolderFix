using System.Threading;
using System.Threading.Tasks;
using MultiAgentOllamaWinForms.Models;

namespace MultiAgentOllamaWinForms.Services;

public interface ICommandToolService
{
    Task<ToolCallResultDto> ExecuteCommandAsync(ToolCallRequestDto request, CancellationToken cancellationToken);
}
