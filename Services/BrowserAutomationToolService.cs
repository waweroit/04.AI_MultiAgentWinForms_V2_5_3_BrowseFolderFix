using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MultiAgentOllamaWinForms.Forms;
using MultiAgentOllamaWinForms.Models;

namespace MultiAgentOllamaWinForms.Services;

public sealed class BrowserAutomationToolService : IBrowserAutomationToolService
{
    private readonly SynchronizationContext _uiContext;
    private readonly Dictionary<string, BrowserAutomationHostForm> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };
    private readonly string _browserSessionRoot;
    private string _lastActiveSessionId = string.Empty;

    public BrowserAutomationToolService(string workspaceRoot)
    {
        _uiContext = SynchronizationContext.Current ?? throw new InvalidOperationException("BrowserAutomationToolService must be created on the WinForms UI thread.");
        _browserSessionRoot = Path.Combine(Path.GetFullPath(string.IsNullOrWhiteSpace(workspaceRoot) ? AppContext.BaseDirectory : workspaceRoot), "AgentBrowserSessions");
        Directory.CreateDirectory(_browserSessionRoot);
    }

    public async Task<ToolCallResultDto> ExecuteAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            return request.ToolName switch
            {
                "OpenBrowserSession" => await OpenBrowserSessionAsync(request, cancellationToken),
                "NavigateBrowser" => await NavigateBrowserAsync(request, cancellationToken),
                "GetBrowserPageState" => await GetBrowserPageStateAsync(request, cancellationToken),
                "GetBrowserSessionInfo" => await GetBrowserSessionInfoAsync(request, cancellationToken),
                "BrowserFindElements" => await BrowserFindElementsAsync(request, cancellationToken),
                "BrowserReadElement" => await BrowserReadElementAsync(request, cancellationToken),
                "BrowserExtractLinks" => await BrowserExtractLinksAsync(request, cancellationToken),
                "BrowserClickElement" => await BrowserClickElementAsync(request, cancellationToken),
                "BrowserClickAtCoordinates" => await BrowserClickAtCoordinatesAsync(request, cancellationToken),
                "BrowserHoverElement" => await BrowserHoverElementAsync(request, cancellationToken),
                "BrowserExecuteScript" => await BrowserExecuteScriptAsync(request, cancellationToken),
                "BrowserSetElementValue" => await BrowserSetElementValueAsync(request, cancellationToken),
                "BrowserSelectOption" => await BrowserSelectOptionAsync(request, cancellationToken),
                "BrowserWaitForPageState" => await BrowserWaitForPageStateAsync(request, cancellationToken),
                "BrowserLogin" => await BrowserLoginAsync(request, cancellationToken),
                "BrowserSendKeys" => await BrowserSendKeysAsync(request, cancellationToken),
                "BrowserScroll" => await BrowserScrollAsync(request, cancellationToken),
                "BrowserNavigateHistory" => await BrowserNavigateHistoryAsync(request, cancellationToken),
                "BrowserAnalyzeDom" => await BrowserAnalyzeDomAsync(request, cancellationToken),
                "CloseBrowserSession" => await CloseBrowserSessionAsync(request, cancellationToken),
                _ => new ToolCallResultDto { Success = false, ToolName = request.ToolName, Result = "Unknown browser automation tool." }
            };
        }
        catch (Exception ex)
        {
            return new ToolCallResultDto { Success = false, ToolName = request.ToolName, Result = ex.Message };
        }
    }

    private async Task<ToolCallResultDto> OpenBrowserSessionAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var url = GetRequired(request, "url");
        var sessionId = request.Arguments.TryGetValue("sessionId", out var explicitId) && !string.IsNullOrWhiteSpace(explicitId)
            ? explicitId.Trim()
            : $"browser-{DateTime.UtcNow:yyyyMMddHHmmssfff}";
        var allowInsecureCertificates = ParseBool(request.Arguments.TryGetValue("allowInsecureCertificates", out var aic) ? aic : null, true);
        var width = ParseInt(request.Arguments.TryGetValue("width", out var rw) ? rw : null, 1400);
        var height = ParseInt(request.Arguments.TryGetValue("height", out var rh) ? rh : null, 1000);
        var waitForReadyMs = ParseInt(request.Arguments.TryGetValue("waitForReadyMs", out var wr) ? wr : null, 5000);
        var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, true);
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;

        var reusedExistingSession = false;
        var form = await InvokeOnUiAsync(async () =>
        {
            if (_sessions.TryGetValue(sessionId, out var existing) && !existing.IsDisposed)
            {
                reusedExistingSession = true;
                existing.BringToFront();
                existing.Focus();
                return existing;
            }

            var created = new BrowserAutomationHostForm(sessionId, allowInsecureCertificates)
            {
                Width = width,
                Height = height
            };
            created.Show();
            await created.InitializeAsync(url, Path.Combine(_browserSessionRoot, sessionId));
            _sessions[sessionId] = created;
            return created;
        });

        await InvokeOnUiAsync(async () =>
        {
            await form.WaitForReadyAsync(waitForReadyMs);
            form.SyncToolbarState();
        });

        _lastActiveSessionId = sessionId;

        string? finalScreenshotPath = null;
        if (captureScreenshot)
        {
            finalScreenshotPath = await CaptureAsync(form, screenshotPath, sessionId, cancellationToken);
        }

        var pageState = await BuildPageStateAsync(form, includeHtml: false, includeVisibleText: true, maxHtmlLength: 0, maxTextLength: 3000, selector: null, captureScreenshot: false, screenshotPath: null, cancellationToken);

        return new ToolCallResultDto
        {
            Success = true,
            ToolName = request.ToolName,
            Result = JsonSerializer.Serialize(new
            {
                SessionId = sessionId,
                Url = pageState.Url,
                Title = pageState.Title,
                DocumentReadyState = pageState.DocumentReadyState,
                AllowInsecureCertificates = allowInsecureCertificates,
                ScreenshotPath = finalScreenshotPath ?? string.Empty,
                ReusedExistingSession = reusedExistingSession,
                PageState = pageState,
                Notes = "Browser session opened in a dedicated WinForms WebView2 host. HTTP and HTTPS are supported; certificate errors can be auto-accepted when allowInsecureCertificates=true."
            }, _jsonOptions)
        };
    }

    private async Task<ToolCallResultDto> NavigateBrowserAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var session = await RequireSessionAsync(request, cancellationToken);
        var url = GetRequired(request, "url");
        var waitForReadyMs = ParseInt(request.Arguments.TryGetValue("waitForReadyMs", out var wr) ? wr : null, 5000);
        var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, true);
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;

        await InvokeOnUiAsync(async () =>
        {
            await session.NavigateAsync(url);
            await session.WaitForReadyAsync(waitForReadyMs);
            session.SyncToolbarState();
        });

        string? finalScreenshotPath = null;
        if (captureScreenshot)
        {
            finalScreenshotPath = await CaptureAsync(session, screenshotPath, session.SessionId, cancellationToken);
        }

        var pageState = await BuildPageStateAsync(session, includeHtml: false, includeVisibleText: true, maxHtmlLength: 0, maxTextLength: 3000, selector: null, captureScreenshot: false, screenshotPath: null, cancellationToken);

        return new ToolCallResultDto
        {
            Success = true,
            ToolName = request.ToolName,
            Result = JsonSerializer.Serialize(new
            {
                SessionId = session.SessionId,
                Navigated = true,
                Url = pageState.Url,
                Title = pageState.Title,
                ScreenshotPath = finalScreenshotPath ?? string.Empty,
                PageState = pageState
            }, _jsonOptions)
        };
    }

    private async Task<ToolCallResultDto> GetBrowserPageStateAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var session = await RequireSessionAsync(request, cancellationToken);
        var includeHtml = ParseBool(request.Arguments.TryGetValue("includeHtml", out var ih) ? ih : null, false);
        var includeVisibleText = ParseBool(request.Arguments.TryGetValue("includeVisibleText", out var ivt) ? ivt : null, true);
        var maxHtmlLength = ParseInt(request.Arguments.TryGetValue("maxHtmlLength", out var mhl) ? mhl : null, 15000);
        var maxTextLength = ParseInt(request.Arguments.TryGetValue("maxTextLength", out var mtl) ? mtl : null, 5000);
        var selector = request.Arguments.TryGetValue("selector", out var rs) ? rs : null;
        var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, true);
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;

        var pageState = await BuildPageStateAsync(session, includeHtml, includeVisibleText, maxHtmlLength, maxTextLength, selector, captureScreenshot, screenshotPath, cancellationToken);
        return new ToolCallResultDto { Success = true, ToolName = request.ToolName, Result = JsonSerializer.Serialize(pageState, _jsonOptions) };
    }


    private async Task<ToolCallResultDto> GetBrowserSessionInfoAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var session = await RequireSessionAsync(request, cancellationToken);
        var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, true);
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;

        var info = await ExecuteScriptAsJsonAsync(session, """
(() => {
  const safeText = input => (input || '').replace(/\s+/g, ' ').trim();
  const isVisible = element => !!element && !!(element.offsetWidth || element.offsetHeight || element.getClientRects().length);
  const visible = nodes => Array.from(nodes).filter(isVisible);
  const loginInputs = visible(document.querySelectorAll('input[type="password"]'));
  const loginButtons = visible(document.querySelectorAll('button, input[type="submit"], [role="button"]')).map(e => safeText(e.innerText || e.value || e.textContent).toLowerCase());
  const authText = safeText(document.body ? (document.body.innerText || document.body.textContent) : '');
  const hasPasswordField = loginInputs.length > 0;
  const authLikely = !hasPasswordField && !/zaloguj|login|sign in|hasło|password/i.test(authText.slice(0, 2000));

  const majorButtons = visible(document.querySelectorAll('button, input[type="button"], input[type="submit"], [role="button"]'))
    .slice(0, 30)
    .map(e => ({ text: safeText(e.innerText || e.value || e.textContent).slice(0, 120), id: e.id || '', name: e.name || '' }));

  const headings = visible(document.querySelectorAll('h1,h2,h3,[role="heading"],label,.mud-input-label,.mud-typography'))
    .slice(0, 40)
    .map(e => safeText(e.innerText || e.textContent).slice(0, 120))
    .filter(Boolean);

  return {
    url: location.href,
    title: document.title,
    readyState: document.readyState,
    hasPasswordField,
    loginButtons,
    authLikely,
    visibleTextSample: authText.slice(0, 2500),
    majorButtons,
    headings,
    activeElement: document.activeElement ? { tag: document.activeElement.tagName, id: document.activeElement.id || '', name: document.activeElement.name || '', type: document.activeElement.type || '' } : null
  };
})();
""");

        var pageState = await BuildPageStateAsync(session, includeHtml: false, includeVisibleText: true, maxHtmlLength: 0, maxTextLength: 2500, selector: null, captureScreenshot, screenshotPath, cancellationToken);
        return new ToolCallResultDto
        {
            Success = true,
            ToolName = request.ToolName,
            Result = JsonSerializer.Serialize(new { SessionId = session.SessionId, SessionInfo = info, PageState = pageState }, _jsonOptions)
        };
    }

    private async Task<ToolCallResultDto> BrowserFindElementsAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var session = await RequireSessionAsync(request, cancellationToken);
        var query = GetRequired(request, "query");
        var maxResults = ParseInt(request.Arguments.TryGetValue("maxResults", out var mr) ? mr : null, 12);
        var script = $$"""
(() => {
  const query = {{ToJsString(query)}}.toLowerCase();
  const maxResults = {{maxResults}};
  const safeText = input => (input || '').replace(/\s+/g, ' ').trim();
  const isVisible = element => !!element && !!(element.offsetWidth || element.offsetHeight || element.getClientRects().length);
  const cssPath = element => {
    if (!element) return '';
    if (element.id) return `#${element.id}`;
    if (element.name) return `${element.tagName.toLowerCase()}[name=\"${element.name}\"]`;
    const cls = safeText(element.className).split(' ').filter(Boolean).slice(0,2).join('.');
    return cls ? `${element.tagName.toLowerCase()}.${cls}` : element.tagName.toLowerCase();
  };
  const score = (label) => {
    const t = safeText(label).toLowerCase();
    if (!t) return 0;
    if (t === query) return 100;
    if (t.includes(query)) return 80;
    const parts = query.split(/\s+/).filter(Boolean);
    let s = 0;
    for (const p of parts) if (t.includes(p)) s += 15;
    return s;
  };
  const candidates = [];
  const push = (element, role, label) => {
    if (!element || !isVisible(element)) return;
    const sc = score(label);
    if (sc <= 0) return;
    candidates.push({ score: sc, role, selector: cssPath(element), tag: element.tagName, text: safeText(label).slice(0, 160), id: element.id || '', name: element.name || '', type: element.type || '' });
  };
  document.querySelectorAll('button, input, textarea, select, a, [role=button], [role=option], [role=combobox], [role=textbox], label, td, th').forEach(e => {
    const label = [e.innerText, e.textContent, e.value, e.placeholder, e.getAttribute('aria-label'), e.name, e.id].filter(Boolean).join(' | ');
    push(e, (e.getAttribute('role') || e.tagName || '').toLowerCase(), label);
  });
  const unique = [];
  const seen = new Set();
  candidates.sort((a,b)=>b.score-a.score);
  for (const c of candidates) {
    const key = `${c.selector}|${c.text}`;
    if (seen.has(key)) continue;
    seen.add(key);
    unique.push(c);
    if (unique.length >= maxResults) break;
  }
  return { query, matches: unique };
})();
""";
        var result = await ExecuteScriptAsJsonAsync(session, script);
        return new ToolCallResultDto { Success = true, ToolName = request.ToolName, Result = JsonSerializer.Serialize(new { SessionId = session.SessionId, Search = result }, _jsonOptions) };
    }

    private async Task<ToolCallResultDto> BrowserReadElementAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var session = await RequireSessionAsync(request, cancellationToken);
        var selector = GetRequired(request, "selector");
        var index = ParseInt(request.Arguments.TryGetValue("index", out var idxValue) ? idxValue : null, 0);
        var includeHtml = ParseBool(request.Arguments.TryGetValue("includeHtml", out var ih) ? ih : null, false);
        var includeAttributes = ParseBool(request.Arguments.TryGetValue("includeAttributes", out var ia) ? ia : null, true);
        var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, true);
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;

        var details = await ExecuteScriptAsJsonAsync(session, $$"""
(() => {
  const selector = {{ToJsString(selector)}};
  const index = {{index}};
  const includeHtml = {{includeHtml.ToString().ToLowerInvariant()}};
  const includeAttributes = {{includeAttributes.ToString().ToLowerInvariant()}};
  const safeText = input => (input || '').replace(/\s+/g, ' ').trim();
  const nodes = Array.from(document.querySelectorAll(selector));
  const el = nodes[index];
  if (!el) {
    return { found: false, selector, index, count: nodes.length, url: location.href, title: document.title, readyState: document.readyState };
  }

  const rect = el.getBoundingClientRect();
  const attrs = includeAttributes
    ? Object.fromEntries(Array.from(el.attributes || []).slice(0, 50).map(a => [a.name, a.value]))
    : {};

  return {
    found: true,
    selector,
    index,
    count: nodes.length,
    tag: el.tagName,
    id: el.id || '',
    name: el.getAttribute('name') || '',
    type: el.getAttribute('type') || '',
    role: el.getAttribute('role') || '',
    className: el.className || '',
    text: safeText(el.innerText || el.textContent || el.value || '').slice(0, 3000),
    value: 'value' in el ? String(el.value || '').slice(0, 1000) : '',
    href: 'href' in el ? String(el.href || '') : '',
    placeholder: el.getAttribute('placeholder') || '',
    disabled: !!el.disabled,
    checked: !!el.checked,
    visible: !!(rect.width || rect.height),
    rect: { x: rect.x, y: rect.y, width: rect.width, height: rect.height },
    attributes: attrs,
    html: includeHtml ? (el.outerHTML || '').slice(0, 12000) : '',
    url: location.href,
    title: document.title,
    readyState: document.readyState
  };
})();
""");

        string? finalScreenshotPath = null;
        if (captureScreenshot)
        {
            finalScreenshotPath = await CaptureAsync(session, screenshotPath, session.SessionId, cancellationToken);
        }

        return new ToolCallResultDto { Success = true, ToolName = request.ToolName, Result = JsonSerializer.Serialize(new { SessionId = session.SessionId, Element = details, ScreenshotPath = finalScreenshotPath ?? string.Empty }, _jsonOptions) };
    }

    private async Task<ToolCallResultDto> BrowserExtractLinksAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var session = await RequireSessionAsync(request, cancellationToken);
        var selector = request.Arguments.TryGetValue("selector", out var selectorValue) && !string.IsNullOrWhiteSpace(selectorValue) ? selectorValue : "a[href]";
        var textContains = request.Arguments.TryGetValue("textContains", out var tc) ? tc : string.Empty;
        var hrefContains = request.Arguments.TryGetValue("hrefContains", out var hc) ? hc : string.Empty;
        var maxResults = ParseInt(request.Arguments.TryGetValue("maxResults", out var mr) ? mr : null, 25);
        var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, true);
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;

        var links = await ExecuteScriptAsJsonAsync(session, $$"""
(() => {
  const selector = {{ToJsString(selector)}};
  const textContains = {{ToJsString(textContains)}}.toLowerCase();
  const hrefContains = {{ToJsString(hrefContains)}}.toLowerCase();
  const maxResults = {{maxResults}};
  const safeText = input => (input || '').replace(/\s+/g, ' ').trim();
  const items = Array.from(document.querySelectorAll(selector))
    .filter(el => !textContains || safeText(el.innerText || el.textContent || '').toLowerCase().includes(textContains))
    .filter(el => !hrefContains || String(el.href || '').toLowerCase().includes(hrefContains))
    .slice(0, maxResults)
    .map((el, idx) => ({
      index: idx,
      tag: el.tagName,
      text: safeText(el.innerText || el.textContent || '').slice(0, 500),
      href: String(el.href || ''),
      id: el.id || '',
      className: el.className || '',
      target: el.getAttribute('target') || ''
    }));
  return { selector, textContains, hrefContains, count: items.length, items, url: location.href, title: document.title, readyState: document.readyState };
})();
""");

        string? finalScreenshotPath = null;
        if (captureScreenshot)
        {
            finalScreenshotPath = await CaptureAsync(session, screenshotPath, session.SessionId, cancellationToken);
        }

        return new ToolCallResultDto { Success = true, ToolName = request.ToolName, Result = JsonSerializer.Serialize(new { SessionId = session.SessionId, Links = links, ScreenshotPath = finalScreenshotPath ?? string.Empty }, _jsonOptions) };
    }

    private async Task<ToolCallResultDto> BrowserSelectOptionAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var session = await RequireSessionAsync(request, cancellationToken);
        var selector = GetRequired(request, "selector");
        var value = request.Arguments.TryGetValue("value", out var valueArg) ? valueArg : string.Empty;
        var textContains = request.Arguments.TryGetValue("textContains", out var textArg) ? textArg : string.Empty;
        var index = request.Arguments.TryGetValue("index", out var indexArg) ? indexArg : string.Empty;
        var waitAfterActionMs = ParseInt(request.Arguments.TryGetValue("waitAfterActionMs", out var wa) ? wa : null, 600);
        var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, true);
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;

        var scriptResult = await ExecuteScriptAsJsonAsync(session, $$"""
(() => {
  const selector = {{ToJsString(selector)}};
  const value = {{ToJsString(value)}};
  const textContains = {{ToJsString(textContains)}}.toLowerCase();
  const indexRaw = {{ToJsString(index)}};
  const select = document.querySelector(selector);
  if (!select) return { success: false, reason: 'Select not found.', selector };
  if (!('options' in select)) return { success: false, reason: 'Element is not a select.', selector, tag: select.tagName };

  const options = Array.from(select.options || []);
  let chosen = null;
  if (value) {
    chosen = options.find(o => String(o.value || '') === value) || null;
  }
  if (!chosen && textContains) {
    chosen = options.find(o => String(o.text || '').toLowerCase().includes(textContains)) || null;
  }
  if (!chosen && indexRaw !== '' && !Number.isNaN(Number(indexRaw))) {
    chosen = options[Number(indexRaw)] || null;
  }
  if (!chosen) {
    return { success: false, reason: 'No matching option found.', selector, value, textContains, index: indexRaw, available: options.slice(0, 50).map((o, i) => ({ index: i, value: String(o.value || ''), text: String(o.text || '') })) };
  }

  select.value = chosen.value;
  chosen.selected = true;
  select.dispatchEvent(new Event('input', { bubbles: true }));
  select.dispatchEvent(new Event('change', { bubbles: true }));
  return {
    success: true,
    selector,
    selected: { value: String(chosen.value || ''), text: String(chosen.text || ''), index: options.indexOf(chosen) },
    optionsCount: options.length
  };
})();
""");

        if (waitAfterActionMs > 0)
        {
            await Task.Delay(waitAfterActionMs, cancellationToken);
        }

        var pageState = await BuildPageStateAsync(session, includeHtml: false, includeVisibleText: true, maxHtmlLength: 0, maxTextLength: 3000, selector: null, captureScreenshot, screenshotPath, cancellationToken);
        return new ToolCallResultDto { Success = !TryReadBool(scriptResult, "success", defaultValue: false) ? false : true, ToolName = request.ToolName, Result = JsonSerializer.Serialize(new { SessionId = session.SessionId, Action = scriptResult, PageState = pageState }, _jsonOptions) };
    }

    private async Task<ToolCallResultDto> BrowserWaitForPageStateAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var session = await RequireSessionAsync(request, cancellationToken);
        var selector = request.Arguments.TryGetValue("selector", out var selectorValue) ? selectorValue : string.Empty;
        var textContains = request.Arguments.TryGetValue("textContains", out var textValue) ? textValue : string.Empty;
        var urlContains = request.Arguments.TryGetValue("urlContains", out var urlValue) ? urlValue : string.Empty;
        var titleContains = request.Arguments.TryGetValue("titleContains", out var titleValue) ? titleValue : string.Empty;
        var readyState = request.Arguments.TryGetValue("readyState", out var readyValue) ? readyValue : string.Empty;
        var timeoutMs = ParseInt(request.Arguments.TryGetValue("timeoutMs", out var tm) ? tm : null, 6000);
        var pollIntervalMs = ParseInt(request.Arguments.TryGetValue("pollIntervalMs", out var pi) ? pi : null, 250);
        var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, true);
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;

        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        JsonElement lastProbe = default;
        var matched = false;
        while (DateTime.UtcNow <= deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lastProbe = await ExecuteScriptAsJsonAsync(session, $$"""
(() => {
  const selector = {{ToJsString(selector)}};
  const textContains = {{ToJsString(textContains)}}.toLowerCase();
  const urlContains = {{ToJsString(urlContains)}}.toLowerCase();
  const titleContains = {{ToJsString(titleContains)}}.toLowerCase();
  const readyStateExpected = {{ToJsString(readyState)}}.toLowerCase();
  const bodyText = ((document.body && (document.body.innerText || document.body.textContent)) || '').replace(/\s+/g, ' ').trim();
  const selectorMatch = !selector || !!document.querySelector(selector);
  const textMatch = !textContains || bodyText.toLowerCase().includes(textContains);
  const urlMatch = !urlContains || location.href.toLowerCase().includes(urlContains);
  const titleMatch = !titleContains || String(document.title || '').toLowerCase().includes(titleContains);
  const readyMatch = !readyStateExpected || String(document.readyState || '').toLowerCase() === readyStateExpected;
  return {
    selectorMatch, textMatch, urlMatch, titleMatch, readyMatch,
    matched: selectorMatch && textMatch && urlMatch && titleMatch && readyMatch,
    selector, textContains, urlContains, titleContains, readyStateExpected,
    url: location.href, title: document.title, readyState: document.readyState,
    textSample: bodyText.slice(0, 500)
  };
})();
""");
            matched = TryReadBool(lastProbe, "matched", false);
            if (matched) break;
            await Task.Delay(Math.Max(50, pollIntervalMs), cancellationToken);
        }

        var pageState = await BuildPageStateAsync(session, includeHtml: false, includeVisibleText: true, maxHtmlLength: 0, maxTextLength: 3000, selector: null, captureScreenshot, screenshotPath, cancellationToken);
        return new ToolCallResultDto
        {
            Success = matched,
            ToolName = request.ToolName,
            Result = JsonSerializer.Serialize(new { SessionId = session.SessionId, Matched = matched, Probe = lastProbe, PageState = pageState }, _jsonOptions)
        };
    }

    private async Task<ToolCallResultDto> BrowserClickElementAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var session = await RequireSessionAsync(request, cancellationToken);
        var selector = GetRequired(request, "selector");
        var waitAfterActionMs = ParseInt(request.Arguments.TryGetValue("waitAfterActionMs", out var wa) ? wa : null, 600);
        var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, true);
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;

        var scriptResult = await ExecuteScriptAsJsonAsync(session, $$"""
(() => {
  const selector = {{ToJsString(selector)}};
  const element = document.querySelector(selector);
  if (!element) {
    return { success: false, selector, error: 'Element not found' };
  }
  element.scrollIntoView({ behavior: 'instant', block: 'center', inline: 'center' });
  element.focus();
  element.click();
  return {
    success: true,
    selector,
    tagName: element.tagName,
    text: (element.innerText || element.textContent || '').trim().slice(0, 300)
  };
})();
""");

        await InvokeOnUiAsync(async () =>
        {
            await Task.Delay(waitAfterActionMs);
            session.SyncToolbarState();
        });

        var pageState = await BuildPageStateAsync(session, includeHtml: false, includeVisibleText: true, maxHtmlLength: 0, maxTextLength: 3000, selector: null, captureScreenshot, screenshotPath, cancellationToken);
        return new ToolCallResultDto { Success = true, ToolName = request.ToolName, Result = JsonSerializer.Serialize(new { SessionId = session.SessionId, Action = scriptResult, PageState = pageState }, _jsonOptions) };
    }

    private async Task<ToolCallResultDto> BrowserClickAtCoordinatesAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var session = await RequireSessionAsync(request, cancellationToken);
        var x = ParseDouble(request.Arguments.TryGetValue("x", out var rx) ? rx : null, double.NaN);
        var y = ParseDouble(request.Arguments.TryGetValue("y", out var ry) ? ry : null, double.NaN);
        var xRatio = ParseDouble(request.Arguments.TryGetValue("xRatio", out var rrx) ? rrx : null, double.NaN);
        var yRatio = ParseDouble(request.Arguments.TryGetValue("yRatio", out var rry) ? rry : null, double.NaN);
        var waitAfterActionMs = ParseInt(request.Arguments.TryGetValue("waitAfterActionMs", out var wa) ? wa : null, 600);
        var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, true);
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;

        if (double.IsNaN(x) || double.IsNaN(y))
        {
            if (double.IsNaN(xRatio) || double.IsNaN(yRatio))
            {
                throw new InvalidOperationException("BrowserClickAtCoordinates requires x/y or xRatio/yRatio.");
            }

            var viewport = await ExecuteScriptAsJsonAsync(session, "(() => ({ width: window.innerWidth, height: window.innerHeight }))();");
            var width = TryReadDouble(viewport, "width", 0d);
            var height = TryReadDouble(viewport, "height", 0d);
            x = Math.Round(width * xRatio);
            y = Math.Round(height * yRatio);
        }

        var scriptResult = await ExecuteScriptAsJsonAsync(session, $$"""
(() => {
  const x = {{x.ToString(System.Globalization.CultureInfo.InvariantCulture)}};
  const y = {{y.ToString(System.Globalization.CultureInfo.InvariantCulture)}};
  const el = document.elementFromPoint(x, y);
  if (!el) {
    return { success: false, x, y, error: 'No element at coordinates' };
  }

  const fire = (target, type) => target.dispatchEvent(new MouseEvent(type, {
    bubbles: true,
    cancelable: true,
    clientX: x,
    clientY: y,
    view: window
  }));

  el.scrollIntoView({ behavior: 'instant', block: 'center', inline: 'center' });
  fire(el, 'mousemove');
  fire(el, 'mouseover');
  fire(el, 'mousedown');
  fire(el, 'mouseup');
  fire(el, 'click');

  return {
    success: true,
    x,
    y,
    tagName: el.tagName,
    id: el.id || '',
    className: el.className || '',
    text: (el.innerText || el.textContent || '').trim().slice(0, 300)
  };
})();
""");

        await InvokeOnUiAsync(async () =>
        {
            await Task.Delay(waitAfterActionMs);
            session.SyncToolbarState();
        });

        var pageState = await BuildPageStateAsync(session, includeHtml: false, includeVisibleText: true, maxHtmlLength: 0, maxTextLength: 3000, selector: null, captureScreenshot, screenshotPath, cancellationToken);
        return new ToolCallResultDto { Success = TryReadBool(scriptResult, "success", false), ToolName = request.ToolName, Result = JsonSerializer.Serialize(new { SessionId = session.SessionId, Action = scriptResult, PageState = pageState }, _jsonOptions) };
    }

    private async Task<ToolCallResultDto> BrowserHoverElementAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var session = await RequireSessionAsync(request, cancellationToken);
        var selector = GetRequired(request, "selector");
        var index = ParseInt(request.Arguments.TryGetValue("index", out var idx) ? idx : null, 0);
        var waitAfterHoverMs = ParseInt(request.Arguments.TryGetValue("waitAfterHoverMs", out var wa) ? wa : null, 500);
        var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, true);
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;

        var scriptResult = await ExecuteScriptAsJsonAsync(session, $$"""
(() => {
  const selector = {{ToJsString(selector)}};
  const index = {{index}};
  const nodes = Array.from(document.querySelectorAll(selector));
  const el = nodes[index];
  if (!el) {
    return { success: false, selector, index, count: nodes.length, error: 'Element not found' };
  }

  el.scrollIntoView({ behavior: 'instant', block: 'center', inline: 'center' });
  const rect = el.getBoundingClientRect();
  const x = rect.left + Math.max(1, rect.width / 2);
  const y = rect.top + Math.max(1, rect.height / 2);
  const fire = (type) => el.dispatchEvent(new MouseEvent(type, { bubbles: true, cancelable: true, clientX: x, clientY: y, view: window }));
  fire('mousemove');
  fire('mouseover');
  fire('mouseenter');

  const tooltipTexts = Array.from(document.querySelectorAll('[role="tooltip"], .mud-tooltip, .tooltip, .dx-tooltip, .dx-overlay-content'))
    .map(t => (t.innerText || t.textContent || '').replace(/\s+/g, ' ').trim())
    .filter(Boolean)
    .slice(0, 10);

  return {
    success: true,
    selector,
    index,
    count: nodes.length,
    tagName: el.tagName,
    text: (el.innerText || el.textContent || '').trim().slice(0, 300),
    rect: { x: rect.x, y: rect.y, width: rect.width, height: rect.height },
    tooltipTexts
  };
})();
""");

        await InvokeOnUiAsync(async () =>
        {
            await Task.Delay(waitAfterHoverMs);
            session.SyncToolbarState();
        });

        var pageState = await BuildPageStateAsync(session, includeHtml: false, includeVisibleText: true, maxHtmlLength: 0, maxTextLength: 3000, selector: null, captureScreenshot, screenshotPath, cancellationToken);
        return new ToolCallResultDto { Success = TryReadBool(scriptResult, "success", false), ToolName = request.ToolName, Result = JsonSerializer.Serialize(new { SessionId = session.SessionId, Action = scriptResult, PageState = pageState }, _jsonOptions) };
    }

    private async Task<ToolCallResultDto> BrowserExecuteScriptAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var session = await RequireSessionAsync(request, cancellationToken);
        var script = GetRequired(request, "script");
        var waitAfterActionMs = ParseInt(request.Arguments.TryGetValue("waitAfterActionMs", out var wa) ? wa : null, 250);
        var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, true);
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;

        var scriptResult = await ExecuteScriptAsJsonAsync(session, script);

        await InvokeOnUiAsync(async () =>
        {
            await Task.Delay(waitAfterActionMs);
            session.SyncToolbarState();
        });

        var pageState = await BuildPageStateAsync(session, includeHtml: false, includeVisibleText: true, maxHtmlLength: 0, maxTextLength: 3000, selector: null, captureScreenshot, screenshotPath, cancellationToken);
        return new ToolCallResultDto { Success = true, ToolName = request.ToolName, Result = JsonSerializer.Serialize(new { SessionId = session.SessionId, Action = scriptResult, PageState = pageState }, _jsonOptions) };
    }

    private async Task<ToolCallResultDto> BrowserSetElementValueAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var session = await RequireSessionAsync(request, cancellationToken);
        var selector = GetRequired(request, "selector");
        var value = GetRequired(request, "value");
        var clearExisting = ParseBool(request.Arguments.TryGetValue("clearExisting", out var ce) ? ce : null, true);
        var submit = ParseBool(request.Arguments.TryGetValue("submit", out var sub) ? sub : null, false);
        var waitAfterActionMs = ParseInt(request.Arguments.TryGetValue("waitAfterActionMs", out var wa) ? wa : null, 600);
        var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, true);
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;

        var scriptResult = await ExecuteScriptAsJsonAsync(session, $$"""
(() => {
  const selector = {{ToJsString(selector)}};
  const value = {{ToJsString(value)}};
  const element = document.querySelector(selector);
  if (!element) {
    return { success: false, selector, error: 'Element not found' };
  }
  element.scrollIntoView({ behavior: 'instant', block: 'center', inline: 'center' });
  element.focus();
  if ('value' in element) {
    if ({{(clearExisting ? "true" : "false")}}) element.value = '';
    element.value = value;
  } else {
    element.textContent = value;
  }
  element.dispatchEvent(new Event('input', { bubbles: true }));
  element.dispatchEvent(new Event('change', { bubbles: true }));
  if ({{(submit ? "true" : "false")}}) {
    const form = element.form;
    if (form) form.requestSubmit ? form.requestSubmit() : form.submit();
  }
  return {
    success: true,
    selector,
    tagName: element.tagName,
    type: element.type || '',
    value: ('value' in element ? element.value : (element.textContent || '')).slice(0, 300)
  };
})();
""");

        await InvokeOnUiAsync(async () =>
        {
            await Task.Delay(waitAfterActionMs);
            session.SyncToolbarState();
        });

        var pageState = await BuildPageStateAsync(session, includeHtml: false, includeVisibleText: true, maxHtmlLength: 0, maxTextLength: 3000, selector: null, captureScreenshot, screenshotPath, cancellationToken);
        return new ToolCallResultDto { Success = true, ToolName = request.ToolName, Result = JsonSerializer.Serialize(new { SessionId = session.SessionId, Action = scriptResult, PageState = pageState }, _jsonOptions) };
    }



    private async Task<ToolCallResultDto> BrowserLoginAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var session = await RequireSessionAsync(request, cancellationToken);
        var username = GetRequired(request, "username");
        var password = GetRequired(request, "password");
        var usernameSelector = request.Arguments.TryGetValue("usernameSelector", out var rus) ? rus : null;
        var passwordSelector = request.Arguments.TryGetValue("passwordSelector", out var rps) ? rps : null;
        var submitSelector = request.Arguments.TryGetValue("submitSelector", out var rss) ? rss : null;
        var formSelector = request.Arguments.TryGetValue("formSelector", out var rfs) ? rfs : null;
        var waitAfterActionMs = ParseInt(request.Arguments.TryGetValue("waitAfterActionMs", out var wa) ? wa : null, 500);
        var waitForReadyMs = ParseInt(request.Arguments.TryGetValue("waitForReadyMs", out var wr) ? wr : null, 5000);
        var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, true);
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;

        var scriptResult = await ExecuteScriptAsJsonAsync(session, $$"""
(() => {
  const usernameValue = {{ToJsString(username)}};
  const passwordValue = {{ToJsString(password)}};
  const explicitUserSelector = {{ToJsString(usernameSelector ?? string.Empty)}};
  const explicitPasswordSelector = {{ToJsString(passwordSelector ?? string.Empty)}};
  const explicitSubmitSelector = {{ToJsString(submitSelector ?? string.Empty)}};
  const explicitFormSelector = {{ToJsString(formSelector ?? string.Empty)}};

  const bySelector = selector => selector ? document.querySelector(selector) : null;
  const safeText = input => (input || '').replace(/\s+/g, ' ').trim();
  const isVisible = element => !!element && !!(element.offsetWidth || element.offsetHeight || element.getClientRects().length);

  const pickFirst = (root, selectors) => {
    for (const selector of selectors) {
      const node = root.querySelector(selector);
      if (node && isVisible(node)) return node;
    }
    return null;
  };

  let form = bySelector(explicitFormSelector);
  if (!form) {
    const passwordCandidate = bySelector(explicitPasswordSelector)
      || pickFirst(document, [
        'input[type="password"]',
        'input[name*="pass" i]',
        'input[id*="pass" i]',
        'input[autocomplete="current-password"]'
      ]);
    form = passwordCandidate?.form || document.forms[0] || document.body;
  }

  const scope = form && typeof form.querySelector === 'function' ? form : document;

  const authText = safeText(document.body ? (document.body.innerText || document.body.textContent) : '');
  if (!pickFirst(scope, ['input[type="password"]', 'input[name*="pass" i]', 'input[id*="pass" i]']) && !/zaloguj|login|sign in|hasło|password/i.test(authText.slice(0, 2000))) {
    return { success: true, skipped: true, reason: 'Already authenticated or no login form visible' };
  }

  const usernameElement = bySelector(explicitUserSelector)
    || pickFirst(scope, [
      'input[autocomplete="username"]',
      'input[type="email"]',
      'input[name*="user" i]',
      'input[id*="user" i]',
      'input[name*="login" i]',
      'input[id*="login" i]',
      'input[name*="email" i]',
      'input[id*="email" i]',
      'input[type="text"]'
    ]);

  const passwordElement = bySelector(explicitPasswordSelector)
    || pickFirst(scope, [
      'input[type="password"]',
      'input[name*="pass" i]',
      'input[id*="pass" i]',
      'input[autocomplete="current-password"]'
    ]);

  if (!usernameElement) {
    return { success: false, error: 'Username element not found', formSelector: explicitFormSelector };
  }
  if (!passwordElement) {
    return { success: false, error: 'Password element not found', formSelector: explicitFormSelector };
  }

  const setNativeValue = (element, value) => {
    const prototype = element.tagName === 'TEXTAREA'
      ? window.HTMLTextAreaElement.prototype
      : window.HTMLInputElement.prototype;
    const descriptor = Object.getOwnPropertyDescriptor(prototype, 'value');
    if (descriptor && descriptor.set) {
      descriptor.set.call(element, value);
    } else {
      element.value = value;
    }
    element.dispatchEvent(new Event('input', { bubbles: true }));
    element.dispatchEvent(new Event('change', { bubbles: true }));
  };

  usernameElement.scrollIntoView({ behavior: 'instant', block: 'center', inline: 'center' });
  usernameElement.focus();
  setNativeValue(usernameElement, usernameValue);

  passwordElement.scrollIntoView({ behavior: 'instant', block: 'center', inline: 'center' });
  passwordElement.focus();
  setNativeValue(passwordElement, passwordValue);

  let submitElement = bySelector(explicitSubmitSelector);
  if (!submitElement && form && typeof form.querySelectorAll === 'function') {
    const candidates = Array.from(form.querySelectorAll('button, input[type="submit"], input[type="button"], [role="button"]'));
    submitElement = candidates.find(node => {
      const text = safeText(node.innerText || node.value || node.textContent).toLowerCase();
      return text.includes('log in')
        || text.includes('login')
        || text.includes('sign in')
        || text.includes('zaloguj')
        || text.includes('dalej')
        || text.includes('wejdź')
        || text.includes('wejdz')
        || node.type === 'submit';
    }) || null;
  }

  if (submitElement) {
    submitElement.scrollIntoView({ behavior: 'instant', block: 'center', inline: 'center' });
    submitElement.focus();
    submitElement.click();
  } else if (form && typeof form.requestSubmit === 'function') {
    form.requestSubmit();
  } else if (form && typeof form.submit === 'function') {
    form.submit();
  } else {
    passwordElement.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
    passwordElement.dispatchEvent(new KeyboardEvent('keyup', { key: 'Enter', bubbles: true }));
  }

  const tagSelector = element => {
    if (!element) return '';
    if (element.id) return `#${element.id}`;
    if (element.name) return `${element.tagName.toLowerCase()}[name="${element.name}"]`;
    return element.tagName.toLowerCase();
  };

  return {
    success: true,
    usernameSelectorUsed: tagSelector(usernameElement),
    passwordSelectorUsed: tagSelector(passwordElement),
    submitSelectorUsed: tagSelector(submitElement),
    submitted: true
  };
})();
""");

        await InvokeOnUiAsync(async () =>
        {
            await Task.Delay(waitAfterActionMs);
            await session.WaitForReadyAsync(waitForReadyMs);
            session.SyncToolbarState();
        });

        var pageState = await BuildPageStateAsync(session, includeHtml: false, includeVisibleText: true, maxHtmlLength: 0, maxTextLength: 3000, selector: null, captureScreenshot, screenshotPath, cancellationToken);
        return new ToolCallResultDto
        {
            Success = true,
            ToolName = request.ToolName,
            Result = JsonSerializer.Serialize(new { SessionId = session.SessionId, Action = scriptResult, PageState = pageState }, _jsonOptions)
        };
    }
    private async Task<ToolCallResultDto> BrowserSendKeysAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var session = await RequireSessionAsync(request, cancellationToken);
        var keys = GetRequired(request, "keys");
        var selector = request.Arguments.TryGetValue("selector", out var rs) ? rs : null;
        var waitAfterActionMs = ParseInt(request.Arguments.TryGetValue("waitAfterActionMs", out var wa) ? wa : null, 600);
        var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, true);
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;

        await InvokeOnUiAsync(async () =>
        {
            session.BringToFront();
            session.Focus();
            if (!string.IsNullOrWhiteSpace(selector))
            {
                await ExecuteScriptAsJsonAsync(session, $$"""
(() => {
  const element = document.querySelector({{ToJsString(selector)}});
  if (element) {
    element.scrollIntoView({ behavior: 'instant', block: 'center', inline: 'center' });
    element.focus();
    return { success: true, selector: {{ToJsString(selector)}} };
  }
  return { success: false, selector: {{ToJsString(selector)}}, error: 'Element not found' };
})();
""");
            }
            SendKeys.SendWait(keys);
            await Task.Delay(waitAfterActionMs);
            session.SyncToolbarState();
        });

        var pageState = await BuildPageStateAsync(session, includeHtml: false, includeVisibleText: true, maxHtmlLength: 0, maxTextLength: 3000, selector: null, captureScreenshot, screenshotPath, cancellationToken);
        return new ToolCallResultDto { Success = true, ToolName = request.ToolName, Result = JsonSerializer.Serialize(new { SessionId = session.SessionId, Keys = keys, Selector = selector ?? string.Empty, PageState = pageState }, _jsonOptions) };
    }

    private async Task<ToolCallResultDto> BrowserScrollAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var session = await RequireSessionAsync(request, cancellationToken);
        var selector = request.Arguments.TryGetValue("selector", out var rs) ? rs : null;
        var deltaY = ParseInt(request.Arguments.TryGetValue("deltaY", out var dy) ? dy : null, 600);
        var deltaX = ParseInt(request.Arguments.TryGetValue("deltaX", out var dx) ? dx : null, 0);
        var behavior = request.Arguments.TryGetValue("behavior", out var rb) && !string.IsNullOrWhiteSpace(rb) ? rb : "instant";
        var waitAfterActionMs = ParseInt(request.Arguments.TryGetValue("waitAfterActionMs", out var wa) ? wa : null, 350);
        var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, true);
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;

        JsonElement scriptResult;
        if (!string.IsNullOrWhiteSpace(selector))
        {
            scriptResult = await ExecuteScriptAsJsonAsync(session, $$"""
(() => {
  const selector = {{ToJsString(selector)}};
  const element = document.querySelector(selector);
  if (!element) return { success: false, selector, error: 'Element not found' };
  element.scrollIntoView({ behavior: {{ToJsString(behavior)}}, block: 'center', inline: 'center' });
  return { success: true, selector, action: 'scrollIntoView' };
})();
""");
        }
        else
        {
            scriptResult = await ExecuteScriptAsJsonAsync(session, $$"""
(() => {
  window.scrollBy({ left: {{deltaX}}, top: {{deltaY}}, behavior: {{ToJsString(behavior)}} });
  return { success: true, deltaX: {{deltaX}}, deltaY: {{deltaY}}, scrollX: window.scrollX, scrollY: window.scrollY };
})();
""");
        }

        await InvokeOnUiAsync(async () =>
        {
            await Task.Delay(waitAfterActionMs);
            session.SyncToolbarState();
        });

        var pageState = await BuildPageStateAsync(session, includeHtml: false, includeVisibleText: true, maxHtmlLength: 0, maxTextLength: 3000, selector: null, captureScreenshot, screenshotPath, cancellationToken);
        return new ToolCallResultDto { Success = true, ToolName = request.ToolName, Result = JsonSerializer.Serialize(new { SessionId = session.SessionId, Action = scriptResult, PageState = pageState }, _jsonOptions) };
    }

    private async Task<ToolCallResultDto> BrowserNavigateHistoryAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var session = await RequireSessionAsync(request, cancellationToken);
        var direction = GetRequired(request, "direction").Trim().ToLowerInvariant();
        var waitForReadyMs = ParseInt(request.Arguments.TryGetValue("waitForReadyMs", out var wr) ? wr : null, 4000);
        var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, true);
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;

        await InvokeOnUiAsync(async () =>
        {
            switch (direction)
            {
                case "back": if (session.Browser.CoreWebView2.CanGoBack) session.Browser.CoreWebView2.GoBack(); break;
                case "forward": if (session.Browser.CoreWebView2.CanGoForward) session.Browser.CoreWebView2.GoForward(); break;
                case "reload": session.Browser.CoreWebView2.Reload(); break;
                default: throw new InvalidOperationException("direction must be back, forward, or reload.");
            }

            await session.WaitForReadyAsync(waitForReadyMs);
            session.SyncToolbarState();
        });

        var pageState = await BuildPageStateAsync(session, includeHtml: false, includeVisibleText: true, maxHtmlLength: 0, maxTextLength: 3000, selector: null, captureScreenshot, screenshotPath, cancellationToken);
        return new ToolCallResultDto { Success = true, ToolName = request.ToolName, Result = JsonSerializer.Serialize(new { SessionId = session.SessionId, Direction = direction, PageState = pageState }, _jsonOptions) };
    }

    private async Task<ToolCallResultDto> BrowserAnalyzeDomAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var session = await RequireSessionAsync(request, cancellationToken);
        var selector = request.Arguments.TryGetValue("selector", out var rs) ? rs : null;
        var includeHtml = ParseBool(request.Arguments.TryGetValue("includeHtml", out var ih) ? ih : null, true);
        var maxHtmlLength = ParseInt(request.Arguments.TryGetValue("maxHtmlLength", out var mhl) ? mhl : null, 12000);
        var maxTextLength = ParseInt(request.Arguments.TryGetValue("maxTextLength", out var mtl) ? mtl : null, 4000);

        var pageState = await BuildPageStateAsync(session, includeHtml, includeVisibleText: true, maxHtmlLength, maxTextLength, selector, captureScreenshot: false, screenshotPath: null, cancellationToken);
        return new ToolCallResultDto { Success = true, ToolName = request.ToolName, Result = JsonSerializer.Serialize(pageState, _jsonOptions) };
    }

    private async Task<ToolCallResultDto> CloseBrowserSessionAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var session = await RequireSessionAsync(request, cancellationToken);
        await InvokeOnUiAsync(() =>
        {
            _sessions.Remove(session.SessionId);
            session.Close();
            session.Dispose();
        });

        return new ToolCallResultDto { Success = true, ToolName = request.ToolName, Result = JsonSerializer.Serialize(new { Closed = true, SessionId = session.SessionId }, _jsonOptions) };
    }

    private async Task<BrowserPageStateDto> BuildPageStateAsync(BrowserAutomationHostForm session, bool includeHtml, bool includeVisibleText, int maxHtmlLength, int maxTextLength, string? selector, bool captureScreenshot, string? screenshotPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var domSummary = await ExecuteScriptAsJsonAsync(session, $$"""
(() => {
  const selector = {{ToJsString(selector ?? string.Empty)}};
  const root = selector ? document.querySelector(selector) : document.documentElement;
  const safeText = input => (input || '').replace(/\s+/g, ' ').trim();
  if (!root) {
    return {
      found: false,
      selector,
      url: location.href,
      title: document.title,
      readyState: document.readyState
    };
  }

  const sample = (list, projector, limit = 25) => Array.from(list).slice(0, limit).map(projector);
  const inputs = sample(root.querySelectorAll('input, textarea, select'), e => ({
    tag: e.tagName,
    type: e.type || '',
    name: e.name || '',
    id: e.id || '',
    placeholder: e.placeholder || '',
    value: ('value' in e ? String(e.value || '').slice(0, 200) : ''),
    disabled: !!e.disabled
  }));
  const buttons = sample(root.querySelectorAll('button, input[type="button"], input[type="submit"], [role="button"]'), e => ({
    tag: e.tagName,
    type: e.type || '',
    id: e.id || '',
    name: e.name || '',
    text: safeText(e.innerText || e.value || e.textContent).slice(0, 200),
    disabled: !!e.disabled
  }));
  const links = sample(root.querySelectorAll('a[href]'), e => ({
    text: safeText(e.innerText || e.textContent).slice(0, 200),
    href: e.href
  }));

  const active = document.activeElement
    ? {
        tag: document.activeElement.tagName,
        id: document.activeElement.id || '',
        name: document.activeElement.name || '',
        type: document.activeElement.type || '',
        text: safeText(document.activeElement.innerText || document.activeElement.value || document.activeElement.textContent).slice(0, 200)
      }
    : null;

  return {
    found: true,
    selector,
    url: location.href,
    title: document.title,
    readyState: document.readyState,
    activeElement: active,
    rootTag: root.tagName,
    rootId: root.id || '',
    rootClass: root.className || '',
    visibleText: safeText(root.innerText || root.textContent),
    html: root.outerHTML || '',
    inputs,
    buttons,
    links,
    forms: root.querySelectorAll('form').length,
    tables: root.querySelectorAll('table').length,
    images: root.querySelectorAll('img').length,
    iframes: root.querySelectorAll('iframe').length,
    scrollX: window.scrollX,
    scrollY: window.scrollY,
    scrollHeight: document.documentElement.scrollHeight,
    viewportWidth: window.innerWidth,
    viewportHeight: window.innerHeight
  };
})();
""");

        var screenshot = string.Empty;
        if (captureScreenshot)
        {
            screenshot = await CaptureAsync(session, screenshotPath, session.SessionId, cancellationToken) ?? string.Empty;
        }

        var url = TryReadString(domSummary, "url");
        var title = TryReadString(domSummary, "title");
        var readyState = TryReadString(domSummary, "readyState");
        var visibleText = includeVisibleText ? TrimTo(TryReadString(domSummary, "visibleText"), maxTextLength) : string.Empty;
        var html = includeHtml ? TrimTo(TryReadString(domSummary, "html"), maxHtmlLength) : string.Empty;

        return new BrowserPageStateDto
        {
            SessionId = session.SessionId,
            Url = url,
            Title = title,
            DocumentReadyState = readyState,
            Selector = selector ?? string.Empty,
            VisibleText = visibleText,
            Html = html,
            ScreenshotPath = screenshot,
            RawDomSummaryJson = JsonSerializer.Serialize(domSummary, _jsonOptions)
        };
    }

    private async Task<string?> CaptureAsync(BrowserAutomationHostForm session, string? screenshotPath, string sessionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var finalPath = NormalizeScreenshotPath(sessionId, screenshotPath);

        try
        {
            return await InvokeOnUiAsync(() => session.CapturePreviewAsync(finalPath));
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    private async Task<BrowserAutomationHostForm> RequireSessionAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var sessionId = request.Arguments.TryGetValue("sessionId", out var explicitSessionId) ? explicitSessionId?.Trim() ?? string.Empty : string.Empty;
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            sessionId = ResolveFallbackSessionId();
        }

        if (string.IsNullOrWhiteSpace(sessionId))
        {
            throw new InvalidOperationException("Browser session not found: no active session id is available.");
        }

        return await InvokeOnUiAsync(() =>
        {
            if (!_sessions.TryGetValue(sessionId, out var session) || session.IsDisposed)
            {
                throw new InvalidOperationException($"Browser session not found: {sessionId}");
            }

            _lastActiveSessionId = sessionId;
            session.BringToFront();
            session.Focus();
            return session;
        });
    }


    private string ResolveFallbackSessionId()
    {
        if (!string.IsNullOrWhiteSpace(_lastActiveSessionId) && _sessions.TryGetValue(_lastActiveSessionId, out var existing) && !existing.IsDisposed)
        {
            return _lastActiveSessionId;
        }

        var liveSessions = _sessions.Where(kv => !kv.Value.IsDisposed).Select(kv => kv.Key).ToList();
        if (liveSessions.Count == 1)
        {
            _lastActiveSessionId = liveSessions[0];
            return _lastActiveSessionId;
        }

        return string.Empty;
    }

    private string NormalizeScreenshotPath(string sessionId, string? screenshotPath)
    {
        var fallback = Path.Combine(_browserSessionRoot, sessionId, $"browser_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");
        if (string.IsNullOrWhiteSpace(screenshotPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(fallback)!);
            return fallback;
        }

        var trimmed = screenshotPath.Trim();
        string finalPath;
        if (Path.IsPathRooted(trimmed))
        {
            finalPath = trimmed;
        }
        else
        {
            var looksLikeFileNameOnly = string.IsNullOrWhiteSpace(Path.GetDirectoryName(trimmed));
            finalPath = looksLikeFileNameOnly
                ? Path.Combine(_browserSessionRoot, sessionId, trimmed)
                : Path.GetFullPath(trimmed, _browserSessionRoot);
        }

        if (!Path.HasExtension(finalPath))
        {
            finalPath += ".png";
        }

        var directory = Path.GetDirectoryName(finalPath);
        if (string.IsNullOrWhiteSpace(directory))
        {
            directory = Path.Combine(_browserSessionRoot, sessionId);
            finalPath = Path.Combine(directory, Path.GetFileName(finalPath));
        }

        Directory.CreateDirectory(directory);
        return finalPath;
    }

    private async Task<JsonElement> ExecuteScriptAsJsonAsync(BrowserAutomationHostForm session, string script)
    {
        var raw = await InvokeOnUiAsync(() => session.Browser.CoreWebView2.ExecuteScriptAsync(script));
        return BrowserAutomationHostForm.ParseScriptResult(raw);
    }

    private Task InvokeOnUiAsync(Action action)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _uiContext.Post(_ =>
        {
            try
            {
                action();
                tcs.SetResult(true);
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        }, null);
        return tcs.Task;
    }

    private Task<T> InvokeOnUiAsync<T>(Func<T> action)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _uiContext.Post(_ =>
        {
            try
            {
                tcs.SetResult(action());
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        }, null);
        return tcs.Task;
    }

    private Task<T> InvokeOnUiAsync<T>(Func<Task<T>> action)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _uiContext.Post(async _ =>
        {
            try
            {
                tcs.SetResult(await action());
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        }, null);
        return tcs.Task;
    }

    private Task InvokeOnUiAsync(Func<Task> action)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _uiContext.Post(async _ =>
        {
            try
            {
                await action();
                tcs.SetResult(true);
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        }, null);
        return tcs.Task;
    }

    private static string GetRequired(ToolCallRequestDto request, string key)
    {
        if (!request.Arguments.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"Missing required argument: {key}");
        }

        return value;
    }

    private static bool ParseBool(string? value, bool defaultValue)
        => string.IsNullOrWhiteSpace(value) ? defaultValue : bool.TryParse(value, out var parsed) ? parsed : defaultValue;

    private static double ParseDouble(string? value, double defaultValue)
        => string.IsNullOrWhiteSpace(value) ? defaultValue : double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : defaultValue;

    private static int ParseInt(string? value, int defaultValue)
        => string.IsNullOrWhiteSpace(value) ? defaultValue : int.TryParse(value, out var parsed) ? parsed : defaultValue;

    private static string ToJsString(string value) => JsonSerializer.Serialize(value);

    private static string TrimTo(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value) || maxLength <= 0) return value ?? string.Empty;
        return value.Length <= maxLength ? value : value[..maxLength];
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

    private static double TryReadDouble(JsonElement element, string propertyName, double defaultValue)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(propertyName, out var value))
        {
            if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number)) return number;
            if (value.ValueKind == JsonValueKind.String && double.TryParse(value.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed)) return parsed;
        }
        return defaultValue;
    }

    private sealed class BrowserPageStateDto
    {
        public string SessionId { get; set; } = string.Empty;
        public string Url { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string DocumentReadyState { get; set; } = string.Empty;
        public string Selector { get; set; } = string.Empty;
        public string VisibleText { get; set; } = string.Empty;
        public string Html { get; set; } = string.Empty;
        public string ScreenshotPath { get; set; } = string.Empty;
        public string RawDomSummaryJson { get; set; } = string.Empty;
    }
}
