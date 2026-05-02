using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MultiAgentOllamaWinForms.Logging;
using MultiAgentOllamaWinForms.Models;

namespace MultiAgentOllamaWinForms.Services;

public sealed class JsonExperienceStoreService : IExperienceStoreService
{
    private readonly IAppLogger _logger;
    private string _knowledgeRoot = string.Empty;
    private string _filePath = string.Empty;
    private string _attemptsDirectory = string.Empty;
    private string _statsPath = string.Empty;
    private string _lessonsPath = string.Empty;
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

    public JsonExperienceStoreService(AppConfig config, IAppLogger logger)
    {
        _logger = logger;
        Initialize(AppContext.BaseDirectory, config);
    }

    public JsonExperienceStoreService(string workspaceRoot, AppConfig config, IAppLogger logger)
    {
        _logger = logger;
        Initialize(AppContext.BaseDirectory, config);
    }

    private void Initialize(string appBaseDirectory, AppConfig config)
    {
        var baseRoot = string.IsNullOrWhiteSpace(appBaseDirectory)
            ? AppContext.BaseDirectory
            : appBaseDirectory;

        _knowledgeRoot = Path.Combine(baseRoot, config.AgentKnowledgeDirectoryName, "knowledge");
        Directory.CreateDirectory(_knowledgeRoot);
        _attemptsDirectory = Path.Combine(_knowledgeRoot, "attempt_summaries");
        Directory.CreateDirectory(_attemptsDirectory);
        _filePath = Path.Combine(_knowledgeRoot, "experience.json");
        _statsPath = Path.Combine(_knowledgeRoot, "rag_stats.json");
        _lessonsPath = Path.Combine(_knowledgeRoot, "lessons_learned.jsonl");

        SeedIfNeeded();
        LogInitializationState();
    }

    public async Task<IReadOnlyList<KnowledgeSnippetDto>> RetrieveHintsAsync(string taskText, string agentName, string executablePathHint, string currentToolName, string currentError, int maxItems, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var db = await LoadAsync(cancellationToken);

        var taskTerms = (taskText ?? string.Empty)
            .Split(new[] { ' ', '\r', '\n', '\t', ',', '.', ';', ':', '(', ')', '[', ']' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => t.Length >= 4)
            .Select(t => t.ToLowerInvariant())
            .Distinct()
            .ToArray();

        var result = db
            .Where(x => x.Approved)
            .Select(x => new
            {
                Item = x,
                Rank = x.Score
                    + (string.IsNullOrWhiteSpace(currentToolName) ? 0.0 : string.Equals(x.ToolName, currentToolName, StringComparison.OrdinalIgnoreCase) ? 2.0 : 0.0)
                    + (string.IsNullOrWhiteSpace(executablePathHint) ? 0.0 : string.Equals(x.ExecutablePath, executablePathHint, StringComparison.OrdinalIgnoreCase) ? 2.0 : 0.0)
                    + (string.IsNullOrWhiteSpace(currentError) ? 0.0 : !string.IsNullOrWhiteSpace(x.ErrorSignature) && currentError.Contains(x.ErrorSignature, StringComparison.OrdinalIgnoreCase) ? 2.0 : 0.0)
                    + taskTerms.Count(t => x.Guidance.Contains(t, StringComparison.OrdinalIgnoreCase) || x.Title.Contains(t, StringComparison.OrdinalIgnoreCase)) * 0.25
            })
            .OrderByDescending(x => x.Rank)
            .ThenByDescending(x => x.Item.LastSeenUtc)
            .Take(Math.Max(1, maxItems))
            .Select(x => new KnowledgeSnippetDto
            {
                Category = x.Item.Category,
                Guidance = x.Item.Guidance,
                Score = x.Rank
            })
            .ToList();

        _logger.Debug($"{agentName} loaded {result.Count} knowledge entries from global RAG: {_filePath}");
        return result;
    }

    public async Task DistillAttemptAsync(WorkflowRunContextDto context, AttemptResultDto attempt, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var db = await LoadAsync(cancellationToken);

        AddOrUpdate(db, "ProcessLifecycle", "Single AUT instance", "Maintain one active AUT session per executable path. Before starting a new GUI instance, check for an existing session and reuse it or terminate it deliberately.", "", "StartProcess", "", "", "");
        AddOrUpdate(db, "ControlInteraction", "Handle-first UI interaction", "If ScanApplicationUnderTest returned a concrete control handle, prefer ClickApplicationElement, SetApplicationElementText, or SelectApplicationElementItem before SendKeysToApplicationUnderTest.", "", "ClickApplicationElement", "", "", "");
        AddOrUpdate(db, "ModalHandling", "Disabled main window can be expected", "If the main form becomes Enabled=false but a top-level '#32770' dialog appears, interpret it as an expected modal transition instead of an automatic failure.", "", "ScanApplicationUnderTest", "", "#32770", "Open");
        AddOrUpdate(db, "ToolContractRules", "Click requires a target selector", "ClickApplicationElement and GetApplicationElementDetails require pid, windowTitleContains, or filePath in addition to handle. Handle alone is insufficient.", "", "ClickApplicationElement", "Missing target selector", "", "");
        AddOrUpdate(db, "FolderDialogHandling", "Classic folder dialogs are structured shell dialogs", "For classic Browse For Folder dialogs, do not assume a text box exists. Prefer InspectWindowTree or GetApplicationElementDetails first, then use SelectFolderInDialog.", "", "SelectFolderInDialog", "Browse For Folder", "#32770", "Open");
        AddOrUpdate(db, "FolderDialogHandling", "Cross-process folder selection uses remote-memory BFFM injection", "SelectFolderInDialog can now attempt cross-process BFFM_SETSELECTIONW safely by allocating the folder path in the target process and then confirming with OK.", "", "SelectFolderInDialog", "cross-process", "#32770", "Open");
        AddOrUpdate(db, "VerificationPolicy", "Folder selection needs state transition evidence", "Do not claim a folder was selected unless the dialog closes or the parent UI advances consistently after the selection attempt.", "", "SelectFolderInDialog", "No evidence confirms", "", "");
        AddOrUpdate(db, "SendKeysPolicy", "Avoid speculative key guessing", "Do not guess accelerator keys from button captions. Only use SendKeys as a fallback when no stable control handle or structured control action is available.", "", "SendKeysToApplicationUnderTest", "Keyword", "", "");

        var verifierFeedback = attempt.VerificationResult?.Feedback ?? string.Empty;
        var executorSummary = attempt.ExecutorResult?.OutputSummary ?? string.Empty;
        var testerSummary = attempt.TesterResult?.OutputSummary ?? string.Empty;

        if (verifierFeedback.Contains("Contradictory", StringComparison.OrdinalIgnoreCase)
            || verifierFeedback.Contains("disabled", StringComparison.OrdinalIgnoreCase))
        {
            AddOrUpdate(db, "VerificationPolicy", "Verifier must reason over modal windows", "VerifierAgent should explain whether a disabled main window is caused by an active modal dialog and should not reject solely on that signal without checking top-level windows.", "", "ScanApplicationUnderTest", "disabled", "", "");
        }

        if (attempt.Success)
        {
            AddOrUpdate(db, "Workflow", "Late-stage tester handoff", "ExecutorAgent should only prepare and stabilize the application. Broad GUI exploration belongs to TesterAgent near the end of the workflow.", "", "", "", "", "");
        }

        if (verifierFeedback.Contains("No evidence confirms", StringComparison.OrdinalIgnoreCase)
            || verifierFeedback.Contains("lacks detailed evidence", StringComparison.OrdinalIgnoreCase))
        {
            AddOrUpdate(db, "VisualEvidence", "Fresh screenshot evidence required", "When a visible result matters, capture a screenshot before and after the relevant interaction and feed the AUTO_SCREENSHOT_ANALYSIS back into the agent loop instead of claiming the result from assumptions.", "", "ScanApplicationUnderTest", "No evidence confirms", "", "");
        }

        if (verifierFeedback.Contains("Too many turns", StringComparison.OrdinalIgnoreCase))
        {
            AddOrUpdate(db, "Planning", "Stop redundant rescans", "Avoid repeated scans without a changed hypothesis. After two similar scans, either perform a focused next action or conclude the evidence is insufficient.", "", "ScanApplicationUnderTest", "Too many turns", "", "");
        }

        if (verifierFeedback.Contains("timed out", StringComparison.OrdinalIgnoreCase))
        {
            AddOrUpdate(db, "ConsoleVerification", "Timeout on waiting app needs interaction", "If a console app waits for key input, do not verify it only with a blocking RunCommand. Use interactive AUT tools plus screenshot evidence, then send keys deliberately.", "", "RunCommand", "timed out", "", "");
        }

        if (executorSummary.Contains("screenshot", StringComparison.OrdinalIgnoreCase) && testerSummary.Contains("screenshot", StringComparison.OrdinalIgnoreCase))
        {
            AddOrUpdate(db, "VisualEvidence", "Reuse screenshot paths and verify content", "When screenshots already exist, analyze them explicitly and mention what they proved or did not prove. A screenshot path alone is not evidence.", "", "ScanApplicationUnderTest", "", "", "");
        }

        AddAttemptDerivedHints(db, context, attempt);
        await SaveAttemptArtifactsAsync(context, attempt, cancellationToken);
        await AppendLessonAsync(context, attempt, cancellationToken);
        await SaveStatsAsync(db, cancellationToken);
        await SaveAsync(db, cancellationToken);
    }

    private static void AddOrUpdate(List<KnowledgeEntryDto> db, string category, string title, string guidance, string executablePath, string toolName, string errorSignature, string className, string windowTitle)
    {
        var item = db.FirstOrDefault(x => x.Category == category
                                       && x.Title == title
                                       && x.ToolName == toolName
                                       && x.ErrorSignature == errorSignature
                                       && x.WindowClassName == className
                                       && x.WindowTitle == windowTitle);

        if (item is null)
        {
            db.Add(new KnowledgeEntryDto
            {
                Category = category,
                Title = title,
                Guidance = guidance,
                ExecutablePath = executablePath,
                ToolName = toolName,
                ErrorSignature = errorSignature,
                WindowClassName = className,
                WindowTitle = windowTitle,
                SuccessCount = 1,
                Score = 1.0,
                LastSeenUtc = DateTimeOffset.UtcNow
            });
            return;
        }

        item.Guidance = guidance;
        item.SuccessCount++;
        item.Score += 0.25;
        item.LastSeenUtc = DateTimeOffset.UtcNow;
    }

    private static void AddAttemptDerivedHints(List<KnowledgeEntryDto> db, WorkflowRunContextDto context, AttemptResultDto attempt)
    {
        var verifierFeedback = attempt.VerificationResult?.Feedback ?? string.Empty;
        if (string.IsNullOrWhiteSpace(verifierFeedback)
            && string.IsNullOrWhiteSpace(attempt.ExecutorResult?.OutputSummary)
            && string.IsNullOrWhiteSpace(attempt.TesterResult?.OutputSummary))
        {
            return;
        }

        var title = attempt.Success ? "Successful attempt pattern" : "Failed attempt pattern";
        var guidance = BuildGuidanceFromAttempt(context, attempt);
        AddOrUpdate(db, "AttemptPattern", title, guidance, context.PrimaryTargetPath, string.Empty, verifierFeedback.Length > 80 ? verifierFeedback[..80] : verifierFeedback, string.Empty, string.Empty);
    }

    private static string BuildGuidanceFromAttempt(WorkflowRunContextDto context, AttemptResultDto attempt)
    {
        var sb = new StringBuilder();
        sb.Append("Task kind=").Append(context.TaskKind).Append(". ");
        if (!string.IsNullOrWhiteSpace(context.PrimaryTargetPath))
        {
            sb.Append("Primary target=").Append(context.PrimaryTargetPath).Append(". ");
        }

        if (!string.IsNullOrWhiteSpace(attempt.ExecutorResult?.OutputSummary))
        {
            sb.Append("Executor: ").Append(attempt.ExecutorResult.OutputSummary).Append(". ");
        }

        if (!string.IsNullOrWhiteSpace(attempt.TesterResult?.OutputSummary))
        {
            sb.Append("Tester: ").Append(attempt.TesterResult.OutputSummary).Append(". ");
        }

        if (!string.IsNullOrWhiteSpace(attempt.VerificationResult?.Feedback))
        {
            sb.Append("Verifier feedback: ").Append(attempt.VerificationResult.Feedback);
        }

        return sb.ToString().Trim();
    }

    private async Task SaveAttemptArtifactsAsync(WorkflowRunContextDto context, AttemptResultDto attempt, CancellationToken cancellationToken)
    {
        var safeRunId = string.IsNullOrWhiteSpace(context.RunId) ? "run" : context.RunId;
        var path = Path.Combine(_attemptsDirectory, $"{safeRunId}_attempt_{attempt.AttemptNumber:D2}.json");
        await using (var stream = File.Create(path))
        {
            await JsonSerializer.SerializeAsync(stream, attempt, _jsonOptions, cancellationToken);
        }
        _logger.Info($"Attempt summary saved: {path}");

        var summaryPath = Path.Combine(_attemptsDirectory, $"{safeRunId}_attempt_{attempt.AttemptNumber:D2}.md");
        var markdown = new StringBuilder();
        markdown.AppendLine($"# Attempt {attempt.AttemptNumber}");
        markdown.AppendLine();
        markdown.AppendLine($"- Success: {attempt.Success}");
        markdown.AppendLine($"- Planner: {attempt.PlannerResult?.StrategySummary}");
        markdown.AppendLine($"- Executor: {attempt.ExecutorResult?.OutputSummary}");
        markdown.AppendLine($"- Tester: {attempt.TesterResult?.OutputSummary}");
        markdown.AppendLine($"- Verifier: {attempt.VerificationResult?.Summary}");
        markdown.AppendLine($"- Feedback: {attempt.VerificationResult?.Feedback}");
        await File.WriteAllTextAsync(summaryPath, markdown.ToString(), cancellationToken);
        _logger.Info($"Attempt markdown saved: {summaryPath}");
    }

    private async Task AppendLessonAsync(WorkflowRunContextDto context, AttemptResultDto attempt, CancellationToken cancellationToken)
    {
        var payload = new
        {
            timestampUtc = DateTimeOffset.UtcNow,
            runId = context.RunId,
            attemptNumber = attempt.AttemptNumber,
            success = attempt.Success,
            taskKind = context.TaskKind.ToString(),
            primaryTargetPath = context.PrimaryTargetPath,
            plannerSummary = attempt.PlannerResult?.StrategySummary,
            executorSummary = attempt.ExecutorResult?.OutputSummary,
            testerSummary = attempt.TesterResult?.OutputSummary,
            verifierSummary = attempt.VerificationResult?.Summary,
            verifierFeedback = attempt.VerificationResult?.Feedback,
            lesson = BuildGuidanceFromAttempt(context, attempt)
        };

        var line = JsonSerializer.Serialize(payload);
        await File.AppendAllTextAsync(_lessonsPath, line + Environment.NewLine, cancellationToken);
        _logger.Info($"Lesson appended: {_lessonsPath}");
    }

    private async Task SaveStatsAsync(List<KnowledgeEntryDto> db, CancellationToken cancellationToken)
    {
        var payload = new
        {
            updatedUtc = DateTimeOffset.UtcNow,
            totalEntries = db.Count,
            approvedEntries = db.Count(x => x.Approved),
            categories = db.GroupBy(x => x.Category)
                .OrderByDescending(g => g.Count())
                .ToDictionary(g => g.Key, g => g.Count()),
            topEntries = db.OrderByDescending(x => x.Score).Take(12).Select(x => new
            {
                x.Category,
                x.Title,
                x.ToolName,
                x.ErrorSignature,
                x.Score,
                x.SuccessCount,
                x.FailureCount,
                x.LastSeenUtc
            }).ToList()
        };

        await File.WriteAllTextAsync(_statsPath, JsonSerializer.Serialize(payload, _jsonOptions), cancellationToken);
        _logger.Info($"RAG stats updated: {_statsPath}");
    }

    private void SeedIfNeeded()
    {
        if (File.Exists(_filePath))
        {
            return;
        }

        var db = new List<KnowledgeEntryDto>();
        AddOrUpdate(db, "Workflow", "Executor is not the GUI explorer", "ExecutorAgent should perform environment checks, single-instance launch, and preparation. Dedicated interactive exploration belongs to TesterAgent.", "", "", "", "", "");
        AddOrUpdate(db, "ToolContractRules", "SendKeys special values", "Prefer well-formed SendKeys syntax such as {ENTER}. Never invent unsupported aliases like {VK_RETURN}.", "", "SendKeysToApplicationUnderTest", "Keyword", "", "");
        File.WriteAllText(_filePath, JsonSerializer.Serialize(db, _jsonOptions));
        _logger.Info($"Knowledge base seeded: {_filePath}");
    }

    private void LogInitializationState()
    {
        try
        {
            var db = LoadSynchronously();
            var lessonCount = File.Exists(_lessonsPath)
                ? File.ReadLines(_lessonsPath).Count()
                : 0;
            var attemptCount = Directory.Exists(_attemptsDirectory)
                ? Directory.EnumerateFiles(_attemptsDirectory, "*.json").Count()
                : 0;

            _logger.Info($"Global knowledge base path: {_knowledgeRoot}");
            _logger.Info($"Experience store path: {_filePath}");
            _logger.Info($"RAG stats path: {_statsPath}");
            _logger.Info($"Lessons file path: {_lessonsPath}");
            _logger.Info($"Loaded experience entries: {db.Count}");
            _logger.Info($"Loaded lesson entries: {lessonCount}");
            _logger.Info($"Loaded attempt summaries: {attemptCount}");
        }
        catch (Exception ex)
        {
            _logger.Error($"Failed to inspect global knowledge base at {_knowledgeRoot}. Exception: {ex}");
        }
    }

    private List<KnowledgeEntryDto> LoadSynchronously()
    {
        if (!File.Exists(_filePath))
        {
            return new List<KnowledgeEntryDto>();
        }

        var json = File.ReadAllText(_filePath);
        return JsonSerializer.Deserialize<List<KnowledgeEntryDto>>(json) ?? new List<KnowledgeEntryDto>();
    }

    private async Task<List<KnowledgeEntryDto>> LoadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_filePath))
        {
            _logger.Debug($"Experience store file not found yet: {_filePath}");
            return new List<KnowledgeEntryDto>();
        }

        await using var stream = File.OpenRead(_filePath);
        return await JsonSerializer.DeserializeAsync<List<KnowledgeEntryDto>>(stream, cancellationToken: cancellationToken)
               ?? new List<KnowledgeEntryDto>();
    }

    private async Task SaveAsync(List<KnowledgeEntryDto> db, CancellationToken cancellationToken)
    {
        await using var stream = File.Create(_filePath);
        await JsonSerializer.SerializeAsync(stream, db.OrderByDescending(x => x.Score).ToList(), _jsonOptions, cancellationToken);
        _logger.Info($"Experience store updated: {_filePath}");
    }
}
