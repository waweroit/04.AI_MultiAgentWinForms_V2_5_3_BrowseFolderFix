using System;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MultiAgentOllamaWinForms.Models;

namespace MultiAgentOllamaWinForms.Services
{
    public sealed class PowerShellToolService : IPowerShellToolService
    {
        private const string ToolName = "RunPowerShell";

        public async Task<ToolCallResultDto> ExecutePowerShellAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                if (!string.Equals(request.ToolName, ToolName, StringComparison.OrdinalIgnoreCase))
                {
                    return Fail(request.ToolName, $"Nieznany tool '{request.ToolName}'.");
                }

                if (!request.Arguments.TryGetValue("script", out var script) || string.IsNullOrWhiteSpace(script))
                {
                    throw new InvalidOperationException("Brak wymaganego argumentu 'script'.");
                }

                request.Arguments.TryGetValue("workingDirectory", out var workingDirectory);

                var timeoutMs = 60000;
                if (request.Arguments.TryGetValue("timeoutMs", out var timeoutStr) && int.TryParse(timeoutStr, out var parsed))
                {
                    timeoutMs = parsed;
                }

                if (timeoutMs <= 0)
                {
                    timeoutMs = 60000;
                }

                if (!string.IsNullOrWhiteSpace(workingDirectory) && !System.IO.Directory.Exists(workingDirectory))
                {
                    return Fail(ToolName, $"Working directory nie istnieje: {workingDirectory}");
                }

                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command " + QuoteArgument(script),
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                    CreateNoWindow = true
                };

                if (!string.IsNullOrWhiteSpace(workingDirectory))
                {
                    psi.WorkingDirectory = workingDirectory;
                }

                using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };

                var stdout = new StringBuilder();
                var stderr = new StringBuilder();

                var stdoutTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var stderrTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var exitTcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);

                process.OutputDataReceived += (_, e) =>
                {
                    if (e.Data is null)
                    {
                        stdoutTcs.TrySetResult(true);
                        return;
                    }

                    stdout.AppendLine(e.Data);
                };

                process.ErrorDataReceived += (_, e) =>
                {
                    if (e.Data is null)
                    {
                        stderrTcs.TrySetResult(true);
                        return;
                    }

                    stderr.AppendLine(e.Data);
                };

                process.Exited += (_, _) =>
                {
                    try
                    {
                        exitTcs.TrySetResult(process.ExitCode);
                    }
                    catch (Exception ex)
                    {
                        exitTcs.TrySetException(ex);
                    }
                };

                if (!process.Start())
                {
                    return Fail(ToolName, "Nie udało się uruchomić procesu.");
                }

                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                using var timeoutCts = new CancellationTokenSource();
                using var cancellationTcs = new CancellationTokenTaskSource(cancellationToken);

                var delayTask = Task.Delay(timeoutMs, timeoutCts.Token);
                var completedTask = await Task.WhenAny(exitTcs.Task, delayTask, cancellationTcs.Task).ConfigureAwait(false);

                if (completedTask == exitTcs.Task)
                {
                    timeoutCts.Cancel();
                    await Task.WhenAll(stdoutTcs.Task, stderrTcs.Task).ConfigureAwait(false);

                    var exitCode = await exitTcs.Task.ConfigureAwait(false);
                    var resultText = BuildResult(exitCode, stdout.ToString(), stderr.ToString());

                    return new ToolCallResultDto
                    {
                        Success = exitCode == 0,
                        ToolName = ToolName,
                        Result = resultText
                    };
                }

                TryKill(process);

                if (completedTask == delayTask)
                {
                    return Fail(ToolName, $"Proces przekroczył timeout {timeoutMs} ms.");
                }

                cancellationToken.ThrowIfCancellationRequested();
                return Fail(ToolName, "Nieoczekiwany stan wykonania procesu.");
            }
            catch (OperationCanceledException)
            {
                return new ToolCallResultDto
                {
                    Success = false,
                    ToolName = request.ToolName,
                    Result = "Anulowano."
                };
            }
            catch (Exception ex)
            {
                return Fail(request.ToolName, $"Wyjątek podczas wykonania polecenia: {ex.Message}");
            }
        }

        private static string BuildResult(int exitCode, string stdout, string stderr)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"ExitCode: {exitCode}");
            sb.AppendLine("--- STDOUT ---");
            sb.AppendLine(string.IsNullOrWhiteSpace(stdout) ? "(empty)" : stdout.TrimEnd());
            sb.AppendLine("--- STDERR ---");
            sb.AppendLine(string.IsNullOrWhiteSpace(stderr) ? "(empty)" : stderr.TrimEnd());
            return sb.ToString();
        }

        private static string QuoteArgument(string s)
        {
            return "\"" + s.Replace("\"", "\\\"") + "\"";
        }

        private static void TryKill(Process process)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(true);
                }
            }
            catch
            {
            }
        }

        private static ToolCallResultDto Fail(string toolName, string result)
            => new()
            {
                Success = false,
                ToolName = toolName,
                Result = result
            };

        private sealed class CancellationTokenTaskSource : IDisposable
        {
            private readonly TaskCompletionSource<bool> _tcs =
                new(TaskCreationOptions.RunContinuationsAsynchronously);

            private readonly CancellationTokenRegistration _registration;

            public CancellationTokenTaskSource(CancellationToken cancellationToken)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    _tcs.TrySetCanceled(cancellationToken);
                    return;
                }

                _registration = cancellationToken.Register(() => _tcs.TrySetCanceled(cancellationToken));
            }

            public Task Task => _tcs.Task;

            public void Dispose()
            {
                _registration.Dispose();
            }
        }
    }
}
