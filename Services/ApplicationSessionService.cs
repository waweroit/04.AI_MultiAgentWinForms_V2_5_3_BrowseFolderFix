using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MultiAgentOllamaWinForms.Models;

namespace MultiAgentOllamaWinForms.Services;

public sealed class ApplicationSessionService : IApplicationSessionService
{
    public AutSessionDto? Current { get; private set; }

    public void Clear() => Current = null;

    public Task<bool> TryRegisterFromToolResultAsync(string executablePath, string toolResult, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(toolResult)) return Task.FromResult(false);

        try
        {
            using var doc = JsonDocument.Parse(toolResult);
            var root = doc.RootElement;

            var desktopRegistered = TryRegisterDesktopSession(executablePath ?? string.Empty, root);
            var browserRegistered = TryRegisterBrowserSession(root);
            return Task.FromResult(desktopRegistered || browserRegistered);
        }
        catch
        {
            return Task.FromResult(false);
        }
    }

    public bool HasReusableAuthenticatedBrowserSession()
        => Current is { BrowserSessionActive: true, BrowserAuthLikely: true } && !Current.BrowserLoginScreenVisible && !string.IsNullOrWhiteSpace(Current.BrowserSessionId);

    public bool HasAnyReusableBrowserSession()
        => Current is { BrowserSessionActive: true } && !string.IsNullOrWhiteSpace(Current.BrowserSessionId);

    public string GetPreferredBrowserSessionId()
        => Current?.BrowserSessionId ?? string.Empty;

    public string BuildSessionHint()
    {
        if (Current is null) return "No active AUT session is registered yet.";

        var desktopHint = Current.ProcessId > 0
            ? $"Desktop AUT: pid={Current.ProcessId}, executable={Current.ExecutablePath}, mainWindow='{Current.MainWindowTitle}', mainHandle={Current.MainWindowHandle}, hasModal={Current.HasModalDialog}, modalTitle='{Current.ModalWindowTitle}', modalHandle={Current.ModalWindowHandle}."
            : "Desktop AUT: none.";

        var browserHint = Current.BrowserSessionActive
            ? $" Browser AUT: sessionId={Current.BrowserSessionId}, authLikely={Current.BrowserAuthLikely}, loginScreenVisible={Current.BrowserLoginScreenVisible}, title='{Current.BrowserTitle}', url='{Current.BrowserUrl}', visibleTextSample='{Trim(Current.BrowserVisibleTextSample, 240)}'."
            : " Browser AUT: none.";

        return desktopHint + browserHint;
    }

    private bool TryRegisterDesktopSession(string executablePath, JsonElement root)
    {
        var payload = root;
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("Scan", out var scan))
        {
            payload = scan;
        }

        int pid = payload.TryGetProperty("ProcessId", out var processId) && processId.TryGetInt32(out var i) ? i : 0;
        if (pid <= 0)
        {
            return false;
        }

        var current = EnsureCurrent();
        current.ExecutablePath = executablePath;
        current.ProcessId = pid;
        current.MainWindowTitle = payload.TryGetProperty("MainWindowTitle", out var mainWindowTitle) ? mainWindowTitle.GetString() ?? string.Empty : string.Empty;
        current.MainWindowHandle = payload.TryGetProperty("MainWindow", out var mainWindow) && mainWindow.TryGetProperty("Handle", out var mainHandle) ? mainHandle.GetString() ?? string.Empty : string.Empty;

        var hasModal = false;
        var modalTitle = string.Empty;
        var modalHandle = string.Empty;
        if (payload.TryGetProperty("TopLevelWindows", out var windows) && windows.ValueKind == JsonValueKind.Array)
        {
            foreach (var win in windows.EnumerateArray())
            {
                var className = win.TryGetProperty("ClassName", out var cn) ? cn.GetString() ?? string.Empty : string.Empty;
                if (!string.Equals(className, "#32770", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                hasModal = true;
                modalTitle = win.TryGetProperty("Title", out var wt) ? wt.GetString() ?? string.Empty : string.Empty;
                modalHandle = win.TryGetProperty("Handle", out var wh) ? wh.GetString() ?? string.Empty : string.Empty;
                break;
            }
        }

        current.CurrentTopWindowTitle = hasModal ? modalTitle : current.MainWindowTitle;
        current.CurrentTopWindowHandle = hasModal ? modalHandle : current.MainWindowHandle;
        current.HasModalDialog = hasModal;
        current.ModalWindowTitle = modalTitle;
        current.ModalWindowHandle = modalHandle;
        current.LastSeenUtc = DateTimeOffset.UtcNow;
        return true;
    }

    private bool TryRegisterBrowserSession(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        string sessionId = string.Empty;
        if (root.TryGetProperty("SessionId", out var sid) && sid.ValueKind == JsonValueKind.String)
        {
            sessionId = sid.GetString() ?? string.Empty;
        }

        JsonElement pageState = default;
        JsonElement sessionInfo = default;
        var hasPageState = root.TryGetProperty("PageState", out pageState) && pageState.ValueKind == JsonValueKind.Object;
        var hasSessionInfo = root.TryGetProperty("SessionInfo", out sessionInfo) && sessionInfo.ValueKind == JsonValueKind.Object;

        if (string.IsNullOrWhiteSpace(sessionId) && !hasPageState && !hasSessionInfo)
        {
            return false;
        }

        var current = EnsureCurrent();
        current.BrowserSessionActive = true;
        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            current.BrowserSessionId = sessionId;
        }

        if (hasPageState)
        {
            current.BrowserUrl = TryReadString(pageState, "Url");
            current.BrowserTitle = TryReadString(pageState, "Title");
            var sample = TryReadString(pageState, "VisibleText");
            if (!string.IsNullOrWhiteSpace(sample))
            {
                current.BrowserVisibleTextSample = sample;
            }
        }

        if (hasSessionInfo)
        {
            current.BrowserUrl = TryReadString(sessionInfo, "url").Or(current.BrowserUrl);
            current.BrowserTitle = TryReadString(sessionInfo, "title").Or(current.BrowserTitle);
            current.BrowserAuthLikely = TryReadBool(sessionInfo, "authLikely", current.BrowserAuthLikely);
            current.BrowserLoginScreenVisible = TryReadBool(sessionInfo, "hasPasswordField", current.BrowserLoginScreenVisible);
            current.BrowserVisibleTextSample = TryReadString(sessionInfo, "visibleTextSample").Or(current.BrowserVisibleTextSample);
        }
        else if (hasPageState)
        {
            var sample = current.BrowserVisibleTextSample ?? string.Empty;
            current.BrowserLoginScreenVisible = LooksLikeLoginScreen(sample);
            current.BrowserAuthLikely = LooksLikeAuthenticatedScreen(sample) || (!current.BrowserLoginScreenVisible && !string.IsNullOrWhiteSpace(current.BrowserUrl));
        }

        if (root.TryGetProperty("Search", out var search) && search.ValueKind == JsonValueKind.Object && !string.IsNullOrWhiteSpace(current.BrowserSessionId))
        {
            current.BrowserSessionActive = true;
        }

        current.LastSeenUtc = DateTimeOffset.UtcNow;
        return true;
    }

    private static bool LooksLikeLoginScreen(string text)
    {
        var sample = text ?? string.Empty;
        return sample.Contains("Autoryzacja", StringComparison.OrdinalIgnoreCase)
            || sample.Contains("ZALOGUJ", StringComparison.OrdinalIgnoreCase)
            || sample.Contains("Login", StringComparison.OrdinalIgnoreCase)
            || sample.Contains("Hasło", StringComparison.OrdinalIgnoreCase)
            || sample.Contains("Password", StringComparison.OrdinalIgnoreCase);
    }

    private static bool LooksLikeAuthenticatedScreen(string text)
    {
        var sample = text ?? string.Empty;
        return sample.Contains("Pomyślnie zalogowano", StringComparison.OrdinalIgnoreCase)
            || sample.Contains("Ekran główny", StringComparison.OrdinalIgnoreCase)
            || sample.Contains("Zadania magazynowe", StringComparison.OrdinalIgnoreCase)
            || sample.Contains("WMS", StringComparison.OrdinalIgnoreCase);
    }

    private AutSessionDto EnsureCurrent()
    {
        Current ??= new AutSessionDto();
        return Current;
    }

    private static string TryReadString(JsonElement element, string propertyName)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(propertyName, out var value))
        {
            return value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : value.ToString();
        }

        return string.Empty;
    }

    private static bool TryReadBool(JsonElement element, string propertyName, bool defaultValue)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(propertyName, out var value))
        {
            if (value.ValueKind == JsonValueKind.True) return true;
            if (value.ValueKind == JsonValueKind.False) return false;
            if (value.ValueKind == JsonValueKind.String && bool.TryParse(value.GetString(), out var parsed)) return parsed;
        }

        return defaultValue;
    }

    private static string Trim(string value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        return value.Length <= maxLength ? value : value[..maxLength];
    }
}

internal static class SessionStringExtensions
{
    public static string Or(this string value, string fallback)
        => string.IsNullOrWhiteSpace(value) ? fallback : value;
}
