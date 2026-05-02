using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MultiAgentOllamaWinForms.Models;

namespace MultiAgentOllamaWinForms.Services;

public sealed class InjectionToolService : IInjectionToolService
{
    private static readonly Regex PlaceholderRegex = new(@"\{\{\s*(?<name>[A-Za-z0-9_\-\.]+)\s*\}\}", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private readonly ConcurrentDictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

    public Task<ToolCallResultDto> ExecuteAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return request.ToolName switch
        {
            "SetInjectionValue" => Task.FromResult(SetValue(request)),
            "GetInjectionValue" => Task.FromResult(GetValue(request)),
            "ListInjectionValues" => Task.FromResult(ListValues(request)),
            "RemoveInjectionValue" => Task.FromResult(RemoveValue(request)),
            "ClearInjectionValues" => Task.FromResult(ClearValues(request)),
            "ResolveInjectedText" => Task.FromResult(ResolveInjectedText(request)),
            _ => Task.FromResult(new ToolCallResultDto { Success = false, ToolName = request.ToolName, Result = "Unknown injection tool." })
        };
    }

    public ToolCallRequestDto ResolveArguments(ToolCallRequestDto request)
    {
        if (request.Arguments.Count == 0)
        {
            return request;
        }

        var resolved = request.Arguments.ToDictionary(kv => kv.Key, kv => ResolvePlaceholders(kv.Value), StringComparer.OrdinalIgnoreCase);
        return new ToolCallRequestDto
        {
            ToolName = request.ToolName,
            Arguments = resolved,
            Reason = request.Reason
        };
    }

    public void Seed(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        _values[key.Trim()] = value;
    }

    private ToolCallResultDto SetValue(ToolCallRequestDto request)
    {
        try
        {
            var key = GetRequired(request, "key");
            var value = GetRequired(request, "value");
            var overwrite = ParseBool(request, "overwrite", true);
            var resolvedValue = ResolvePlaceholders(value);

            if (!overwrite && _values.ContainsKey(key))
            {
                return new ToolCallResultDto
                {
                    Success = false,
                    ToolName = request.ToolName,
                    Result = $"Injection key already exists: {key}"
                };
            }

            _values[key] = resolvedValue;
            return new ToolCallResultDto
            {
                Success = true,
                ToolName = request.ToolName,
                Result = $"Stored injection value. Key={key}; Value={resolvedValue}"
            };
        }
        catch (Exception ex)
        {
            return new ToolCallResultDto { Success = false, ToolName = request.ToolName, Result = ex.Message };
        }
    }

    private ToolCallResultDto GetValue(ToolCallRequestDto request)
    {
        try
        {
            var key = GetRequired(request, "key");
            if (!_values.TryGetValue(key, out var value))
            {
                return new ToolCallResultDto { Success = false, ToolName = request.ToolName, Result = $"Injection key not found: {key}" };
            }

            return new ToolCallResultDto { Success = true, ToolName = request.ToolName, Result = $"Key={key}; Value={value}" };
        }
        catch (Exception ex)
        {
            return new ToolCallResultDto { Success = false, ToolName = request.ToolName, Result = ex.Message };
        }
    }

    private ToolCallResultDto ListValues(ToolCallRequestDto request)
    {
        var items = _values.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => $"{kv.Key}={kv.Value}")
            .ToArray();

        return new ToolCallResultDto
        {
            Success = true,
            ToolName = request.ToolName,
            Result = items.Length == 0 ? "No injection values stored." : string.Join(Environment.NewLine, items)
        };
    }

    private ToolCallResultDto RemoveValue(ToolCallRequestDto request)
    {
        try
        {
            var key = GetRequired(request, "key");
            var removed = _values.TryRemove(key, out var value);
            return new ToolCallResultDto
            {
                Success = removed,
                ToolName = request.ToolName,
                Result = removed ? $"Removed injection value. Key={key}; Value={value}" : $"Injection key not found: {key}"
            };
        }
        catch (Exception ex)
        {
            return new ToolCallResultDto { Success = false, ToolName = request.ToolName, Result = ex.Message };
        }
    }

    private ToolCallResultDto ClearValues(ToolCallRequestDto request)
    {
        var count = _values.Count;
        _values.Clear();
        return new ToolCallResultDto { Success = true, ToolName = request.ToolName, Result = $"Cleared injection values. Count={count}" };
    }

    private ToolCallResultDto ResolveInjectedText(ToolCallRequestDto request)
    {
        try
        {
            var text = GetRequired(request, "text");
            var resolved = ResolvePlaceholders(text);
            return new ToolCallResultDto { Success = true, ToolName = request.ToolName, Result = resolved };
        }
        catch (Exception ex)
        {
            return new ToolCallResultDto { Success = false, ToolName = request.ToolName, Result = ex.Message };
        }
    }

    private string ResolvePlaceholders(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return input ?? string.Empty;
        }

        return PlaceholderRegex.Replace(input, match =>
        {
            var name = match.Groups["name"].Value;
            return _values.TryGetValue(name, out var value) ? value : match.Value;
        });
    }

    private static string GetRequired(ToolCallRequestDto request, string key)
        => request.Arguments.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException($"Missing required argument: {key}");

    private static bool ParseBool(ToolCallRequestDto request, string key, bool fallback)
        => request.Arguments.TryGetValue(key, out var raw) && bool.TryParse(raw, out var value) ? value : fallback;
}
