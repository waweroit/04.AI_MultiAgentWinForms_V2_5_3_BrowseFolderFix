using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace MultiAgentOllamaWinForms.Forms;

public sealed class BrowserAutomationHostForm : Form
{
    private readonly ToolStrip _toolStrip = new() { GripStyle = ToolStripGripStyle.Hidden, Dock = DockStyle.Top };
    private readonly ToolStripButton _backButton = new() { Text = "<-" };
    private readonly ToolStripButton _forwardButton = new() { Text = "->" };
    private readonly ToolStripButton _refreshButton = new() { Text = "Reload" };
    private readonly ToolStripTextBox _addressBox = new() { AutoSize = false, Width = 700 };
    private readonly ToolStripButton _goButton = new() { Text = "Go" };

    public WebView2 Browser { get; } = new() { Dock = DockStyle.Fill };
    public string SessionId { get; }
    public bool AllowInsecureCertificates { get; }

    public BrowserAutomationHostForm(string sessionId, bool allowInsecureCertificates)
    {
        SessionId = sessionId;
        AllowInsecureCertificates = allowInsecureCertificates;

        Text = $"Agent Browser - {sessionId}";
        Width = 1400;
        Height = 1000;
        StartPosition = FormStartPosition.CenterScreen;

        _toolStrip.Items.Add(_backButton);
        _toolStrip.Items.Add(_forwardButton);
        _toolStrip.Items.Add(_refreshButton);
        _toolStrip.Items.Add(new ToolStripSeparator());
        _toolStrip.Items.Add(_addressBox);
        _toolStrip.Items.Add(_goButton);

        Controls.Add(Browser);
        Controls.Add(_toolStrip);

        _backButton.Click += async (_, _) => { if (Browser.CoreWebView2 is not null && Browser.CoreWebView2.CanGoBack) Browser.CoreWebView2.GoBack(); await Task.CompletedTask; };
        _forwardButton.Click += async (_, _) => { if (Browser.CoreWebView2 is not null && Browser.CoreWebView2.CanGoForward) Browser.CoreWebView2.GoForward(); await Task.CompletedTask; };
        _refreshButton.Click += async (_, _) => { Browser.CoreWebView2?.Reload(); await Task.CompletedTask; };
        _goButton.Click += async (_, _) => await NavigateAsync(_addressBox.Text);
        _addressBox.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await NavigateAsync(_addressBox.Text);
            }
        };
    }

    public async Task InitializeAsync(string initialUrl, string userDataFolder)
    {
        Directory.CreateDirectory(userDataFolder);
        var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: userDataFolder);
        await Browser.EnsureCoreWebView2Async(environment);

        Browser.CoreWebView2.Settings.IsStatusBarEnabled = false;
        Browser.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
        Browser.CoreWebView2.Settings.AreDevToolsEnabled = true;
        Browser.CoreWebView2.Settings.IsZoomControlEnabled = true;
        Browser.CoreWebView2.Settings.IsWebMessageEnabled = true;
        Browser.CoreWebView2.Settings.AreHostObjectsAllowed = false;
        Browser.CoreWebView2.Settings.IsBuiltInErrorPageEnabled = true;
        Browser.CoreWebView2.Settings.IsSwipeNavigationEnabled = true;

        if (AllowInsecureCertificates)
        {
            Browser.CoreWebView2.ServerCertificateErrorDetected += (_, args) =>
            {
                args.Action = CoreWebView2ServerCertificateErrorAction.AlwaysAllow;
            };
        }

        Browser.CoreWebView2.NavigationCompleted += (_, _) => SyncToolbarState();
        Browser.CoreWebView2.SourceChanged += (_, _) => SyncToolbarState();
        Browser.CoreWebView2.DocumentTitleChanged += (_, _) => SyncToolbarState();

        if (!string.IsNullOrWhiteSpace(initialUrl))
        {
            await NavigateAsync(initialUrl);
        }
    }

    public async Task NavigateAsync(string url)
    {
        var normalized = NormalizeUrl(url);
        Browser.CoreWebView2.Navigate(normalized);
        _addressBox.Text = normalized;
        await Task.CompletedTask;
    }

    public async Task WaitForReadyAsync(int timeoutMs)
    {
        var started = DateTime.UtcNow;
        while (Browser.CoreWebView2 is null)
        {
            if ((DateTime.UtcNow - started).TotalMilliseconds > timeoutMs) return;
            await Task.Delay(50);
        }

        while ((DateTime.UtcNow - started).TotalMilliseconds <= timeoutMs)
        {
            try
            {
                var ready = await Browser.CoreWebView2.ExecuteScriptAsync("document.readyState");
                if (ready.Contains("complete", StringComparison.OrdinalIgnoreCase) || ready.Contains("interactive", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }
            catch
            {
            }

            await Task.Delay(150);
        }
    }

    public async Task<string> CapturePreviewAsync(string screenshotPath)
    {
        var normalizedPath = screenshotPath;
        if (string.IsNullOrWhiteSpace(normalizedPath))
        {
            normalizedPath = Path.Combine(AppContext.BaseDirectory, $"browser_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");
        }
        else if (!Path.IsPathRooted(normalizedPath))
        {
            normalizedPath = Path.GetFullPath(normalizedPath, AppContext.BaseDirectory);
        }

        if (!Path.HasExtension(normalizedPath))
        {
            normalizedPath += ".png";
        }

        var directory = Path.GetDirectoryName(normalizedPath);
        if (string.IsNullOrWhiteSpace(directory))
        {
            directory = AppContext.BaseDirectory;
            normalizedPath = Path.Combine(directory, Path.GetFileName(normalizedPath));
        }

        Directory.CreateDirectory(directory);
        await using var stream = File.Create(normalizedPath);
        await Browser.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
        return normalizedPath;
    }

    public void SyncToolbarState()
    {
        if (Browser.CoreWebView2 is null) return;
        _addressBox.Text = Browser.Source?.ToString() ?? string.Empty;
        _backButton.Enabled = Browser.CoreWebView2.CanGoBack;
        _forwardButton.Enabled = Browser.CoreWebView2.CanGoForward;
        Text = $"Agent Browser - {SessionId} - {Browser.CoreWebView2.DocumentTitle}";
    }

    private static string NormalizeUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "about:blank";
        if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("file://", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
        {
            return url;
        }

        return "https://" + url;
    }

    public static JsonElement ParseScriptResult(string json)
    {
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "null" : json);
        return doc.RootElement.Clone();
    }
}
