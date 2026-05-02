using System;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MultiAgentOllamaWinForms.Models;

namespace MultiAgentOllamaWinForms.Services;

public sealed class CommandToolService : ICommandToolService
{
    public async Task<ToolCallResultDto> ExecuteCommandAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        try
        {
            if (!string.Equals(request.ToolName, "RunCommand", StringComparison.OrdinalIgnoreCase)) return Fail(request.ToolName, "Unknown tool.");
            if (!request.Arguments.TryGetValue("command", out var command) || string.IsNullOrWhiteSpace(command)) throw new InvalidOperationException("Missing command.");
            request.Arguments.TryGetValue("workingDirectory", out var workingDirectory);
            var timeoutMs = ParseInt(request, "timeoutMs", 60000);
            var psi = new ProcessStartInfo("cmd.exe", "/d /c " + command)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                CreateNoWindow = true,
                WorkingDirectory = string.IsNullOrWhiteSpace(workingDirectory) ? Environment.CurrentDirectory : workingDirectory
            };
            using var process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start cmd.exe.");
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(timeoutMs);
            var outTask = process.StandardOutput.ReadToEndAsync();
            var errTask = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync(cts.Token);
            return new ToolCallResultDto { Success = process.ExitCode == 0, ToolName = request.ToolName, Result = $"ExitCode: {process.ExitCode}\n--- STDOUT ---\n{await outTask}\n--- STDERR ---\n{await errTask}" };
        }
        catch (OperationCanceledException)
        {
            return Fail(request.ToolName, "Proces przekroczył timeout lub został anulowany.");
        }
        catch (Exception ex)
        {
            return Fail(request.ToolName, $"Wyjątek podczas wykonania polecenia: {ex.Message}");
        }
    }
    private static int ParseInt(ToolCallRequestDto request, string key, int fallback) => request.Arguments.TryGetValue(key, out var raw) && int.TryParse(raw, out var value) && value > 0 ? value : fallback;
    private static ToolCallResultDto Fail(string name, string result) => new() { Success = false, ToolName = name, Result = result };
}
