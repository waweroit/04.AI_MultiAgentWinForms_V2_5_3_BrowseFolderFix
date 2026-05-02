using System;
using System.Linq;
using System.Text.Json;
using MultiAgentOllamaWinForms.Models;

namespace MultiAgentOllamaWinForms.Agents;

internal static class AgentMessageCompressor
{
    public static string CompactToolResult(AgentAiClientShim serializer, ToolCallResultDto result, int maxLen = 12000)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(result.Result) ? "{}" : result.Result);
            var root = doc.RootElement;
            var toolRoot = TryGetWrappedToolRoot(root, out var autoScreenshotAnalysis);

            using var stream = new System.IO.MemoryStream();
            using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false });

            writer.WriteStartObject();
            writer.WriteString("kind", "tool_result");
            writer.WriteBoolean("success", result.Success);
            writer.WriteString("toolName", result.ToolName ?? string.Empty);
            writer.WriteString("instruction", "Treat this as the result of the previous assistant tool call. Use structured fields such as handles, titles, ids and screenshot paths as authoritative evidence.");

            if (toolRoot.ValueKind == JsonValueKind.Object)
            {
                WriteCommonToolFields(toolRoot, writer);
                WriteGuiFields(toolRoot, writer);
                WriteBrowserFields(toolRoot, writer);
                WriteGenericShortFields(toolRoot, writer);
            }
            else
            {
                writer.WriteString("result", Trim(result.Result, 2000));
            }

            if (autoScreenshotAnalysis.ValueKind == JsonValueKind.Object)
            {
                writer.WritePropertyName("AutoScreenshotAnalysis");
                WriteScreenshotAnalysisSummary(autoScreenshotAnalysis, writer);
            }

            writer.WriteEndObject();
            writer.Flush();

            var s = System.Text.Encoding.UTF8.GetString(stream.ToArray());
            return s.Length <= maxLen ? s : s[..maxLen];
        }
        catch
        {
            var fallback = serializer.Serialize(result);
            return fallback.Length <= maxLen ? fallback : fallback[..maxLen];
        }
    }

    private static JsonElement TryGetWrappedToolRoot(JsonElement root, out JsonElement autoScreenshotAnalysis)
    {
        autoScreenshotAnalysis = default;

        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("AutoScreenshotAnalysis", out var analysis))
        {
            autoScreenshotAnalysis = analysis;
        }

        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("ToolResult", out var wrapped))
        {
            return wrapped;
        }

        return root;
    }

    private static void WriteCommonToolFields(JsonElement root, Utf8JsonWriter writer)
    {
        CopyIfPresent(root, writer, "SessionId");
        CopyIfPresent(root, writer, "Closed");
        CopyIfPresent(root, writer, "Navigated");
        CopyIfPresent(root, writer, "Direction");
        CopyIfPresent(root, writer, "ScreenshotPath");
        CopyIfPresent(root, writer, "StartedProcess");
        CopyIfPresent(root, writer, "ProcessId");
        CopyIfPresent(root, writer, "ProcessName");
        CopyIfPresent(root, writer, "MainWindowTitle");
        CopyIfPresent(root, writer, "ActiveWindowTitle");
        CopyIfPresent(root, writer, "Notes");
        CopyIfPresent(root, writer, "Error");
        CopyIfPresent(root, writer, "Message");
    }

    private static void WriteGuiFields(JsonElement root, Utf8JsonWriter writer)
    {
        if (root.TryGetProperty("MainWindow", out var mainWindow))
        {
            writer.WritePropertyName("MainWindow");
            WriteWindowSummary(mainWindow, writer);
        }

        if (root.TryGetProperty("ActiveWindow", out var activeWindow))
        {
            writer.WritePropertyName("ActiveWindow");
            WriteWindowSummary(activeWindow, writer);
        }

        if (root.TryGetProperty("TopLevelWindows", out var topLevelWindows))
        {
            writer.WritePropertyName("ImportantTopLevelWindows");
            WriteImportantWindows(topLevelWindows, writer, 16);
        }

        if (root.TryGetProperty("ChildWindows", out var childWindows))
        {
            writer.WritePropertyName("ImportantChildWindows");
            WriteImportantWindows(childWindows, writer, 80);
        }

        if (root.TryGetProperty("Windows", out var windows))
        {
            writer.WritePropertyName("ImportantWindows");
            WriteImportantWindows(windows, writer, 80);
        }

        if (root.TryGetProperty("Elements", out var elements))
        {
            writer.WritePropertyName("ImportantElements");
            WriteImportantWindows(elements, writer, 80);
        }
    }

    private static void WriteBrowserFields(JsonElement root, Utf8JsonWriter writer)
    {
        if (root.TryGetProperty("Action", out var action))
        {
            writer.WritePropertyName("Action");
            WriteTruncated(action, writer, 1200);
        }

        if (root.TryGetProperty("Search", out var search))
        {
            writer.WritePropertyName("Search");
            WriteTruncated(search, writer, 2200);
        }

        if (root.TryGetProperty("SessionInfo", out var info))
        {
            writer.WritePropertyName("SessionInfo");
            WriteTruncated(info, writer, 1800);
        }

        if (root.TryGetProperty("PageState", out var pageState))
        {
            writer.WritePropertyName("PageState");
            WritePageState(pageState, writer);
        }
        else
        {
            if (root.TryGetProperty("Url", out var url)) { writer.WritePropertyName("Url"); url.WriteTo(writer); }
            if (root.TryGetProperty("Title", out var title)) { writer.WritePropertyName("Title"); title.WriteTo(writer); }
            if (root.TryGetProperty("DocumentReadyState", out var ready)) { writer.WritePropertyName("DocumentReadyState"); ready.WriteTo(writer); }
        }
    }

    private static void WriteGenericShortFields(JsonElement root, Utf8JsonWriter writer)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (IsAlreadyHandled(property.Name))
            {
                continue;
            }

            if (property.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
            {
                writer.WritePropertyName(property.Name);
                if (property.Value.ValueKind == JsonValueKind.String)
                    writer.WriteStringValue(Trim(property.Value.GetString(), 600));
                else
                    property.Value.WriteTo(writer);
            }
        }
    }

    private static bool IsAlreadyHandled(string name)
    {
        var handled = new[]
        {
            "SessionId", "Closed", "Navigated", "Direction", "ScreenshotPath", "StartedProcess", "ProcessId", "ProcessName",
            "MainWindowTitle", "ActiveWindowTitle", "Notes", "Error", "Message", "MainWindow", "ActiveWindow",
            "TopLevelWindows", "ChildWindows", "Windows", "Elements", "Action", "Search", "SessionInfo", "PageState",
            "Url", "Title", "DocumentReadyState", "Html", "VisibleText"
        };

        return handled.Contains(name, StringComparer.OrdinalIgnoreCase);
    }

    private static void CopyIfPresent(JsonElement root, Utf8JsonWriter writer, string name)
    {
        if (root.TryGetProperty(name, out var value))
        {
            writer.WritePropertyName(name);
            value.WriteTo(writer);
        }
    }

    private static void WritePageState(JsonElement pageState, Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        CopyIfPresent(pageState, writer, "SessionId");
        CopyIfPresent(pageState, writer, "Url");
        CopyIfPresent(pageState, writer, "Title");
        CopyIfPresent(pageState, writer, "DocumentReadyState");
        CopyIfPresent(pageState, writer, "Selector");
        if (pageState.TryGetProperty("VisibleText", out var vt) && vt.ValueKind == JsonValueKind.String)
            writer.WriteString("VisibleText", Trim(vt.GetString(), 1600));
        if (pageState.TryGetProperty("Html", out var html) && html.ValueKind == JsonValueKind.String)
            writer.WriteString("Html", Trim(html.GetString(), 900));
        CopyIfPresent(pageState, writer, "ScreenshotPath");
        writer.WriteEndObject();
    }

    private static void WriteWindowSummary(JsonElement element, Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        CopyIfPresent(element, writer, "Handle");
        CopyIfPresent(element, writer, "AutomationId");
        CopyIfPresent(element, writer, "Name");
        CopyIfPresent(element, writer, "Title");
        CopyIfPresent(element, writer, "ControlType");
        CopyIfPresent(element, writer, "ClassName");
        CopyIfPresent(element, writer, "Visible");
        CopyIfPresent(element, writer, "Enabled");
        CopyIfPresent(element, writer, "IsOffscreen");
        CopyIfPresent(element, writer, "Left");
        CopyIfPresent(element, writer, "Top");
        CopyIfPresent(element, writer, "Width");
        CopyIfPresent(element, writer, "Height");
        writer.WriteEndObject();
    }

    private static void WriteImportantWindows(JsonElement array, Utf8JsonWriter writer, int maxItems)
    {
        writer.WriteStartArray();

        if (array.ValueKind != JsonValueKind.Array)
        {
            writer.WriteEndArray();
            return;
        }

        var count = 0;
        foreach (var item in array.EnumerateArray())
        {
            if (count >= maxItems)
                break;

            if (!IsImportantWindow(item))
                continue;

            WriteWindowSummary(item, writer);
            count++;
        }

        writer.WriteEndArray();
    }

    private static bool IsImportantWindow(JsonElement element)
    {
        var title = GetString(element, "Title");
        var name = GetString(element, "Name");
        var automationId = GetString(element, "AutomationId");
        var className = GetString(element, "ClassName");
        var controlType = GetString(element, "ControlType");
        var visible = GetBool(element, "Visible", true);
        var enabled = GetBool(element, "Enabled", true);
        var isOffscreen = GetBool(element, "IsOffscreen", false);

        if (!visible || !enabled || isOffscreen)
            return false;

        if (!string.IsNullOrWhiteSpace(title) || !string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(automationId))
            return true;

        return className.Contains("BUTTON", StringComparison.OrdinalIgnoreCase)
            || className.Contains("EDIT", StringComparison.OrdinalIgnoreCase)
            || className.Contains("COMBOBOX", StringComparison.OrdinalIgnoreCase)
            || className.Contains("LISTBOX", StringComparison.OrdinalIgnoreCase)
            || className.Contains("TREEVIEW", StringComparison.OrdinalIgnoreCase)
            || className.Contains("SysTabControl32", StringComparison.OrdinalIgnoreCase)
            || controlType.Contains("Button", StringComparison.OrdinalIgnoreCase)
            || controlType.Contains("Edit", StringComparison.OrdinalIgnoreCase)
            || controlType.Contains("ComboBox", StringComparison.OrdinalIgnoreCase)
            || controlType.Contains("List", StringComparison.OrdinalIgnoreCase)
            || controlType.Contains("Tab", StringComparison.OrdinalIgnoreCase);
    }

    private static void WriteScreenshotAnalysisSummary(JsonElement analysis, Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        CopyIfPresent(analysis, writer, "Provider");
        CopyIfPresent(analysis, writer, "Success");
        CopyIfPresent(analysis, writer, "Summary");
        CopyIfPresent(analysis, writer, "PrimaryWindowTitle");
        CopyIfPresent(analysis, writer, "DialogTitle");
        CopyIfPresent(analysis, writer, "ModalDialogLikely");
        CopyIfPresent(analysis, writer, "ErrorMessageLikely");
        CopyIfPresent(analysis, writer, "SuggestedNextAction");
        if (analysis.TryGetProperty("Observations", out var observations))
        {
            writer.WritePropertyName("Observations");
            WriteTruncated(observations, writer, 1600);
        }
        writer.WriteEndObject();
    }

    private static void WriteTruncated(JsonElement element, Utf8JsonWriter writer, int maxLen)
    {
        var raw = element.GetRawText();
        if (raw.Length <= maxLen)
        {
            element.WriteTo(writer);
            return;
        }
        writer.WriteStringValue(raw[..maxLen]);
    }

    private static string GetString(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
    }

    private static bool GetBool(JsonElement element, string name, bool defaultValue)
    {
        if (!element.TryGetProperty(name, out var value))
            return defaultValue;

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => defaultValue
        };
    }

    private static string Trim(string? value, int maxLen)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return value.Length <= maxLen ? value : value[..maxLen];
    }
}

internal sealed class AgentAiClientShim
{
    private readonly Func<object, string> _serialize;
    public AgentAiClientShim(Func<object, string> serialize) => _serialize = serialize;
    public string Serialize(object value) => _serialize(value);
}
