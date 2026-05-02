using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MultiAgentOllamaWinForms.Models;

namespace MultiAgentOllamaWinForms.Services;

public sealed class FileToolService : IFileToolService
{
    private readonly string _workspaceRoot;
    private static readonly HashSet<string> ReadOnlyTools = new(StringComparer.OrdinalIgnoreCase) { "ReadTextFile", "FileExists", "DirectoryExists", "ListDirectory" };
    private static readonly HashSet<string> ReadWriteTools = new(StringComparer.OrdinalIgnoreCase) { "ReadTextFile", "WriteTextFile", "AppendTextFile", "FileExists", "DirectoryExists", "CreateDirectory", "DeleteDirectory", "CreateFile", "DeleteFile", "ListDirectory", "ReplaceTextInFile" };

    public FileToolService(string workspaceRoot)
    {
        _workspaceRoot = Path.GetFullPath(workspaceRoot);
        Directory.CreateDirectory(_workspaceRoot);
    }

    public Task<ToolCallResultDto> ExecuteReadWriteToolAsync(ToolCallRequestDto request, CancellationToken cancellationToken) => ExecuteAsync(request, ReadWriteTools, cancellationToken);
    public Task<ToolCallResultDto> ExecuteReadOnlyToolAsync(ToolCallRequestDto request, CancellationToken cancellationToken) => ExecuteAsync(request, ReadOnlyTools, cancellationToken);

    private Task<ToolCallResultDto> ExecuteAsync(ToolCallRequestDto request, HashSet<string> allowedTools, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            if (!allowedTools.Contains(request.ToolName)) return Task.FromResult(Fail(request.ToolName, $"Tool '{request.ToolName}' is not allowed."));
            var result = request.ToolName switch
            {
                "ReadTextFile" => ReadTextFile(request),
                "WriteTextFile" => WriteTextFile(request),
                "AppendTextFile" => AppendTextFile(request),
                "FileExists" => Ok(request.ToolName, File.Exists(RequirePath(request)).ToString()),
                "DirectoryExists" => Ok(request.ToolName, Directory.Exists(RequirePath(request)).ToString()),
                "CreateDirectory" => CreateDirectory(request),
                "DeleteDirectory" => DeleteDirectory(request),
                "CreateFile" => CreateFile(request),
                "DeleteFile" => DeleteFile(request),
                "ListDirectory" => ListDirectory(request),
                "ReplaceTextInFile" => ReplaceTextInFile(request),
                _ => Fail(request.ToolName, "Unknown file tool.")
            };
            return Task.FromResult(result);
        }
        catch (Exception ex)
        {
            return Task.FromResult(Fail(request.ToolName, ex.Message));
        }
    }

    private ToolCallResultDto ReadTextFile(ToolCallRequestDto request)
    {
        var path = RequirePath(request);
        return File.Exists(path) ? Ok(request.ToolName, File.ReadAllText(path, Encoding.UTF8)) : Fail(request.ToolName, $"Plik nie istnieje: {path}");
    }
    private ToolCallResultDto WriteTextFile(ToolCallRequestDto request)
    {
        var path = RequirePath(request); EnsureParent(path); File.WriteAllText(path, GetRequired(request, "content"), Encoding.UTF8); return Ok(request.ToolName, $"Zapisano plik: {path}");
    }
    private ToolCallResultDto AppendTextFile(ToolCallRequestDto request)
    {
        var path = RequirePath(request); EnsureParent(path); File.AppendAllText(path, GetRequired(request, "content"), Encoding.UTF8); return Ok(request.ToolName, $"Dopisano do pliku: {path}");
    }
    private ToolCallResultDto CreateDirectory(ToolCallRequestDto request)
    {
        var path = RequirePath(request); Directory.CreateDirectory(path); return Ok(request.ToolName, $"Utworzono katalog: {path}");
    }
    private ToolCallResultDto DeleteDirectory(ToolCallRequestDto request)
    {
        var path = RequirePath(request); if (!Directory.Exists(path)) return Fail(request.ToolName, $"Katalog nie istnieje: {path}"); Directory.Delete(path, true); return Ok(request.ToolName, $"Usunięto katalog: {path}");
    }
    private ToolCallResultDto CreateFile(ToolCallRequestDto request)
    {
        var path = RequirePath(request); EnsureParent(path); var content = request.Arguments.TryGetValue("content", out var c) ? c : string.Empty; File.WriteAllText(path, content, Encoding.UTF8); return Ok(request.ToolName, $"Utworzono plik: {path}");
    }
    private ToolCallResultDto DeleteFile(ToolCallRequestDto request)
    {
        var path = RequirePath(request); if (!File.Exists(path)) return Fail(request.ToolName, $"Plik nie istnieje: {path}"); File.Delete(path); return Ok(request.ToolName, $"Usunięto plik: {path}");
    }
    private ToolCallResultDto ListDirectory(ToolCallRequestDto request)
    {
        var path = RequirePath(request); if (!Directory.Exists(path)) return Fail(request.ToolName, $"Katalog nie istnieje: {path}"); var entries = Directory.GetDirectories(path).Select(d => "[DIR]  " + Path.GetFileName(d)).Concat(Directory.GetFiles(path).Select(f => "[FILE] " + Path.GetFileName(f))); var text = string.Join(Environment.NewLine, entries); return Ok(request.ToolName, string.IsNullOrWhiteSpace(text) ? "(empty)" : text);
    }
    private ToolCallResultDto ReplaceTextInFile(ToolCallRequestDto request)
    {
        var path = RequirePath(request); if (!File.Exists(path)) return Fail(request.ToolName, $"Plik nie istnieje: {path}"); var oldText = GetRequired(request, "oldText"); var newText = GetRequired(request, "newText"); var content = File.ReadAllText(path, Encoding.UTF8); if (!content.Contains(oldText, StringComparison.Ordinal)) return Fail(request.ToolName, "Nie znaleziono oldText w pliku."); File.WriteAllText(path, content.Replace(oldText, newText, StringComparison.Ordinal), Encoding.UTF8); return Ok(request.ToolName, $"Zmieniono tekst w pliku: {path}");
    }

    private string RequirePath(ToolCallRequestDto request)
    {
        var raw = GetRequired(request, "path");
        var full = Path.GetFullPath(Path.IsPathRooted(raw) ? raw : Path.Combine(_workspaceRoot, raw));
        if (!full.StartsWith(_workspaceRoot, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Ścieżka wychodzi poza workspace.");
        return full;
    }
    private static string GetRequired(ToolCallRequestDto request, string key) => request.Arguments.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : throw new InvalidOperationException($"Brak wymaganego argumentu '{key}'.");
    private static void EnsureParent(string path) { var dir = Path.GetDirectoryName(path); if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir); }
    private static ToolCallResultDto Ok(string name, string result) => new() { Success = true, ToolName = name, Result = result };
    private static ToolCallResultDto Fail(string name, string result) => new() { Success = false, ToolName = name, Result = result };
}
