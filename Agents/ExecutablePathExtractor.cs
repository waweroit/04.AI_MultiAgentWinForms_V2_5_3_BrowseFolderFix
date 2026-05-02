using System.Text.RegularExpressions;

namespace MultiAgentOllamaWinForms.Agents;

internal static partial class ExecutablePathExtractor
{
    private static readonly Regex ExePathRegex = new(
        @"(?i)\b[a-z]:\\(?:[^\\/:*?""<>|\r\n]+\\)*[^\\/:*?""<>|\r\n]*\.exe\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string Extract(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var match = ExePathRegex.Match(text);
        return match.Success ? match.Value : string.Empty;
    }
}
