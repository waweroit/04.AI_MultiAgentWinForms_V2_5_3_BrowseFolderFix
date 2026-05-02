using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MultiAgentOllamaWinForms.Models;

namespace MultiAgentOllamaWinForms.Services;

public sealed class FileWorklogService : IWorklogService
{
    private readonly string _root;
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

    public FileWorklogService(string workspaceRoot, AppConfig config)
    {
        _root = Path.Combine(workspaceRoot, config.WorklogDirectoryName, "worklog");
    }

    public Task InitializeRunAsync(WorkflowRunContextDto context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(_root);
        var path = GetPath(context.RunId);
        if (!File.Exists(path))
        {
            File.WriteAllText(path, "[]");
        }
        return Task.CompletedTask;
    }

    public async Task AppendAsync(WorklogEntryDto entry, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(_root);
        var path = GetPath(entry.RunId);
        List<WorklogEntryDto> items;
        if (File.Exists(path))
        {
            await using var read = File.OpenRead(path);
            items = await JsonSerializer.DeserializeAsync<List<WorklogEntryDto>>(read, cancellationToken: cancellationToken) ?? new();
        }
        else
        {
            items = new();
        }

        items.Add(entry);

        await using var write = File.Create(path);
        await JsonSerializer.SerializeAsync(write, items, _jsonOptions, cancellationToken);
    }

    public async Task<IReadOnlyList<WorklogEntryDto>> ReadRunEntriesAsync(string runId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = GetPath(runId);
        if (!File.Exists(path)) return [];
        await using var read = File.OpenRead(path);
        var items = await JsonSerializer.DeserializeAsync<List<WorklogEntryDto>>(read, cancellationToken: cancellationToken) ?? new();
        return items.OrderBy(x => x.CreatedUtc).ToList();
    }

    private string GetPath(string runId) => Path.Combine(_root, "" + runId + ".json");
}
