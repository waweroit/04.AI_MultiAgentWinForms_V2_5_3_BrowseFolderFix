using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MultiAgentOllamaWinForms.Models;

namespace MultiAgentOllamaWinForms.Services;

public interface IWorklogService
{
    Task InitializeRunAsync(WorkflowRunContextDto context, CancellationToken cancellationToken);
    Task AppendAsync(WorklogEntryDto entry, CancellationToken cancellationToken);
    Task<IReadOnlyList<WorklogEntryDto>> ReadRunEntriesAsync(string runId, CancellationToken cancellationToken);
}
