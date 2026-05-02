using System.Threading;
using System.Threading.Tasks;
using MultiAgentOllamaWinForms.Models;

namespace MultiAgentOllamaWinForms.Services;

public interface IFileToolService
{
    Task<ToolCallResultDto> ExecuteReadWriteToolAsync(ToolCallRequestDto request, CancellationToken cancellationToken);
    Task<ToolCallResultDto> ExecuteReadOnlyToolAsync(ToolCallRequestDto request, CancellationToken cancellationToken);
}
