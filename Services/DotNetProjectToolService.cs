using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using MultiAgentOllamaWinForms.Models;

namespace MultiAgentOllamaWinForms.Services;

public sealed class DotNetProjectToolService : IDotNetProjectToolService
{
    private readonly string _workspaceRoot;
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

    public DotNetProjectToolService(string workspaceRoot)
    {
        _workspaceRoot = Path.GetFullPath(workspaceRoot);
        Directory.CreateDirectory(_workspaceRoot);
    }

    public Task<ToolCallResultDto> ExecuteAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return request.ToolName switch
        {
            "InspectDotNetProject" => Task.FromResult(Inspect(request)),
            "InspectDotNetEnvironment" => Task.FromResult(InspectEnvironment(request)),
            "EnsureDotNetConsoleProject" => Task.FromResult(Ensure(request)),
            "BuildDotNetProject" => BuildAsync(request, cancellationToken),
            "RunDotNetProject" => RunAsync(request, cancellationToken),
            "ValidateDotNetProject" => Task.FromResult(Validate(request)),
            _ => Task.FromResult(Fail(request.ToolName, "Unknown .NET tool."))
        };
    }

    private ToolCallResultDto Ensure(ToolCallRequestDto request)
    {
        try
        {
            var root = ResolvePath(GetRequiredAny(request, "path", "projectPath", "projectDirectory"));
            Directory.CreateDirectory(root);

            var existedProgramBefore = File.Exists(Path.Combine(root, "Program.cs"));
            var projectName = request.Arguments.TryGetValue("projectName", out var pn) && !string.IsNullOrWhiteSpace(pn)
                ? SanitizeProjectName(pn)
                : SanitizeProjectName(Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
            var tfm = GetOptionalAny(request, "targetFramework", "framework") ?? "net8.0";
            var implicitUsings = ParseBool(request.Arguments.TryGetValue("implicitUsings", out var iu) ? iu : null, true) ? "enable" : "disable";
            var nullable = ParseBool(request.Arguments.TryGetValue("nullable", out var nb) ? nb : null, true) ? "enable" : "disable";
            var forceProgram = ParseBool(request.Arguments.TryGetValue("forceProgramCs", out var fp) ? fp : null, false);
            var topLevel = ParseBool(request.Arguments.TryGetValue("useTopLevelStatements", out var tl) ? tl : null, true);

            var csprojPath = Directory.GetFiles(root, "*.csproj", SearchOption.TopDirectoryOnly).FirstOrDefault()
                             ?? Path.Combine(root, projectName + ".csproj");
            var programPath = Path.Combine(root, "Program.cs");

            // Generic scaffold only. No task-specific behavior is hardcoded here.
            var csprojContent = $"""
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>{tfm}</TargetFramework>
    <ImplicitUsings>{implicitUsings}</ImplicitUsings>
    <Nullable>{nullable}</Nullable>
  </PropertyGroup>
</Project>
""";
            File.WriteAllText(csprojPath, csprojContent, new UTF8Encoding(false));

            var programCreatedOrUpdated = false;
            if (forceProgram || !File.Exists(programPath))
            {
                var template = topLevel
                    ? "// Replace with task-specific code.\nConsole.WriteLine(\"App started.\");\n"
                    : "using System;\ninternal static class Program\n{\n    private static void Main()\n    {\n        Console.WriteLine(\"App started.\");\n    }\n}\n";
                File.WriteAllText(programPath, template, new UTF8Encoding(false));
                programCreatedOrUpdated = true;
            }

            var payload = new
            {
                RootPath = root,
                ProjectName = Path.GetFileNameWithoutExtension(csprojPath),
                CsprojPath = csprojPath,
                ProgramCsPath = programPath,
                TargetFramework = tfm,
                ImplicitUsings = implicitUsings == "enable",
                Nullable = nullable == "enable",
                ProgramCreatedOrUpdated = programCreatedOrUpdated,
                ProgramExistedBefore = existedProgramBefore,
                ProjectEnsured = true
            };
            return Ok(request.ToolName, JsonSerializer.Serialize(payload, _jsonOptions));
        }
        catch (Exception ex)
        {
            return Fail(request.ToolName, ex.Message);
        }
    }

    private ToolCallResultDto Inspect(ToolCallRequestDto request)
    {
        try
        {
            return Ok(request.ToolName, JsonSerializer.Serialize(InspectProject(ResolvePath(GetRequiredAny(request, "path", "projectPath"))), _jsonOptions));
        }
        catch (Exception ex)
        {
            return Fail(request.ToolName, ex.Message);
        }
    }

    private ToolCallResultDto InspectEnvironment(ToolCallRequestDto request)
    {
        try
        {
            var info = RunProcess("dotnet", "--list-runtimes", Environment.CurrentDirectory, 15000);
            var sdks = RunProcess("dotnet", "--list-sdks", Environment.CurrentDirectory, 15000);
            var payload = new { Runtimes = info.StandardOutput, Sdks = sdks.StandardOutput };
            return Ok(request.ToolName, JsonSerializer.Serialize(payload, _jsonOptions));
        }
        catch (Exception ex)
        {
            return Fail(request.ToolName, ex.Message);
        }
    }

    private async Task<ToolCallResultDto> BuildAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        try
        {
            var inputPath = ResolvePath(GetRequiredAny(request, "path", "projectPath"));
            var configuration = request.Arguments.TryGetValue("configuration", out var cfg) && !string.IsNullOrWhiteSpace(cfg) ? cfg : "Debug";
            var timeoutMs = ParseInt(request.Arguments.TryGetValue("timeoutMs", out var timeout) ? timeout : null, 300000);
            var target = ResolveBuildTarget(inputPath);
            var workingDirectory = Directory.Exists(inputPath) ? inputPath : Path.GetDirectoryName(target)!;
            var result = await RunProcessAsync("dotnet", $"build \"{target}\" -c {configuration} --nologo", workingDirectory, timeoutMs, cancellationToken);
            var payload = new { BuildTarget = target, WorkingDirectory = workingDirectory, Configuration = configuration, ExitCode = result.ExitCode, StandardOutput = result.StandardOutput, StandardError = result.StandardError, Inspection = InspectProject(workingDirectory) };
            return result.ExitCode == 0 ? Ok(request.ToolName, JsonSerializer.Serialize(payload, _jsonOptions)) : Fail(request.ToolName, JsonSerializer.Serialize(payload, _jsonOptions));
        }
        catch (Exception ex)
        {
            return Fail(request.ToolName, ex.Message);
        }
    }

    private async Task<ToolCallResultDto> RunAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        try
        {
            var inputPath = ResolvePath(GetRequiredAny(request, "path", "projectPath"));
            var timeoutMs = ParseInt(request.Arguments.TryGetValue("timeoutMs", out var timeout) ? timeout : null, 120000);
            var programArgs = GetOptionalAny(request, "programArguments", "arguments") ?? string.Empty;
            var target = ResolveBuildTarget(inputPath);
            var workingDirectory = Directory.Exists(inputPath) ? inputPath : Path.GetDirectoryName(target)!;
            var cmd = $"run --project \"{target}\" --no-launch-profile" + (string.IsNullOrWhiteSpace(programArgs) ? string.Empty : " -- " + programArgs);
            var result = await RunProcessAsync("dotnet", cmd, workingDirectory, timeoutMs, cancellationToken);
            var payload = new { ProjectTarget = target, WorkingDirectory = workingDirectory, ExitCode = result.ExitCode, StandardOutput = result.StandardOutput, StandardError = result.StandardError };
            return result.ExitCode == 0 ? Ok(request.ToolName, JsonSerializer.Serialize(payload, _jsonOptions)) : Fail(request.ToolName, JsonSerializer.Serialize(payload, _jsonOptions));
        }
        catch (Exception ex)
        {
            return Fail(request.ToolName, ex.Message);
        }
    }

    private ToolCallResultDto Validate(ToolCallRequestDto request)
    {
        try
        {
            var inspection = InspectProject(ResolvePath(GetRequiredAny(request, "path", "projectPath")));
            var failures = new List<string>();
            if (!inspection.HasCsproj) failures.Add("Missing .csproj file.");
            var expectedFramework = request.Arguments.TryGetValue("expectedTargetFramework", out var expectedTfm) ? expectedTfm : null;
            if (!string.IsNullOrWhiteSpace(expectedFramework) && !string.Equals(expectedFramework, inspection.TargetFramework, StringComparison.OrdinalIgnoreCase)) failures.Add($"Expected TFM {expectedFramework}, actual {inspection.TargetFramework}");
            var payload = new { Inspection = inspection, Failures = failures, IsValid = failures.Count == 0 };
            return failures.Count == 0 ? Ok(request.ToolName, JsonSerializer.Serialize(payload, _jsonOptions)) : Fail(request.ToolName, JsonSerializer.Serialize(payload, _jsonOptions));
        }
        catch (Exception ex)
        {
            return Fail(request.ToolName, ex.Message);
        }
    }

    private ProjectInspectionResult InspectProject(string path)
    {
        var root = Directory.Exists(path) ? path : Path.GetDirectoryName(path)!;
        var csproj = Directory.GetFiles(root, "*.csproj", SearchOption.TopDirectoryOnly).OrderBy(x => x).ToList();
        string? tfm = null;
        string? outputType = null;
        if (csproj.Count > 0)
        {
            var doc = XDocument.Load(csproj[0]);
            tfm = doc.Descendants().FirstOrDefault(x => x.Name.LocalName == "TargetFramework")?.Value;
            outputType = doc.Descendants().FirstOrDefault(x => x.Name.LocalName == "OutputType")?.Value;
        }
        var sources = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories).OrderBy(x => x).ToList();
        var artifacts = Directory.GetFiles(root, "*.dll", SearchOption.AllDirectories).Concat(Directory.GetFiles(root, "*.exe", SearchOption.AllDirectories)).Where(x => x.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)).OrderBy(x => x).Take(30).ToList();
        return new ProjectInspectionResult { RootPath = root, HasCsproj = csproj.Count > 0, CsprojPaths = csproj, SourceFiles = sources, TargetFramework = tfm, OutputType = outputType, BuildArtifacts = artifacts };
    }

    private string ResolveBuildTarget(string inputPath)
    {
        if (File.Exists(inputPath)) return inputPath;
        var csproj = Directory.GetFiles(inputPath, "*.csproj", SearchOption.TopDirectoryOnly).OrderBy(x => x).FirstOrDefault();
        return csproj ?? throw new InvalidOperationException("No .csproj found.");
    }

    private string ResolvePath(string rawPath)
    {
        var full = Path.GetFullPath(Path.IsPathRooted(rawPath) ? rawPath : Path.Combine(_workspaceRoot, rawPath));
        if (!full.StartsWith(_workspaceRoot, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Ścieżka wychodzi poza workspace.");
        return full;
    }

    private static string GetRequired(ToolCallRequestDto request, string key) => request.Arguments.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : throw new InvalidOperationException($"Brak wymaganego argumentu '{key}'.");
    private static string GetRequiredAny(ToolCallRequestDto request, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (request.Arguments.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        throw new InvalidOperationException($"Brak wymaganego argumentu. Expected one of: {string.Join(", ", keys)}.");
    }

    private static string? GetOptionalAny(ToolCallRequestDto request, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (request.Arguments.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return null;
    }
    private static bool ParseBool(string? value, bool fallback) => bool.TryParse(value, out var parsed) ? parsed : fallback;
    private static int ParseInt(string? value, int fallback) => int.TryParse(value, out var parsed) && parsed > 0 ? parsed : fallback;
    private static string SanitizeProjectName(string value) => string.IsNullOrWhiteSpace(value) ? "App" : new string(value.Where(c => !Path.GetInvalidFileNameChars().Contains(c)).ToArray());

    private static ProcessExecutionResult RunProcess(string fileName, string arguments, string workingDirectory, int timeoutMs)
    {
        using var process = Process.Start(new ProcessStartInfo(fileName, arguments) { WorkingDirectory = workingDirectory, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, CreateNoWindow = true })!;
        if (!process.WaitForExit(timeoutMs)) throw new TimeoutException($"Proces przekroczył timeout {timeoutMs} ms.");
        return new ProcessExecutionResult(process.ExitCode, process.StandardOutput.ReadToEnd(), process.StandardError.ReadToEnd());
    }

    private static async Task<ProcessExecutionResult> RunProcessAsync(string fileName, string arguments, string workingDirectory, int timeoutMs, CancellationToken cancellationToken)
    {
        using var process = Process.Start(new ProcessStartInfo(fileName, arguments) { WorkingDirectory = workingDirectory, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, CreateNoWindow = true })!;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeoutMs);
        var outTask = process.StandardOutput.ReadToEndAsync();
        var errTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync(cts.Token);
        return new ProcessExecutionResult(process.ExitCode, await outTask, await errTask);
    }

    private static ToolCallResultDto Ok(string toolName, string result) => new() { Success = true, ToolName = toolName, Result = result };
    private static ToolCallResultDto Fail(string toolName, string result) => new() { Success = false, ToolName = toolName, Result = result };

    private sealed record ProcessExecutionResult(int ExitCode, string StandardOutput, string StandardError);
    private sealed class ProjectInspectionResult
    {
        public string RootPath { get; set; } = string.Empty;
        public bool HasCsproj { get; set; }
        public List<string> CsprojPaths { get; set; } = new();
        public List<string> SourceFiles { get; set; } = new();
        public string? TargetFramework { get; set; }
        public string? OutputType { get; set; }
        public List<string> BuildArtifacts { get; set; } = new();
    }
}
