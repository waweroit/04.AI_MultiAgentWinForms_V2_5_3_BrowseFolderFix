using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MultiAgentOllamaWinForms.Agents;
using MultiAgentOllamaWinForms.Logging;
using MultiAgentOllamaWinForms.Models;
using MultiAgentOllamaWinForms.Services;

namespace MultiAgentOllamaWinForms.Orchestration;

internal enum AttemptFailureKind
{
    None,
    InvalidAgentOutput,
    ToolUsageFailure,
    EnvironmentBlocker,
    PlanGap,
    VerificationOnlyFailure,
    TransientExecutionFailure
}

internal enum NextAttemptDirective
{
    RetrySameStrategy,
    ReplanSoft,
    ReplanHard
}

public sealed class AgentWorkflowCoordinator
{
    private readonly PlannerAgent _plannerAgent;
    private readonly WebAgent _webAgent;
    private readonly ExecutorAgent _executorAgent;
    private readonly ExecutorAgent _coderExecutorAgent;
    private readonly ExecutorAgent _windowsNavigatorExecutorAgent;
    private readonly ExecutorAgent? _executorFallbackAgent;
    private readonly ExecutorAgent? _coderFallbackExecutorAgent;
    private readonly ExecutorAgent? _windowsNavigatorFallbackExecutorAgent;
    private readonly TesterAgent _testerAgent;
    private readonly TesterAgent? _testerFallbackAgent;
    private readonly VerifierAgent _verifierAgent;
    private readonly VerifierAgent? _verifierFallbackAgent;
    private readonly IWorklogService _worklogService;
    private readonly IExperienceStoreService _experienceStoreService;
    private readonly IApplicationSessionService _applicationSessionService;
    private readonly IScreenshotAnalysisService _screenshotAnalysisService;
    private readonly IAppLogger _logger;
    private readonly AppConfig _config;

    public AgentWorkflowCoordinator(
        PlannerAgent plannerAgent,
        WebAgent webAgent,
        ExecutorAgent executorAgent,
        ExecutorAgent coderExecutorAgent,
        ExecutorAgent windowsNavigatorExecutorAgent,
        TesterAgent testerAgent,
        VerifierAgent verifierAgent,
        IWorklogService worklogService,
        IExperienceStoreService experienceStoreService,
        IApplicationSessionService applicationSessionService,
        IScreenshotAnalysisService screenshotAnalysisService,
        IAppLogger logger,
        AppConfig config,
        ExecutorAgent? executorFallbackAgent = null,
        ExecutorAgent? coderFallbackExecutorAgent = null,
        ExecutorAgent? windowsNavigatorFallbackExecutorAgent = null,
        TesterAgent? testerFallbackAgent = null,
        VerifierAgent? verifierFallbackAgent = null)
    {
        _plannerAgent = plannerAgent;
        _webAgent = webAgent;
        _executorAgent = executorAgent;
        _coderExecutorAgent = coderExecutorAgent;
        _windowsNavigatorExecutorAgent = windowsNavigatorExecutorAgent;
        _executorFallbackAgent = executorFallbackAgent;
        _coderFallbackExecutorAgent = coderFallbackExecutorAgent;
        _windowsNavigatorFallbackExecutorAgent = windowsNavigatorFallbackExecutorAgent;
        _testerAgent = testerAgent;
        _testerFallbackAgent = testerFallbackAgent;
        _verifierAgent = verifierAgent;
        _verifierFallbackAgent = verifierFallbackAgent;
        _worklogService = worklogService;
        _experienceStoreService = experienceStoreService;
        _applicationSessionService = applicationSessionService;
        _screenshotAnalysisService = screenshotAnalysisService;
        _logger = logger;
        _config = config;
    }

    public async Task<WorkflowResultDto> RunAsync(UserTaskRequest request, CancellationToken cancellationToken)
    {
        var runContext = BuildRunContext(request);
        await _worklogService.InitializeRunAsync(runContext, cancellationToken);

        var attempts = new List<AttemptResultDto>();
        var previousFeedback = string.Empty;

        ResetWorkflowState();

        LogRunStart(runContext, request);

        if (runContext.TaskKind == TaskKind.StandaloneImageAnalysis)
        {
            return await RunStandaloneImageAnalysisAsync(runContext, request, cancellationToken);
        }

        var isWebTask = LooksLikeWebTask(request.TaskText);

        for (var attempt = 1; attempt <= _config.MaxAttempts; attempt++)
        {
            _logger.Info($"=== Attempt {attempt}/{_config.MaxAttempts} ===");

            var attemptResult = await RunAttemptAsync(
                runContext,
                request,
                attempt,
                previousFeedback,
                attempts,
                isWebTask,
                cancellationToken);

            attempts.Add(attemptResult);
            await _experienceStoreService.DistillAttemptAsync(runContext, attemptResult, cancellationToken);

            var verifierResult = attemptResult.VerificationResult;
            if (verifierResult?.Accepted == true)
            {
                return BuildSuccessfulWorkflowResult(runContext, attemptResult, attempts);
            }

            var directive = DecideNextAttempt(attemptResult, attempts);
            previousFeedback = BuildPlannerFeedbackForNextAttempt(attemptResult, attempts, directive);
            ApplyRecoveryPolicy(directive);

            _logger.Info($"Next attempt directive: {directive}");
            _logger.Debug($"Next planner feedback: {previousFeedback}");
        }

        return BuildFailedWorkflowResult(runContext, attempts);
    }

    private WorkflowRunContextDto BuildRunContext(UserTaskRequest request)
    {
        var taskKind = TaskClassifier.Classify(request.TaskText);
        var primaryTargetPath = taskKind switch
        {
            TaskKind.StandaloneImageAnalysis => TaskClassifier.TryExtractStandaloneImagePath(request.TaskText) ?? string.Empty,
            TaskKind.ApplicationGuiTest => TaskClassifier.TryExtractExecutablePath(request.TaskText) ?? string.Empty,
            _ => string.Empty
        };

        var runId = Guid.NewGuid().ToString("N");
        return new WorkflowRunContextDto
        {
            RunId = runId,
            TaskText = request.TaskText,
            WorkspaceRoot = request.WorkspaceRoot,
            TaskKind = taskKind,
            PrimaryTargetPath = primaryTargetPath,
            BrowserSessionId = $"run-{runId}-browser"
        };
    }

    private void ResetWorkflowState()
    {
        _plannerAgent.ResetSession();
        _applicationSessionService.Clear();
    }

    private void LogRunStart(WorkflowRunContextDto runContext, UserTaskRequest request)
    {
        _logger.Info("Workflow started.");
        _logger.Debug($"RunId: {runContext.RunId}");
        _logger.Debug($"WorkspaceRoot: {request.WorkspaceRoot}");
        _logger.Debug($"TaskKind: {runContext.TaskKind}");
        _logger.Debug($"PrimaryTargetPath: {runContext.PrimaryTargetPath}");
        _logger.Debug($"CanonicalBrowserSessionId: {runContext.BrowserSessionId}");
        _logger.Debug($"UserTask: {request.TaskText}");
        _logger.Info($"Global RAG is active under: {Path.Combine(AppContext.BaseDirectory, _config.AgentKnowledgeDirectoryName, "knowledge")}");
    }

    private async Task<AttemptResultDto> RunAttemptAsync(
        WorkflowRunContextDto runContext,
        UserTaskRequest request,
        int attemptNumber,
        string previousFeedback,
        IReadOnlyList<AttemptResultDto> attempts,
        bool isWebTask,
        CancellationToken cancellationToken)
    {
        var attemptResult = new AttemptResultDto
        {
            AttemptNumber = attemptNumber,
            WorklogRunId = runContext.RunId
        };

        try
        {
            await AppendAttemptStartWorklogAsync(runContext, request, attemptNumber, cancellationToken);

            var priorAttemptTranscript = await BuildPriorAttemptTranscriptAsync(runContext, attemptNumber, cancellationToken);
            var plannerResult = await _plannerAgent.CreatePlanAsync(request, attemptNumber, previousFeedback, attempts, priorAttemptTranscript, cancellationToken);
            plannerResult = NormalizePlannerResult(plannerResult, request, runContext, isWebTask);
            attemptResult.PlannerResult = plannerResult;
            _logger.Debug($"PlannerAgent result: {Serialize(plannerResult)}");

            var workflowState = BuildWorkflowState(runContext, request, attemptNumber, plannerResult);

            var webAgentResult = new ExecutorResultDto
            {
                Success = false,
                OutputSummary = "WebAgent was not executed for this attempt.",
                DetailedResult = "No web step has been executed yet."
            };

            var executorResult = new ExecutorResultDto
            {
                Success = false,
                OutputSummary = "No execution step has been executed yet.",
                DetailedResult = "Waiting for delegated execution."
            };

            var testerResult = new TesterResultDto
            {
                Passed = false,
                Skipped = true,
                OutputSummary = "Tester not executed yet.",
                DetailedResult = "Waiting for delegated validation."
            };

            VerificationResultDto? verifierResult = null;

            while (!workflowState.Completed)
            {
                var decision = DecideSupervisorAction(workflowState);
                _logger.Info($"Supervisor decision: {decision.DecisionType} | step={decision.StepNumber} | agent={decision.AssignedAgent} | reason={decision.Reason}");

                switch (decision.DecisionType)
                {
                    case "ExecuteStep":
                    {
                        var step = workflowState.Steps[workflowState.CurrentStepIndex];
                        step.Status = "InProgress";
                        step.ExecutionCount++;
                        var assignedAgent = ResolveAssignedAgentForStep(step, runContext, request, isWebTask);
                        step.AssignedAgent = assignedAgent;
                        runContext.CurrentAssignedAgent = assignedAgent;
                        runContext.CurrentStepTitle = step.Title ?? string.Empty;
                        var scopedPlan = BuildStepScopedPlan(plannerResult, step);

                        switch (assignedAgent)
                        {
                            case "WebAgent":
                                webAgentResult = attemptNumber > 1 && _applicationSessionService.HasAnyReusableBrowserSession()
                                    ? BuildReusableWebSessionResult()
                                    : await _webAgent.ExecuteAsync(runContext, request, scopedPlan, attemptNumber, attempts, cancellationToken);
                                step.Status = webAgentResult.Success ? "Completed" : "Failed";
                                attemptResult.WebAgentResult = webAgentResult;
                                AppendStepHistory(workflowState, step, assignedAgent, step.Status, webAgentResult.OutputSummary, webAgentResult.FailureReason);
                                _logger.Debug($"WebAgent summary: {webAgentResult.OutputSummary}");
                                if (webAgentResult.Success)
                                {
                                    workflowState.CurrentStepIndex++;
                                }
                                else
                                {
                                    workflowState.KnownFailures.Add($"Step {step.StepNumber} failed in {assignedAgent}: {webAgentResult.FailureReason.Or(webAgentResult.OutputSummary)}");
                                }
                                break;

                            case "CoderAgent":
                            case "WindowsNavigatorAgent":
                            case "ExecutorAgent":
                                var stepExecutorResult = await ExecuteScopedExecutionStepAsync(
                                    assignedAgent,
                                    runContext,
                                    request,
                                    scopedPlan,
                                    webAgentResult,
                                    attemptNumber,
                                    attempts,
                                    cancellationToken);

                                executorResult = MergeExecutorStepResults(executorResult, stepExecutorResult, step);
                                step.Status = stepExecutorResult.Success ? "Completed" : "Failed";
                                attemptResult.ExecutorResult = executorResult;
                                AppendStepHistory(workflowState, step, assignedAgent, step.Status, stepExecutorResult.OutputSummary, stepExecutorResult.FailureReason);
                                _logger.Debug($"{assignedAgent} summary: {stepExecutorResult.OutputSummary}");
                                if (stepExecutorResult.Success)
                                {
                                    workflowState.CurrentStepIndex++;
                                }
                                else
                                {
                                    workflowState.KnownFailures.Add($"Step {step.StepNumber} failed in {assignedAgent}: {stepExecutorResult.FailureReason.Or(stepExecutorResult.OutputSummary)}");
                                }
                                break;

                            case "TesterAgent":
                                var stepTesterResult = await RunTesterStageAsync(
                                    runContext,
                                    request,
                                    scopedPlan,
                                    webAgentResult,
                                    executorResult,
                                    attemptNumber,
                                    attempts,
                                    cancellationToken);

                                testerResult = MergeTesterStepResults(testerResult, stepTesterResult, step);
                                step.Status = stepTesterResult.Passed ? "Completed" : (stepTesterResult.Skipped ? "Skipped" : "Failed");
                                attemptResult.TesterResult = testerResult;
                                AppendStepHistory(workflowState, step, assignedAgent, step.Status, stepTesterResult.OutputSummary, stepTesterResult.FailureReason);
                                _logger.Debug($"Tester summary: {stepTesterResult.OutputSummary}");
                                if (stepTesterResult.Passed || stepTesterResult.Skipped)
                                {
                                    workflowState.CurrentStepIndex++;
                                }
                                else
                                {
                                    workflowState.KnownFailures.Add($"Step {step.StepNumber} failed in {assignedAgent}: {stepTesterResult.FailureReason.Or(stepTesterResult.OutputSummary)}");
                                }
                                break;

                            case "VerifierAgent":
                                verifierResult = await VerifyWithAdaptiveFallbackAsync(
                                    runContext,
                                    request,
                                    scopedPlan,
                                    webAgentResult,
                                    executorResult,
                                    testerResult,
                                    attemptNumber,
                                    attempts,
                                    cancellationToken);

                                verifierResult = NormalizeVerifierResult(verifierResult, executorResult, testerResult);
                                step.Status = verifierResult.Accepted ? "Completed" : "Failed";
                                attemptResult.VerificationResult = verifierResult;
                                AppendStepHistory(workflowState, step, assignedAgent, step.Status, verifierResult.Summary, verifierResult.Feedback);
                                workflowState.Completed = true;
                                _logger.Debug($"Verifier decision: accepted={verifierResult.Accepted}");
                                _logger.Debug($"Verifier feedback: {verifierResult.Feedback}");
                                break;
                        }

                        break;
                    }

                    case "RetryStep":
                    {
                        var step = workflowState.Steps[workflowState.CurrentStepIndex];
                        step.RetryCount++;
                        step.Status = "Pending";
                        AppendStepHistory(workflowState, step, step.AssignedAgent, "Retrying", $"Retrying step after failure. Retry {step.RetryCount}/{step.MaxRetries}.", string.Empty);
                        break;
                    }

                    case "RollbackStep":
                    {
                        var failedStep = workflowState.Steps[workflowState.CurrentStepIndex];
                        failedStep.RollbackAttempted = true;
                        failedStep.Status = "Pending";
                        failedStep.RetryCount = 0;

                        if (workflowState.CurrentStepIndex > 0)
                        {
                            workflowState.CurrentStepIndex--;
                            var previousStep = workflowState.Steps[workflowState.CurrentStepIndex];
                            previousStep.Status = "Pending";
                            AppendStepHistory(workflowState, failedStep, failedStep.AssignedAgent, "Rollback", $"Rolled back to step {previousStep.StepNumber} after exhausting retries.", string.Empty);
                        }
                        else
                        {
                            workflowState.Completed = true;
                            verifierResult = BuildDelegationFailureVerification(failedStep, failedStep.AssignedAgent, "Rollback requested but there is no prior step to recover.", string.Empty);
                        }
                        break;
                    }

                    case "Verify":
                        verifierResult = await VerifyWithAdaptiveFallbackAsync(
                            runContext,
                            request,
                            plannerResult,
                            webAgentResult,
                            executorResult,
                            testerResult,
                            attemptNumber,
                            attempts,
                            cancellationToken);
                        verifierResult = NormalizeVerifierResult(verifierResult, executorResult, testerResult);
                        attemptResult.VerificationResult = verifierResult;
                        workflowState.Completed = true;
                        _logger.Debug($"Verifier decision: accepted={verifierResult.Accepted}");
                        _logger.Debug($"Verifier feedback: {verifierResult.Feedback}");
                        break;

                    case "FailAttempt":
                        var activeStep = workflowState.CurrentStepIndex < workflowState.Steps.Count
                            ? workflowState.Steps[workflowState.CurrentStepIndex]
                            : workflowState.Steps.Last();
                        verifierResult = BuildDelegationFailureVerification(
                            activeStep,
                            activeStep.AssignedAgent,
                            "Supervisor stopped the attempt after exhausting step-level recovery.",
                            string.Join(Environment.NewLine, workflowState.KnownFailures.TakeLast(5)));
                        attemptResult.VerificationResult = verifierResult;
                        workflowState.Completed = true;
                        break;

                    case "Complete":
                        workflowState.Completed = true;
                        break;
                }
            }

            attemptResult.WebAgentResult ??= webAgentResult;
            attemptResult.ExecutorResult ??= executorResult;
            attemptResult.TesterResult ??= testerResult;

            if (verifierResult is null)
            {
                verifierResult = await VerifyWithAdaptiveFallbackAsync(
                    runContext,
                    request,
                    plannerResult,
                    webAgentResult,
                    executorResult,
                    testerResult,
                    attemptNumber,
                    attempts,
                    cancellationToken);

                verifierResult = NormalizeVerifierResult(verifierResult, executorResult, testerResult);
            }

            attemptResult.VerificationResult = verifierResult;
            _logger.Debug($"Verifier decision: accepted={verifierResult.Accepted}");
            _logger.Debug($"Verifier feedback: {verifierResult.Feedback}");

            return attemptResult;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.Error($"Błąd w próbie {attemptNumber}: {ex}");

            attemptResult.VerificationResult ??= new VerificationResultDto
            {
                Accepted = false,
                Summary = "Próba zakończona wyjątkiem.",
                Feedback = ex.Message
            };

            return attemptResult;
        }
    }

    private static PlannerResultDto NormalizePlannerResult(PlannerResultDto plannerResult, UserTaskRequest request, WorkflowRunContextDto runContext, bool isWebTask)
    {
        plannerResult ??= new PlannerResultDto();
        plannerResult.Steps ??= new List<PlanStepDto>();

        if (plannerResult.Steps.Count == 0)
        {
            plannerResult.Steps.Add(new PlanStepDto
            {
                StepNumber = 1,
                Title = "Primary execution",
                Description = "Execute the main task using the most appropriate specialist agent.",
                AssignedAgent = GuessDefaultAssignedAgent(runContext, request, isWebTask),
                MaxRetries = 2,
                RetryCount = 0,
                ExecutionCount = 0,
                RollbackAttempted = false,
                Status = "Pending"
            });

            plannerResult.Steps.Add(new PlanStepDto
            {
                StepNumber = 2,
                Title = "Validation",
                Description = "Validate the produced state using TesterAgent when runtime validation is needed.",
                AssignedAgent = "TesterAgent",
                MaxRetries = 1,
                RetryCount = 0,
                ExecutionCount = 0,
                RollbackAttempted = false,
                Status = "Pending"
            });
        }

        for (var i = 0; i < plannerResult.Steps.Count; i++)
        {
            var step = plannerResult.Steps[i] ?? new PlanStepDto();
            if (step.StepNumber <= 0)
            {
                step.StepNumber = i + 1;
            }

            step.Title ??= string.Empty;
            step.Description ??= string.Empty;
            step.AssignedAgent ??= string.Empty;
            step.SuccessCriteria ??= new List<string>();
            step.AllowedTools ??= new List<string>();
            step.MaxRetries = step.MaxRetries <= 0 ? 2 : step.MaxRetries;
            step.RetryCount = step.RetryCount < 0 ? 0 : step.RetryCount;
            step.ExecutionCount = step.ExecutionCount < 0 ? 0 : step.ExecutionCount;
            step.Status = string.IsNullOrWhiteSpace(step.Status) ? "Pending" : step.Status;
            plannerResult.Steps[i] = step;
        }

        if (!plannerResult.Steps.Any(x => string.Equals(x.AssignedAgent, "VerifierAgent", StringComparison.OrdinalIgnoreCase)))
        {
            plannerResult.Steps.Add(new PlanStepDto
            {
                StepNumber = plannerResult.Steps.Max(x => x.StepNumber) + 1,
                Title = "Final verification",
                Description = "Independent acceptance check after delegated execution is complete.",
                AssignedAgent = "VerifierAgent",
                MaxRetries = 1,
                RetryCount = 0,
                ExecutionCount = 0,
                RollbackAttempted = false,
                Status = "Pending"
            });
        }

        return plannerResult;
    }

    private static string GuessDefaultAssignedAgent(WorkflowRunContextDto runContext, UserTaskRequest request, bool isWebTask)
    {
        if (isWebTask)
        {
            return "WebAgent";
        }

        if (runContext.TaskKind == TaskKind.CodeProjectTask || TaskClassifier.IsCodingLikeRequest(request.TaskText))
        {
            return "CoderAgent";
        }

        if (runContext.TaskKind == TaskKind.ApplicationGuiTest || TaskClassifier.IsWindowsWorkflowLikeRequest(request.TaskText))
        {
            return "WindowsNavigatorAgent";
        }

        return "ExecutorAgent";
    }

    private string ResolveAssignedAgentForStep(PlanStepDto step, WorkflowRunContextDto runContext, UserTaskRequest request, bool isWebTask)
    {
        if (!string.IsNullOrWhiteSpace(step.AssignedAgent))
        {
            return CanonicalizeAgentName(step.AssignedAgent);
        }

        var text = $"{step.Title}\n{step.Description}";
        if (ContainsAny(text, "verify", "verification", "acceptance"))
        {
            return "VerifierAgent";
        }

        if (ContainsAny(text, "test", "validate", "runtime", "rescan", "ui validation"))
        {
            return "TesterAgent";
        }

        if (isWebTask || ContainsAny(text, "browser", "page", "login", "dom", "web"))
        {
            return "WebAgent";
        }

        if (ContainsAny(text, "code", "csproj", "compile", "build", "refactor", "project", ".net"))
        {
            return "CoderAgent";
        }

        if (ContainsAny(text, "window", "dialog", "desktop", "handle", "click", "control", "flaui"))
        {
            return "WindowsNavigatorAgent";
        }

        return GuessDefaultAssignedAgent(runContext, request, isWebTask);
    }

    private static string CanonicalizeAgentName(string raw)
    {
        var normalized = raw.Trim();
        if (normalized.Equals("PlannerAgent", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("SupervisorAgent", StringComparison.OrdinalIgnoreCase))
        {
            return "ExecutorAgent";
        }

        if (normalized.Contains("coder", StringComparison.OrdinalIgnoreCase))
        {
            return "CoderAgent";
        }

        if (normalized.Contains("navigator", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("windows", StringComparison.OrdinalIgnoreCase))
        {
            return "WindowsNavigatorAgent";
        }

        if (normalized.Contains("tester", StringComparison.OrdinalIgnoreCase))
        {
            return "TesterAgent";
        }

        if (normalized.Contains("verifier", StringComparison.OrdinalIgnoreCase))
        {
            return "VerifierAgent";
        }

        if (normalized.Contains("web", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("browser", StringComparison.OrdinalIgnoreCase))
        {
            return "WebAgent";
        }

        return "ExecutorAgent";
    }

    private static PlannerResultDto BuildStepScopedPlan(PlannerResultDto fullPlan, PlanStepDto activeStep)
    {
        return new PlannerResultDto
        {
            Success = fullPlan.Success,
            Assumptions = fullPlan.Assumptions,
            StrategySummary = $"Active delegated step: {activeStep.StepNumber}. {activeStep.Title}",
            PlannerNotes = fullPlan.PlannerNotes,
            SupervisorNotes = fullPlan.SupervisorNotes,
            Steps = new List<PlanStepDto>
            {
                new()
                {
                    StepNumber = activeStep.StepNumber,
                    Title = activeStep.Title,
                    Description = activeStep.Description,
                    AssignedAgent = activeStep.AssignedAgent,
                    SuccessCriteria = activeStep.SuccessCriteria?.ToList() ?? new List<string>(),
                    AllowedTools = activeStep.AllowedTools?.ToList() ?? new List<string>(),
                    MaxRetries = activeStep.MaxRetries,
                    RetryCount = activeStep.RetryCount,
                    ExecutionCount = activeStep.ExecutionCount,
                    RollbackAttempted = activeStep.RollbackAttempted,
                    Status = activeStep.Status
                }
            }
        };
    }



    private static WorkflowStateDto BuildWorkflowState(WorkflowRunContextDto runContext, UserTaskRequest request, int attemptNumber, PlannerResultDto plan)
    {
        return new WorkflowStateDto
        {
            RunId = runContext.RunId,
            AttemptNumber = attemptNumber,
            UserTask = request.TaskText,
            Steps = plan.Steps.OrderBy(x => x.StepNumber).ToList(),
            CurrentStepIndex = 0,
            VerificationRequested = false,
            Completed = false
        };
    }

    private static SupervisorDecisionDto DecideSupervisorAction(WorkflowStateDto state)
    {
        if (state.Completed)
        {
            return new SupervisorDecisionDto { DecisionType = "Complete", Reason = "Workflow already marked as completed." };
        }

        while (state.CurrentStepIndex < state.Steps.Count && (state.Steps[state.CurrentStepIndex].Status == "Completed" || state.Steps[state.CurrentStepIndex].Status == "Skipped"))
        {
            state.CurrentStepIndex++;
        }

        if (state.CurrentStepIndex >= state.Steps.Count)
        {
            return new SupervisorDecisionDto { DecisionType = "Verify", Reason = "All delegated steps are complete. Trigger final verification." };
        }

        var step = state.Steps[state.CurrentStepIndex];
        if (step.Status == "Failed")
        {
            if (step.RetryCount < step.MaxRetries)
            {
                return new SupervisorDecisionDto
                {
                    DecisionType = "RetryStep",
                    StepNumber = step.StepNumber,
                    AssignedAgent = step.AssignedAgent,
                    Reason = $"Step failed and still has retry budget {step.RetryCount}/{step.MaxRetries}."
                };
            }

            if (state.CurrentStepIndex > 0 && !step.RollbackAttempted)
            {
                return new SupervisorDecisionDto
                {
                    DecisionType = "RollbackStep",
                    StepNumber = step.StepNumber,
                    AssignedAgent = step.AssignedAgent,
                    Reason = "Step exhausted retries. Roll back one step and re-run the previous completed step once."
                };
            }

            return new SupervisorDecisionDto
            {
                DecisionType = "FailAttempt",
                StepNumber = step.StepNumber,
                AssignedAgent = step.AssignedAgent,
                Reason = "Step exhausted retries and rollback is no longer available."
            };
        }

        return new SupervisorDecisionDto
        {
            DecisionType = "ExecuteStep",
            StepNumber = step.StepNumber,
            AssignedAgent = step.AssignedAgent,
            Reason = "Execute the current delegated step."
        };
    }

    private static void AppendStepHistory(WorkflowStateDto state, PlanStepDto step, string assignedAgent, string status, string summary, string failureReason)
    {
        state.History.Add(new StepExecutionRecordDto
        {
            StepNumber = step.StepNumber,
            Title = step.Title,
            AssignedAgent = assignedAgent,
            AttemptNumber = state.AttemptNumber,
            StepTryNumber = step.ExecutionCount,
            Status = status,
            Summary = summary ?? string.Empty,
            FailureReason = failureReason ?? string.Empty
        });
    }

    private static ExecutorResultDto BuildReusableWebSessionResult()
    {
        return new ExecutorResultDto
        {
            Success = true,
            OutputSummary = "Reusing existing authenticated browser session.",
            DetailedResult = "A prior attempt already established a reusable browser session. Continue from the current state unless a fresh state check proves the session is lost.",
            FailureReason = string.Empty
        };
    }

    private VerificationResultDto BuildDelegationFailureVerification(PlanStepDto step, string assignedAgent, string summary, string failureReason)
    {
        return new VerificationResultDto
        {
            Accepted = false,
            Summary = $"Delegated step {step.StepNumber} failed in {assignedAgent}.",
            Feedback = $"{summary}{Environment.NewLine}{failureReason}".Trim(),
            ValidationNotes = new List<string>
            {
                $"StepTitle={step.Title}",
                $"AssignedAgent={assignedAgent}",
                $"StepStatus={step.Status}"
            }
        };
    }

    private static ExecutorResultDto MergeExecutorStepResults(ExecutorResultDto previous, ExecutorResultDto current, PlanStepDto step)
    {
        if (string.IsNullOrWhiteSpace(previous.OutputSummary) || previous.OutputSummary.StartsWith("No execution step", StringComparison.OrdinalIgnoreCase))
        {
            return current;
        }

        current.DetailedResult = $"Previous execution summary: {previous.OutputSummary}{Environment.NewLine}Current step: {step.Title}{Environment.NewLine}{current.DetailedResult}".Trim();
        current.FilesChanged = previous.FilesChanged.Concat(current.FilesChanged).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        current.ToolExecutions = previous.ToolExecutions.Concat(current.ToolExecutions).ToList();
        return current;
    }

    private static TesterResultDto MergeTesterStepResults(TesterResultDto previous, TesterResultDto current, PlanStepDto step)
    {
        if (string.IsNullOrWhiteSpace(previous.OutputSummary) || previous.OutputSummary.StartsWith("Tester not executed yet", StringComparison.OrdinalIgnoreCase))
        {
            return current;
        }

        current.DetailedResult = $"Previous tester summary: {previous.OutputSummary}{Environment.NewLine}Current step: {step.Title}{Environment.NewLine}{current.DetailedResult}".Trim();
        current.EvidencePaths = previous.EvidencePaths.Concat(current.EvidencePaths).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        current.ToolExecutions = previous.ToolExecutions.Concat(current.ToolExecutions).ToList();
        return current;
    }

    private async Task AppendAttemptStartWorklogAsync(
        WorkflowRunContextDto runContext,
        UserTaskRequest request,
        int attemptNumber,
        CancellationToken cancellationToken)
    {
        await _worklogService.AppendAsync(new WorklogEntryDto
        {
            RunId = runContext.RunId,
            AttemptNumber = attemptNumber,
            AgentName = "Workflow",
            TurnNumber = 0,
            EntryType = "attempt-start",
            InputSummary = request.TaskText,
            Success = true
        }, cancellationToken);
    }

    private async Task<string> BuildPriorAttemptTranscriptAsync(
        WorkflowRunContextDto runContext,
        int attemptNumber,
        CancellationToken cancellationToken)
    {
        if (attemptNumber <= 1)
        {
            return "No prior attempt transcript.";
        }

        var runEntries = await _worklogService.ReadRunEntriesAsync(runContext.RunId, cancellationToken);
        return AgentPromptContextFormatter.FormatAttemptTranscript(runEntries, attemptNumber - 1);
    }

    private async Task<TesterResultDto> RunTesterStageAsync(
        WorkflowRunContextDto runContext,
        UserTaskRequest request,
        PlannerResultDto plan,
        ExecutorResultDto? webAgentResult,
        ExecutorResultDto executorResult,
        int attemptNumber,
        IReadOnlyList<AttemptResultDto> history,
        CancellationToken cancellationToken)
    {
        if (!ShouldRunTester(runContext, executorResult))
        {
            _logger.Info("Tester skipped because executor did not produce a verifiable runtime state.");
            return BuildSkippedTesterResult(runContext, executorResult);
        }

        return await TestWithAdaptiveFallbackAsync(
            runContext,
            request,
            plan,
            webAgentResult,
            executorResult,
            attemptNumber,
            history,
            cancellationToken);
    }

    private bool ShouldRunTester(WorkflowRunContextDto runContext, ExecutorResultDto executorResult)
    {
        if (_applicationSessionService.Current?.ProcessId > 0 || _applicationSessionService.Current?.BrowserSessionActive == true)
        {
            return true;
        }

        if (executorResult.Success && ExecutorLooksRuntimeCapable(runContext, executorResult))
        {
            return true;
        }

        return false;
    }

    private static bool ExecutorLooksRuntimeCapable(WorkflowRunContextDto runContext, ExecutorResultDto executorResult)
    {
        if (executorResult.ToolExecutions?.Any(t =>
                string.Equals(t.ToolName, "StartProcess", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t.ToolName, "RunDotNetProject", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t.ToolName, "RunInteractiveAppTest", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t.ToolName, "ScanApplicationUnderTest", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t.ToolName, "OpenBrowserSession", StringComparison.OrdinalIgnoreCase)) == true)
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(runContext.PrimaryTargetPath) && File.Exists(runContext.PrimaryTargetPath))
        {
            return true;
        }

        var combined = $"{executorResult.OutputSummary}\n{executorResult.DetailedResult}\n{executorResult.FailureReason}";
        if (string.IsNullOrWhiteSpace(combined))
        {
            return false;
        }

        return combined.Contains("ProcessId", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("MainWindow", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("SessionId", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("BrowserSession", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("build succeeded", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("BuildTarget", StringComparison.OrdinalIgnoreCase);
    }

    private static TesterResultDto BuildSkippedTesterResult(WorkflowRunContextDto runContext, ExecutorResultDto executorResult)
    {
        var reason = executorResult.FailureReason.Or(executorResult.OutputSummary);
        return new TesterResultDto
        {
            Passed = false,
            Skipped = true,
            FailureReason = "Tester skipped because no verified AUT runtime state is available yet.",
            OutputSummary = $"Skipped before runtime validation: {reason}",
            DetailedResult = $"Tester skipped because there is no reusable AUT session and executor did not provide strong runtime evidence. TaskKind={runContext.TaskKind}; PrimaryTargetPath='{runContext.PrimaryTargetPath}'; Executor summary: {reason}"
        };
    }

    private WorkflowResultDto BuildSuccessfulWorkflowResult(
        WorkflowRunContextDto runContext,
        AttemptResultDto acceptedAttempt,
        List<AttemptResultDto> attempts)
    {
        return new WorkflowResultDto
        {
            Success = true,
            AttemptsUsed = acceptedAttempt.AttemptNumber,
            RunId = runContext.RunId,
            FinalMessage = $"Zadanie zakończone sukcesem w próbie {acceptedAttempt.AttemptNumber}.",
            FinalOutput = BuildSuccessSummary(
                acceptedAttempt.ExecutorResult ?? new ExecutorResultDto(),
                acceptedAttempt.TesterResult ?? new TesterResultDto(),
                acceptedAttempt.VerificationResult ?? new VerificationResultDto()),
            Attempts = attempts
        };
    }

    private WorkflowResultDto BuildFailedWorkflowResult(
        WorkflowRunContextDto runContext,
        List<AttemptResultDto> attempts)
    {
        return new WorkflowResultDto
        {
            Success = false,
            AttemptsUsed = attempts.Count,
            RunId = runContext.RunId,
            FinalMessage = $"Zadanie nie zostało wykonane poprawnie po {_config.MaxAttempts} próbach.",
            FinalOutput = BuildFailureSummary(attempts),
            Attempts = attempts
        };
    }

    private async Task<ExecutorResultDto> ExecuteScopedExecutionStepAsync(string assignedAgent, WorkflowRunContextDto runContext, UserTaskRequest request, PlannerResultDto plan, ExecutorResultDto? webAgentResult, int attemptNumber, IReadOnlyList<AttemptResultDto> history, CancellationToken cancellationToken)
    {
        try
        {
            var primary = await ExecutePrimaryAgentAsync(assignedAgent, runContext, request, plan, webAgentResult, attemptNumber, history, cancellationToken);
            var fallbackAgent = ResolveExecutorFallbackAgent(assignedAgent);
            if (!ShouldEscalateExecutor(primary) || fallbackAgent is null || !_config.EnableMixedFallbackEscalation)
            {
                return primary;
            }

            _logger.Info($"{assignedAgent} escalated to fallback provider because: {primary.FailureReason.Or(primary.OutputSummary)}");
            var fallback = await fallbackAgent.ExecuteAsync(runContext, request, plan, webAgentResult, attemptNumber, history, cancellationToken);
            return MergeExecutorEscalation(primary, fallback);
        }
        catch (Exception ex) when (ResolveExecutorFallbackAgent(assignedAgent) is not null && _config.EnableMixedFallbackEscalation)
        {
            var fallbackAgent = ResolveExecutorFallbackAgent(assignedAgent)!;
            _logger.Info($"{assignedAgent} escalated to fallback provider because primary raised exception: {ex.Message}");
            var fallback = await fallbackAgent.ExecuteAsync(runContext, request, plan, webAgentResult, attemptNumber, history, cancellationToken);
            if (!fallback.Success)
            {
                fallback.DetailedResult = $"Primary execution exception: {ex.Message}{Environment.NewLine}{Environment.NewLine}{fallback.DetailedResult}".Trim();
            }

            return fallback;
        }
    }

    private async Task<TesterResultDto> TestWithAdaptiveFallbackAsync(WorkflowRunContextDto runContext, UserTaskRequest request, PlannerResultDto plan, ExecutorResultDto? webAgentResult, ExecutorResultDto executorResult, int attemptNumber, IReadOnlyList<AttemptResultDto> history, CancellationToken cancellationToken)
    {
        try
        {
            var primary = await _testerAgent.TestAsync(runContext, request, plan, webAgentResult, executorResult, attemptNumber, history, cancellationToken);
            if (!ShouldEscalateTester(primary) || _testerFallbackAgent is null || !_config.EnableMixedFallbackEscalation)
            {
                return primary;
            }

            _logger.Info($"Tester escalated to fallback provider because: {primary.FailureReason.Or(primary.OutputSummary)}");
            var fallback = await _testerFallbackAgent.TestAsync(runContext, request, plan, webAgentResult, executorResult, attemptNumber, history, cancellationToken);
            return MergeTesterEscalation(primary, fallback);
        }
        catch (Exception ex) when (_testerFallbackAgent is not null && _config.EnableMixedFallbackEscalation)
        {
            _logger.Info($"Tester escalated to fallback provider because primary raised exception: {ex.Message}");
            var fallback = await _testerFallbackAgent.TestAsync(runContext, request, plan, webAgentResult, executorResult, attemptNumber, history, cancellationToken);
            if (!fallback.Passed)
            {
                fallback.DetailedResult = $"Primary tester exception: {ex.Message}{Environment.NewLine}{Environment.NewLine}{fallback.DetailedResult}".Trim();
            }

            return fallback;
        }
    }

    private async Task<VerificationResultDto> VerifyWithAdaptiveFallbackAsync(
        WorkflowRunContextDto runContext,
        UserTaskRequest request,
        PlannerResultDto plan,
        ExecutorResultDto? webAgentResult,
        ExecutorResultDto executorResult,
        TesterResultDto testerResult,
        int attemptNumber,
        IReadOnlyList<AttemptResultDto> history,
        CancellationToken cancellationToken)
    {
        try
        {
            var primary = await _verifierAgent.VerifyAsync(runContext, request, plan, webAgentResult, executorResult, testerResult, attemptNumber, history, cancellationToken);
            if (!ShouldEscalateVerifier(primary) || _verifierFallbackAgent is null || !_config.EnableMixedFallbackEscalation)
            {
                return primary;
            }

            _logger.Info($"Verifier escalated to fallback provider because: {primary.Feedback.Or(primary.Summary)}");
            var fallback = await _verifierFallbackAgent.VerifyAsync(runContext, request, plan, webAgentResult, executorResult, testerResult, attemptNumber, history, cancellationToken);
            return MergeVerifierEscalation(primary, fallback);
        }
        catch (Exception ex) when (_verifierFallbackAgent is not null && _config.EnableMixedFallbackEscalation)
        {
            _logger.Info($"Verifier escalated to fallback provider because primary raised exception: {ex.Message}");
            var fallback = await _verifierFallbackAgent.VerifyAsync(runContext, request, plan, webAgentResult, executorResult, testerResult, attemptNumber, history, cancellationToken);
            if (!fallback.Accepted)
            {
                fallback.Feedback = $"Primary verifier exception: {ex.Message}{Environment.NewLine}{Environment.NewLine}{fallback.Feedback}".Trim();
            }

            return fallback;
        }
    }

    private Task<ExecutorResultDto> ExecutePrimaryAgentAsync(
        string agentName,
        WorkflowRunContextDto runContext,
        UserTaskRequest request,
        PlannerResultDto plan,
        ExecutorResultDto? webAgentResult,
        int attemptNumber,
        IReadOnlyList<AttemptResultDto> history,
        CancellationToken cancellationToken)
    {
        return CanonicalizeAgentName(agentName) switch
        {
            "CoderAgent" => _coderExecutorAgent.ExecuteAsync(runContext, request, plan, webAgentResult, attemptNumber, history, cancellationToken),
            "WindowsNavigatorAgent" => _windowsNavigatorExecutorAgent.ExecuteAsync(runContext, request, plan, webAgentResult, attemptNumber, history, cancellationToken),
            _ => _executorAgent.ExecuteAsync(runContext, request, plan, webAgentResult, attemptNumber, history, cancellationToken)
        };
    }

    private ExecutorAgent? ResolveExecutorFallbackAgent(string agentName)
    {
        return CanonicalizeAgentName(agentName) switch
        {
            "CoderAgent" => _coderFallbackExecutorAgent,
            "WindowsNavigatorAgent" => _windowsNavigatorFallbackExecutorAgent,
            _ => _executorFallbackAgent
        };
    }


    private static VerificationResultDto MergeVerifierEscalation(
        VerificationResultDto primary,
        VerificationResultDto fallback)
    {
        primary ??= new VerificationResultDto();
        fallback ??= new VerificationResultDto();

        return new VerificationResultDto
        {
            Accepted = fallback.Accepted,
            Summary = !string.IsNullOrWhiteSpace(fallback.Summary)
                ? fallback.Summary
                : (primary.Summary ?? string.Empty),
            Feedback = BuildMergedVerifierFeedback(primary, fallback),
            ValidationNotes = (primary.ValidationNotes ?? new List<string>())
                .Concat(fallback.ValidationNotes ?? new List<string>())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct()
                .ToList()
        };
    }

    private static string BuildMergedVerifierFeedback(
        VerificationResultDto primary,
        VerificationResultDto fallback)
    {
        var parts = new List<string>();

        if (!string.IsNullOrWhiteSpace(primary.Feedback))
        {
            parts.Add("Primary verifier:" + Environment.NewLine + primary.Feedback.Trim());
        }
        else if (!string.IsNullOrWhiteSpace(primary.Summary))
        {
            parts.Add("Primary verifier summary:" + Environment.NewLine + primary.Summary.Trim());
        }

        if (!string.IsNullOrWhiteSpace(fallback.Feedback))
        {
            parts.Add("Fallback verifier:" + Environment.NewLine + fallback.Feedback.Trim());
        }
        else if (!string.IsNullOrWhiteSpace(fallback.Summary))
        {
            parts.Add("Fallback verifier summary:" + Environment.NewLine + fallback.Summary.Trim());
        }

        return string.Join(Environment.NewLine + Environment.NewLine, parts).Trim();
    }

    private static bool ShouldEscalateVerifier(VerificationResultDto result)
    {
        if (result is null)
        {
            return true;
        }

        if (result.Accepted)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(result.Summary) && string.IsNullOrWhiteSpace(result.Feedback))
        {
            return true;
        }

        return true;
    }

    private static bool ShouldEscalateExecutor(ExecutorResultDto result)
    {
        if (result.Success)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(result.OutputSummary))
        {
            return true;
        }

        if (result.OutputSummary.Contains("invalid response", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if ((result.FailureReason ?? string.Empty).Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return true;
    }

    private static bool ShouldEscalateTester(TesterResultDto result)
    {
        if (result.Passed)
        {
            return false;
        }

        if (result.Skipped)
        {
            return false;
        }

        return true;
    }

    private static ExecutorResultDto MergeExecutorEscalation(ExecutorResultDto primary, ExecutorResultDto fallback)
    {
        fallback.DetailedResult = $"Primary executor summary: {primary.OutputSummary}{Environment.NewLine}{Environment.NewLine}{fallback.DetailedResult}".Trim();
        return fallback;
    }

    private static TesterResultDto MergeTesterEscalation(TesterResultDto primary, TesterResultDto fallback)
    {
        fallback.DetailedResult = $"Primary tester summary: {primary.OutputSummary}{Environment.NewLine}{Environment.NewLine}{fallback.DetailedResult}".Trim();
        return fallback;
    }

    private static AttemptFailureKind ClassifyFailure(AttemptResultDto attempt)
    {
        if (attempt.VerificationResult?.Accepted == true)
        {
            return AttemptFailureKind.None;
        }

        var executor = attempt.ExecutorResult;
        var tester = attempt.TesterResult;
        var verifier = attempt.VerificationResult;

        var text = string.Join("\n",
            executor?.FailureReason ?? string.Empty,
            executor?.OutputSummary ?? string.Empty,
            executor?.DetailedResult ?? string.Empty,
            tester?.FailureReason ?? string.Empty,
            tester?.OutputSummary ?? string.Empty,
            tester?.DetailedResult ?? string.Empty,
            verifier?.Summary ?? string.Empty,
            verifier?.Feedback ?? string.Empty);

        if (string.IsNullOrWhiteSpace(text))
        {
            return AttemptFailureKind.InvalidAgentOutput;
        }

        if (ContainsAny(text, "json", "invalid response", "schema", "parse", "deserialize"))
        {
            return AttemptFailureKind.InvalidAgentOutput;
        }

        if (ContainsAny(text, "not supported", "unsupported", "missing tool", "tool not found", "unknown tool"))
        {
            return AttemptFailureKind.ToolUsageFailure;
        }

        if (ContainsAny(text, "access denied", "permission", "not found", "does not exist", "cannot open", "timed out", "timeout", "closed unexpectedly"))
        {
            return AttemptFailureKind.EnvironmentBlocker;
        }

        if (ContainsAny(text, "missing step", "missing steps", "plan incomplete", "replan", "precondition", "did not handle", "not enough", "incomplete"))
        {
            return AttemptFailureKind.PlanGap;
        }

        if (tester is { Skipped: false, Passed: false } && executor is { Success: true })
        {
            return AttemptFailureKind.VerificationOnlyFailure;
        }

        if (executor is { Success: false })
        {
            return AttemptFailureKind.TransientExecutionFailure;
        }

        return AttemptFailureKind.VerificationOnlyFailure;
    }

    private static NextAttemptDirective DecideNextAttempt(AttemptResultDto current, IReadOnlyList<AttemptResultDto> history)
    {
        var failureKind = ClassifyFailure(current);
        if (failureKind == AttemptFailureKind.None)
        {
            return NextAttemptDirective.RetrySameStrategy;
        }

        if (failureKind == AttemptFailureKind.EnvironmentBlocker)
        {
            return NextAttemptDirective.ReplanSoft;
        }

        if (failureKind == AttemptFailureKind.PlanGap)
        {
            return NextAttemptDirective.ReplanHard;
        }

        if (failureKind == AttemptFailureKind.InvalidAgentOutput || failureKind == AttemptFailureKind.ToolUsageFailure)
        {
            return NextAttemptDirective.ReplanSoft;
        }

        if (IsNoProgressPattern(current, history))
        {
            return NextAttemptDirective.ReplanHard;
        }

        if (history.Count >= 2)
        {
            var lastTwo = history.Skip(Math.Max(0, history.Count - 2)).ToList();
            if (lastTwo.Count == 2
                && ClassifyFailure(lastTwo[0]) == failureKind
                && ClassifyFailure(lastTwo[1]) == failureKind)
            {
                return NextAttemptDirective.ReplanHard;
            }
        }

        return NextAttemptDirective.ReplanSoft;
    }

    private static bool IsNoProgressPattern(AttemptResultDto current, IReadOnlyList<AttemptResultDto> history)
    {
        if (history.Count < 2)
        {
            return false;
        }

        var previous = history[^2];
        var currentSignature = BuildAttemptSignature(current);
        var previousSignature = BuildAttemptSignature(previous);
        return string.Equals(currentSignature, previousSignature, StringComparison.Ordinal);
    }

    private static string BuildAttemptSignature(AttemptResultDto attempt)
    {
        var executor = attempt.ExecutorResult;
        var tester = attempt.TesterResult;
        var verifier = attempt.VerificationResult;
        return string.Join(" | ",
            executor?.Success,
            executor?.OutputSummary,
            tester?.Passed,
            tester?.OutputSummary,
            verifier?.Accepted,
            verifier?.Feedback);
    }

    private static bool ContainsAny(string text, params string[] needles)
        => needles.Any(n => text.Contains(n, StringComparison.OrdinalIgnoreCase));

    private string BuildPlannerFeedbackForNextAttempt(AttemptResultDto current, IReadOnlyList<AttemptResultDto> history, NextAttemptDirective directive)
    {
        var failureKind = ClassifyFailure(current);
        var executorSummary = current.ExecutorResult?.OutputSummary ?? string.Empty;
        var testerSummary = current.TesterResult?.OutputSummary ?? string.Empty;
        var verifierFeedback = current.VerificationResult?.Feedback ?? string.Empty;

        var sb = new StringBuilder();
        sb.AppendLine(verifierFeedback);
        sb.AppendLine($"Coordinator assessment: failureKind={failureKind}; nextDirective={directive}.");
        if (!string.IsNullOrWhiteSpace(executorSummary))
        {
            sb.AppendLine($"Executor summary: {executorSummary}");
        }

        if (!string.IsNullOrWhiteSpace(testerSummary))
        {
            sb.AppendLine($"Tester summary: {testerSummary}");
        }

        if (directive == NextAttemptDirective.ReplanHard)
        {
            sb.Append("Previous strategy appears exhausted or incomplete. Replan from scratch, include missing preconditions, recovery steps, and alternative execution path.");
        }
        else if (directive == NextAttemptDirective.ReplanSoft)
        {
            sb.Append("Adjust the plan using the latest failure evidence. Keep useful parts, but fix the failing path.");
        }
        else
        {
            sb.Append("Retry the same strategy with stricter evidence gathering.");
        }

        return sb.ToString().Trim();
    }

    private void ApplyRecoveryPolicy(NextAttemptDirective directive)
    {
        switch (directive)
        {
            case NextAttemptDirective.ReplanHard:
                _logger.Info("Applying hard recovery policy: clearing application session and resetting planner session.");
                _applicationSessionService.Clear();
                _plannerAgent.ResetSession();
                break;

            case NextAttemptDirective.ReplanSoft:
                _logger.Info("Applying soft recovery policy: keeping runtime state and allowing planner to adapt.");
                break;

            default:
                _logger.Info("Applying retry-same-strategy policy.");
                break;
        }
    }

    private async Task<WorkflowResultDto> RunStandaloneImageAnalysisAsync(
        WorkflowRunContextDto runContext,
        UserTaskRequest request,
        CancellationToken cancellationToken)
    {
        var imagePath = runContext.PrimaryTargetPath;
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
        {
            return new WorkflowResultDto
            {
                Success = false,
                AttemptsUsed = 0,
                RunId = runContext.RunId,
                FinalMessage = "Nie znaleziono wskazanego pliku obrazu do analizy.",
                FinalOutput = $"Path={imagePath}"
            };
        }

        var ownerAgent = string.IsNullOrWhiteSpace(runContext.CurrentAssignedAgent)
            ? "Supervisor"
            : runContext.CurrentAssignedAgent;

        var analysis = await _screenshotAnalysisService.AnalyzeImageFileAsync(
            imagePath,
            "Analyze the provided standalone image. Describe its visible contents, notable UI elements or text, and any actionable findings relevant to the user task.",
            ownerAgent,
            cancellationToken);

        if (analysis is null)
        {
            return new WorkflowResultDto
            {
                Success = false,
                AttemptsUsed = 1,
                RunId = runContext.RunId,
                FinalMessage = "Standalone image analysis failed.",
                FinalOutput = "Screenshot analysis service returned null."
            };
        }

        return new WorkflowResultDto
        {
            Success = analysis.Success,
            AttemptsUsed = 1,
            RunId = runContext.RunId,
            FinalMessage = analysis.Success ? "Standalone image analysis completed." : "Standalone image analysis failed.",
            FinalOutput = BuildStandaloneImageAnalysisOutput(analysis)
        };
    }

    private static string BuildStandaloneImageAnalysisOutput(ScreenshotAnalysisResultDto analysis)
    {
        var parts = new List<string>();

        if (!string.IsNullOrWhiteSpace(analysis.Summary))
        {
            parts.Add(analysis.Summary);
        }

        if (!string.IsNullOrWhiteSpace(analysis.PrimaryWindowTitle))
        {
            parts.Add($"Primary window: {analysis.PrimaryWindowTitle}");
        }

        if (!string.IsNullOrWhiteSpace(analysis.DialogTitle))
        {
            parts.Add($"Dialog: {analysis.DialogTitle}");
        }

        if (!string.IsNullOrWhiteSpace(analysis.VisibleControlsSummary))
        {
            parts.Add($"Visible controls: {analysis.VisibleControlsSummary}");
        }

        if (!string.IsNullOrWhiteSpace(analysis.SuggestedNextAction))
        {
            parts.Add($"Suggested next action: {analysis.SuggestedNextAction}");
        }

        if (analysis.ErrorMessageLikely)
        {
            parts.Add("Visual analysis indicates a likely error message.");
        }

        if (analysis.ModalDialogLikely)
        {
            parts.Add("Visual analysis indicates a likely modal dialog.");
        }

        if (analysis.Observations is { Count: > 0 })
        {
            parts.Add("Observations: " + string.Join("; ", analysis.Observations));
        }

        if (!string.IsNullOrWhiteSpace(analysis.RawResponse))
        {
            parts.Add($"Raw response: {analysis.RawResponse}");
        }

        return parts.Count > 0
            ? string.Join(Environment.NewLine, parts)
            : (analysis.Success
                ? "Image analysis completed, but no textual summary was returned."
                : "Image analysis failed.");
    }

    private static string BuildSuccessSummary(ExecutorResultDto executor, TesterResultDto tester, VerificationResultDto verifier)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(executor.OutputSummary))
        {
            parts.Add($"Executor: {executor.OutputSummary}");
        }

        if (!string.IsNullOrWhiteSpace(tester.OutputSummary))
        {
            parts.Add($"Tester: {tester.OutputSummary}");
        }

        if (!string.IsNullOrWhiteSpace(verifier.Summary))
        {
            parts.Add($"Verifier: {verifier.Summary}");
        }

        return string.Join(Environment.NewLine, parts);
    }

    private static string BuildFailureSummary(IEnumerable<AttemptResultDto> attempts)
    {
        var last = attempts.LastOrDefault();
        if (last is null)
        {
            return "No attempts were recorded.";
        }

        var parts = new List<string>
        {
            $"Last verifier feedback: {last.VerificationResult?.Feedback.Or(last.VerificationResult?.Summary) ?? "n/a"}"
        };

        if (!string.IsNullOrWhiteSpace(last.ExecutorResult?.OutputSummary))
        {
            parts.Add($"Executor: {last.ExecutorResult.OutputSummary}");
        }

        if (!string.IsNullOrWhiteSpace(last.TesterResult?.OutputSummary))
        {
            parts.Add($"Tester: {last.TesterResult.OutputSummary}");
        }

        return string.Join(Environment.NewLine, parts);
    }

    private static bool LooksLikeWebTask(string taskText)
    {
        if (string.IsNullOrWhiteSpace(taskText))
        {
            return false;
        }

        return taskText.Contains("http://", StringComparison.OrdinalIgnoreCase)
            || taskText.Contains("https://", StringComparison.OrdinalIgnoreCase)
            || taskText.Contains("www.", StringComparison.OrdinalIgnoreCase)
            || taskText.Contains("browser", StringComparison.OrdinalIgnoreCase)
            || taskText.Contains("page", StringComparison.OrdinalIgnoreCase)
            || taskText.Contains("website", StringComparison.OrdinalIgnoreCase);
    }

    private static string Serialize<T>(T value)
        => System.Text.Json.JsonSerializer.Serialize(value, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });

    private static VerificationResultDto NormalizeVerifierResult(VerificationResultDto verifierResult, ExecutorResultDto executorResult, TesterResultDto testerResult)
    {
        verifierResult ??= new VerificationResultDto();
        verifierResult.Summary ??= string.Empty;
        verifierResult.Feedback ??= string.Empty;
        verifierResult.ValidationNotes ??= new List<string>();

        if (!string.IsNullOrWhiteSpace(executorResult?.OutputSummary))
        {
            verifierResult.ValidationNotes.Add($"Executor: {executorResult.OutputSummary}");
        }

        if (!string.IsNullOrWhiteSpace(testerResult?.OutputSummary))
        {
            verifierResult.ValidationNotes.Add($"Tester: {testerResult.OutputSummary}");
        }

        if (verifierResult.Accepted &&
            (executorResult is null || !executorResult.Success) &&
            (testerResult is null || !testerResult.Passed))
        {
            verifierResult.ValidationNotes.Add("Accepted=true is weakly supported because executor/tester evidence is not positive.");
        }

        if (string.IsNullOrWhiteSpace(verifierResult.Feedback))
        {
            verifierResult.Feedback =
                !string.IsNullOrWhiteSpace(verifierResult.Summary) ? verifierResult.Summary :
                !string.IsNullOrWhiteSpace(testerResult?.DetailedResult) ? testerResult.DetailedResult :
                !string.IsNullOrWhiteSpace(executorResult?.DetailedResult) ? executorResult.DetailedResult :
                "No verifier feedback.";
        }

        return verifierResult;
    }
}
