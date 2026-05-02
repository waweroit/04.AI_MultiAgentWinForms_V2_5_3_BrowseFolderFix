using System;
using MultiAgentOllamaWinForms.Models;

namespace MultiAgentOllamaWinForms.Agents;

internal static class ToolNameCanonicalizer
{
    public static ToolCallRequestDto Canonicalize(ToolCallRequestDto request)
    {
        var normalized = Canonicalize(request.ToolName);
        if (string.Equals(normalized, request.ToolName, StringComparison.Ordinal))
        {
            return request;
        }

        return new ToolCallRequestDto
        {
            ToolName = normalized,
            Arguments = request.Arguments,
            Reason = request.Reason
        };
    }

    public static string Canonicalize(string? toolName)
    {
        if (string.IsNullOrWhiteSpace(toolName))
        {
            return string.Empty;
        }

        var value = toolName.Trim();
        var lastDot = value.LastIndexOf('.');
        if (lastDot >= 0 && lastDot < value.Length - 1)
        {
            value = value[(lastDot + 1)..];
        }

        return value.Trim();
    }
}
