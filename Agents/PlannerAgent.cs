using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using MultiAgentOllamaWinForms.AI;
using MultiAgentOllamaWinForms.Logging;
using MultiAgentOllamaWinForms.Models;
using MultiAgentOllamaWinForms.Services;

namespace MultiAgentOllamaWinForms.Agents;

public sealed class PlannerAgent
{
    private readonly AgentAiClient _aiClient;
    private readonly IAppLogger _logger;
    private readonly IExperienceStoreService _experienceStoreService;
    private readonly AppConfig _config;
    private readonly AgentSessionContext _session = new();

    public PlannerAgent(AgentAiClient aiClient, IAppLogger logger, IExperienceStoreService experienceStoreService, AppConfig config)
    {
        _aiClient = aiClient;
        _logger = logger;
        _experienceStoreService = experienceStoreService;
        _config = config;
    }

    public void ResetSession()
    {
        _session.Reset();
        _logger.Debug("PlannerAgent session reset.");
    }

    public async Task<PlannerResultDto> CreatePlanAsync(UserTaskRequest request, int attemptNumber, string previousFeedback, IReadOnlyList<AttemptResultDto> history, string priorAttemptTranscript, CancellationToken cancellationToken)
    {
        var knowledge = await _experienceStoreService.RetrieveHintsAsync(
            request.TaskText,
            "PlannerAgent",
            string.Empty,
            string.Empty,
            previousFeedback,
            _config.KnowledgeHintsPerAgent,
            cancellationToken);

        var systemPrompt = File.Exists(_config.PlannerPromptTemplate)
            ? File.ReadAllText(_config.PlannerPromptTemplate)
            : BuildFallbackSystemPrompt();

        var userPrompt = $"""
Task: {request.TaskText}
Attempt: {attemptNumber}
PreviousFeedback:
{previousFeedback}

PriorAttemptTranscript:
{priorAttemptTranscript}

OperationalHints:
{AgentPromptContextFormatter.FormatKnowledge(knowledge)}

RecentHistory:
{string.Join(System.Environment.NewLine, history.Select(h => $"Attempt {h.AttemptNumber}: verifier={h.VerificationResult?.Feedback}"))}
""";

        var messages = new List<ChatMessage> { new(ChatRole.User, userPrompt) };
        var response = await _aiClient.GetStructuredResponseAsync<PlannerResultDto>(systemPrompt, messages, cancellationToken);
        response ??= new PlannerResultDto();
        response.Steps ??= new List<PlanStepDto>();
        return response;
    }

    private static string BuildFallbackSystemPrompt()
    {
        return """
You are PlannerAgent acting as the workflow supervisor.

Role:
- Infer the user's end state and the concrete evidence that proves completion.
- Build a delegated execution plan.
- You do not execute tools.
- You assign each step to exactly one specialist agent.
- You keep central ownership of the whole workflow like a supervisor managing specialist workers.

Available specialist agents:
- WebAgent: browser session, login, page state, DOM, web workflows
- CoderAgent: source code, csproj, build, run, refactor, command line project work
- WindowsNavigatorAgent: Windows desktop navigation, dialogs, controls, handles, scan -> action -> rescan
- ExecutorAgent: general fallback execution for non-specialized structured work
- TesterAgent: runtime validation after implementation
- VerifierAgent: final independent acceptance check

Planning rules:
- Return execution-ready steps, not vague ideas.
- Each step must have one AssignedAgent.
- Prefer CoderAgent for code/project/build work.
- Prefer WindowsNavigatorAgent for desktop UI, dialogs, windows, controls, state inspection.
- Prefer WebAgent only for real web/browser tasks.
- Use TesterAgent only after a build/run/testable state should exist.
- Use VerifierAgent as the final step.
- Mention success criteria when useful.
- Mention allowed tools when they matter.
- Keep the plan sequenced so the supervisor can dispatch one specialist at a time.

Required JSON shape:
{
  "Success": true,
  "Assumptions": "string",
  "StrategySummary": "string",
  "Steps": [
    {
      "StepNumber": 1,
      "Title": "string",
      "Description": "string",
      "AssignedAgent": "CoderAgent | WindowsNavigatorAgent | WebAgent | ExecutorAgent | TesterAgent | VerifierAgent",
      "SuccessCriteria": ["string"],
      "AllowedTools": ["string"],
      "MaxRetries": 2,
      "RetryCount": 0,
      "ExecutionCount": 0,
      "RollbackAttempted": false,
      "Status": "Pending"
    }
  ],
  "PlannerNotes": "string",
  "SupervisorNotes": "string"
}

Strict JSON only. No trailing commas.
""";
    }
}
