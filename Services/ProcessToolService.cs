using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MultiAgentOllamaWinForms.Models;

namespace MultiAgentOllamaWinForms.Services;

public sealed class ProcessToolService : IProcessToolService
{
    private readonly ConcurrentDictionary<int, Process> _tracked = new();

    public Task<ToolCallResultDto> ExecuteAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return request.ToolName switch
        {
            "StartProcess" => Task.FromResult(Start(request)),
            "StopProcess" => Task.FromResult(Stop(request)),
            "ListTrackedProcesses" => Task.FromResult(ListTracked(request)),
            _ => Task.FromResult(new ToolCallResultDto { Success = false, ToolName = request.ToolName, Result = "Unknown process tool." })
        };
    }

    private ToolCallResultDto Start(ToolCallRequestDto request)
    {
        try
        {
            var target = GetArg(request, "filePath");
            request.Arguments.TryGetValue("arguments", out var arguments);
            request.Arguments.TryGetValue("workingDirectory", out var workingDirectory);
            var useShellExecute = ParseBool(request, "useShellExecute", true);
            var createNoWindow = ParseBool(request, "createNoWindow", false);
            var track = ParseBool(request, "trackProcess", false);
            request.Arguments.TryGetValue("verb", out var verb);

            string mode;
            string fileName;
            if (Path.IsPathRooted(target))
            {
                if (!File.Exists(target) && !Directory.Exists(target)) throw new InvalidOperationException($"Podana ścieżka nie istnieje: {target}");
                fileName = target;
                mode = "absolute-path";
            }
            else
            {
                fileName = target;
                mode = "command-or-registered-app";
            }

            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments ?? string.Empty,
                UseShellExecute = useShellExecute,
                CreateNoWindow = createNoWindow
            };
            if (!string.IsNullOrWhiteSpace(workingDirectory)) psi.WorkingDirectory = workingDirectory;
            if (!string.IsNullOrWhiteSpace(verb) && useShellExecute) psi.Verb = verb;

            var process = Process.Start(psi) ?? throw new InvalidOperationException("Process.Start returned null.");
            if (track) _tracked[process.Id] = process;
            return new ToolCallResultDto { Success = true, ToolName = request.ToolName, Result = $"Uruchomiono proces. PID={process.Id}; Target={fileName}; Mode={mode}; WorkingDirectory={psi.WorkingDirectory}" };
        }
        catch (Exception ex)
        {
            return new ToolCallResultDto { Success = false, ToolName = request.ToolName, Result = $"Wyjątek podczas uruchamiania procesu: {ex.Message}" };
        }
    }

    private ToolCallResultDto Stop(ToolCallRequestDto request)
    {
        try
        {
            if (!request.Arguments.TryGetValue("pid", out var raw) || !int.TryParse(raw, out var pid)) throw new InvalidOperationException("Missing pid.");
            if (_tracked.TryRemove(pid, out var tracked))
            {
                if (!tracked.HasExited) tracked.Kill(true);
                return new ToolCallResultDto { Success = true, ToolName = request.ToolName, Result = $"Stopped tracked process PID={pid}" };
            }
            var process = Process.GetProcessById(pid);
            if (!process.HasExited) process.Kill(true);
            return new ToolCallResultDto { Success = true, ToolName = request.ToolName, Result = $"Stopped process PID={pid}" };
        }
        catch (Exception ex)
        {
            return new ToolCallResultDto { Success = false, ToolName = request.ToolName, Result = ex.Message };
        }
    }

    private ToolCallResultDto ListTracked(ToolCallRequestDto request)
    {
        var items = _tracked.Where(kv => !kv.Value.HasExited).Select(kv => $"PID={kv.Key}; Name={kv.Value.ProcessName}");
        return new ToolCallResultDto { Success = true, ToolName = request.ToolName, Result = string.Join(Environment.NewLine, items) };
    }

    private static string GetArg(ToolCallRequestDto request, string key) => request.Arguments.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : throw new InvalidOperationException($"Brak wymaganego argumentu '{key}'.");
    private static bool ParseBool(ToolCallRequestDto request, string key, bool fallback) => request.Arguments.TryGetValue(key, out var raw) && bool.TryParse(raw, out var value) ? value : fallback;
}
