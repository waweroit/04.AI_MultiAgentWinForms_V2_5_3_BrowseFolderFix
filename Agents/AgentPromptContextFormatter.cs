using System.Collections.Generic;
using System.Linq;
using MultiAgentOllamaWinForms.Models;

namespace MultiAgentOllamaWinForms.Agents;

internal static class AgentPromptContextFormatter
{
    public static string FormatKnowledge(IReadOnlyList<KnowledgeSnippetDto> snippets)
    {
        if (snippets.Count == 0)
        {
            return "No prior operational hints available.";
        }

        return string.Join(System.Environment.NewLine,
            snippets.Select((s, i) => $"{i + 1}. [{s.Category}] {s.Guidance}"));
    }

    public static string FormatRecentVisualObservations(IReadOnlyList<WorklogEntryDto> entries)
    {
        var visualEntries = entries
            .Where(x => x.EntryType == "screenshot-analysis")
            .OrderByDescending(x => x.CreatedUtc)
            .Take(4)
            .ToList();

        if (visualEntries.Count == 0)
        {
            return "No screenshot analysis observations available yet.";
        }

        return string.Join(System.Environment.NewLine,
            visualEntries.Select((x, i) => $"{i + 1}. {x.OutputSummary}"));
    }

    public static string FormatRecentOperationalHistory(IReadOnlyList<WorklogEntryDto> entries, int attemptNumber, int maxItems = 18)
    {
        var items = entries
            .Where(x => x.AttemptNumber == attemptNumber)
            .Where(x => x.EntryType is "tool" or "ToolExecution" or "screenshot-analysis")
            .OrderByDescending(x => x.CreatedUtc)
            .Take(maxItems)
            .Reverse()
            .Select((x, i) =>
            {
                var output = Trim(x.OutputSummary, 1800);
                var input = Trim(x.InputSummary, 700);
                var evidence = BuildEvidenceSuffix(x);
                return $"{i + 1}. [{x.AgentName}/{x.EntryType}/{x.ToolName}] success={x.Success}; input={input}; output={output}{evidence}";
            })
            .ToList();

        if (items.Count == 0)
        {
            return "No previous tool history for this attempt yet.";
        }

        return string.Join(System.Environment.NewLine, items);
    }

    public static string FormatAttemptTranscript(IReadOnlyList<WorklogEntryDto> entries, int attemptNumber, int maxItems = 14)
    {
        var items = entries
            .Where(x => x.AttemptNumber == attemptNumber)
            .OrderBy(x => x.CreatedUtc)
            .TakeLast(maxItems)
            .Select((x, i) => $"{i + 1}. [{x.AgentName}/{x.EntryType}/{x.ToolName}] success={x.Success} input={x.InputSummary} output={x.OutputSummary}")
            .ToList();

        return items.Count == 0
            ? "No attempt transcript available yet."
            : string.Join(System.Environment.NewLine, items);
    }

    private static string BuildEvidenceSuffix(WorklogEntryDto entry)
    {
        var parts = new List<string>();

        if (!string.IsNullOrWhiteSpace(entry.Handle)) parts.Add($"handle={entry.Handle}");
        if (entry.ProcessId.HasValue) parts.Add($"pid={entry.ProcessId.Value}");
        if (!string.IsNullOrWhiteSpace(entry.WindowTitle)) parts.Add($"windowTitle={entry.WindowTitle}");
        if (!string.IsNullOrWhiteSpace(entry.ScreenshotPath)) parts.Add($"screenshot={entry.ScreenshotPath}");
        if (!string.IsNullOrWhiteSpace(entry.ErrorCategory)) parts.Add($"category={entry.ErrorCategory}");

        return parts.Count == 0 ? string.Empty : $"; evidence: {string.Join(", ", parts)}";
    }

    private static string Trim(string? value, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        return value.Length <= maxLen ? value : value[..maxLen];
    }
}
