using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MultiAgentOllamaWinForms.Models;

namespace MultiAgentOllamaWinForms.Services;

public interface IExperienceStoreService
{
    Task<IReadOnlyList<KnowledgeSnippetDto>> RetrieveHintsAsync(string taskText, string agentName, string executablePathHint, string currentToolName, string currentError, int maxItems, CancellationToken cancellationToken);
    Task DistillAttemptAsync(WorkflowRunContextDto context, AttemptResultDto attempt, CancellationToken cancellationToken);
}
