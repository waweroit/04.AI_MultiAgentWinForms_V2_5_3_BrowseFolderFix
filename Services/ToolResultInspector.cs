using System.Text.Json;

namespace MultiAgentOllamaWinForms.Services;

internal static class ToolResultInspector
{
    public static string TryExtractString(string json, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(json)) return string.Empty;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (TryFindProperty(doc.RootElement, propertyName, out var value) && value.ValueKind == JsonValueKind.String)
            {
                return value.GetString() ?? string.Empty;
            }
        }
        catch
        {
        }

        return string.Empty;
    }

    public static int? TryExtractInt(string json, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (TryFindProperty(doc.RootElement, propertyName, out var value) && value.TryGetInt32(out var intValue))
            {
                return intValue;
            }
        }
        catch
        {
        }

        return null;
    }

    public static string TryExtractScreenshotPath(string json)
    {
        var direct = TryExtractString(json, "ScreenshotPath");
        if (!string.IsNullOrWhiteSpace(direct)) return direct;
        return string.Empty;
    }

    public static string TryExtractAutoScreenshotAnalysisJson(string rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText)) return string.Empty;
        var marker = "[AUTO_SCREENSHOT_ANALYSIS]";
        var index = rawText.IndexOf(marker, System.StringComparison.Ordinal);
        if (index < 0) return string.Empty;
        return rawText[(index + marker.Length)..].Trim();
    }

    private static bool TryFindProperty(JsonElement element, string propertyName, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, propertyName, System.StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }

                if (TryFindProperty(property.Value, propertyName, out value))
                {
                    return true;
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                if (TryFindProperty(item, propertyName, out value))
                {
                    return true;
                }
            }
        }

        value = default;
        return false;
    }
}
