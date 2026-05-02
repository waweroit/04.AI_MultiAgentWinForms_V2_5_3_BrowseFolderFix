using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;
using MultiAgentOllamaWinForms.Models;

namespace MultiAgentOllamaWinForms.Services;

public sealed class InteractiveAppTestToolService : IInteractiveAppTestToolService
{
    private static readonly Lazy<UIA3Automation> SharedAutomation = new(() => new UIA3Automation(), true);
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

    public async Task<ToolCallResultDto> ExecuteAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            return request.ToolName switch
            {
                "RunInteractiveAppTest" => await RunInteractiveAppTestAsync(request, cancellationToken),
                "ScanApplicationUnderTest" => await ScanApplicationUnderTestAsync(request, cancellationToken),
                "SendKeysToApplicationUnderTest" => await SendKeysToApplicationUnderTestAsync(request, cancellationToken),
                "GetApplicationElementDetails" => await GetApplicationElementDetailsAsync(request, cancellationToken),
                "ClickApplicationElement" => await ClickApplicationElementAsync(request, cancellationToken),
                "SetApplicationElementText" => await SetApplicationElementTextAsync(request, cancellationToken),
                "SelectApplicationElementItem" => await SelectApplicationElementItemAsync(request, cancellationToken),
                "SelectFolderInDialog" => await SelectFolderInDialogAsync(request, cancellationToken),
                "SelectBrowseForFolderPath" => await SelectBrowseForFolderPathAsync(request, cancellationToken),
                "InspectWindowTree" => await InspectWindowTreeAsync(request, cancellationToken),
                "GetDesktopStateSnapshot" => await GetDesktopStateSnapshotAsync(request, cancellationToken),
                "GetFocusedApplicationElement" => await GetFocusedApplicationElementAsync(request, cancellationToken),
                "GetElementInteractionPlan" => await GetElementInteractionPlanAsync(request, cancellationToken),
                "MoveMouseToApplicationElement" => await MoveMouseToApplicationElementAsync(request, cancellationToken),
                "HitTestApplicationUnderTest" => await HitTestApplicationUnderTestAsync(request, cancellationToken),
                "WaitForApplicationState" => await WaitForApplicationStateAsync(request, cancellationToken),
                _ => new ToolCallResultDto { Success = false, ToolName = request.ToolName, Result = "Unknown interactive test tool." }
            };
        }
        catch (Exception ex)
        {
            return new ToolCallResultDto { Success = false, ToolName = request.ToolName, Result = ex.Message };
        }
    }

    private async Task<ToolCallResultDto> RunInteractiveAppTestAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var filePath = GetRequired(request, "filePath");
        if (!Path.IsPathRooted(filePath) || !File.Exists(filePath)) throw new InvalidOperationException($"Program path does not exist: {filePath}");

        request.Arguments.TryGetValue("arguments", out var arguments);
        request.Arguments.TryGetValue("workingDirectory", out var workingDirectory);
        var timeoutMs = ParseInt(request.Arguments.TryGetValue("timeoutMs", out var rawTimeout) ? rawTimeout : null, 8000);
        var sendKeys = request.Arguments.TryGetValue("sendKeys", out var sk) ? sk : string.Empty;
        var waitBeforeKeysMs = ParseInt(request.Arguments.TryGetValue("waitBeforeKeysMs", out var wk) ? wk : null, 1000);
        var waitAfterKeysMs = ParseInt(request.Arguments.TryGetValue("waitAfterKeysMs", out var wa) ? wa : null, 400);
        var waitForExitAfterKeysMs = ParseInt(request.Arguments.TryGetValue("waitForExitAfterKeysMs", out var we) ? we : null, 3000);
        var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, true);
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;
        var includeChildWindows = ParseBool(request.Arguments.TryGetValue("includeChildWindows", out var icw) ? icw : null, true);
        var maxChildren = ParseInt(request.Arguments.TryGetValue("maxChildren", out var mc) ? mc : null, 80);

        using var process = StartGuiProcess(filePath, arguments, workingDirectory);
        await WaitForMainWindowAsync(process, waitBeforeKeysMs, cancellationToken);
        ActivateMainWindow(process);

        if (!string.IsNullOrWhiteSpace(sendKeys))
        {
            SendKeys.SendWait(sendKeys);
            await Task.Delay(waitAfterKeysMs, cancellationToken);
        }

        var exited = process.WaitForExit(waitForExitAfterKeysMs);
        if (!exited && timeoutMs > waitBeforeKeysMs + waitAfterKeysMs + waitForExitAfterKeysMs)
            exited = process.WaitForExit(timeoutMs - waitBeforeKeysMs - waitAfterKeysMs - waitForExitAfterKeysMs);

        var scan = BuildScanResult(process, true, includeChildWindows, maxChildren, captureScreenshot, screenshotPath);
        scan.Notes = exited ? "Interactive process exited after simulated input." : "Process is still running after timeout window; scan captured current UI state.";

        return new ToolCallResultDto
        {
            Success = true,
            ToolName = request.ToolName,
            Result = JsonSerializer.Serialize(new
            {
                Started = true,
                Exited = exited,
                ProcessId = process.Id,
                ExitCode = exited ? (int?)process.ExitCode : null,
                Scan = scan,
                Notes = scan.Notes
            }, _jsonOptions)
        };
    }

    private async Task<ToolCallResultDto> ScanApplicationUnderTestAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var target = await ResolveTargetProcessAsync(request, cancellationToken);
        var includeChildWindows = ParseBool(request.Arguments.TryGetValue("includeChildWindows", out var icw) ? icw : null, true);
        var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, true);
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;
        var bringToFront = ParseBool(request.Arguments.TryGetValue("bringToFront", out var btf) ? btf : null, true);
        var maxChildren = ParseInt(request.Arguments.TryGetValue("maxChildren", out var mc) ? mc : null, 120);

        if (bringToFront) ActivateMainWindow(target.Process);
        var payload = BuildScanResult(target.Process, target.StartedProcess, includeChildWindows, maxChildren, captureScreenshot, screenshotPath);
        payload.Notes = target.StartedProcess ? "Process started and scanned." : "Existing process scanned.";

        return new ToolCallResultDto { Success = true, ToolName = request.ToolName, Result = JsonSerializer.Serialize(payload, _jsonOptions) };
    }

    private async Task<ToolCallResultDto> SendKeysToApplicationUnderTestAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var keys = GetRequired(request, "keys");
        var target = await ResolveTargetProcessAsync(request, cancellationToken);
        var waitBeforeKeysMs = ParseInt(request.Arguments.TryGetValue("waitBeforeKeysMs", out var wb) ? wb : null, 250);
        var waitAfterKeysMs = ParseInt(request.Arguments.TryGetValue("waitAfterKeysMs", out var wa) ? wa : null, 400);
        var rescanAfterSend = ParseBool(request.Arguments.TryGetValue("rescanAfterSend", out var rs) ? rs : null, true);
        var includeChildWindows = ParseBool(request.Arguments.TryGetValue("includeChildWindows", out var icw) ? icw : null, true);
        var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, true);
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;
        var maxChildren = ParseInt(request.Arguments.TryGetValue("maxChildren", out var mc) ? mc : null, 120);

        IntPtr focusHandle;
        if (request.Arguments.TryGetValue("handle", out var rawHandle) && !string.IsNullOrWhiteSpace(rawHandle))
        {
            focusHandle = ParseHandle(rawHandle);
            EnsureHandleBelongsToProcess(focusHandle, target.Process.Id);
            BringElementToFront(focusHandle);
        }
        else
        {
            ActivateMainWindow(target.Process);
            focusHandle = target.Process.MainWindowHandle;
        }

        await Task.Delay(waitBeforeKeysMs, cancellationToken);
        SendKeys.SendWait(keys);
        await Task.Delay(waitAfterKeysMs, cancellationToken);

        var scan = rescanAfterSend ? BuildScanResult(target.Process, target.StartedProcess, includeChildWindows, maxChildren, captureScreenshot, screenshotPath) : null;

        return new ToolCallResultDto
        {
            Success = true,
            ToolName = request.ToolName,
            Result = JsonSerializer.Serialize(new { Sent = true, Keys = keys, Handle = FormatHandle(focusHandle), ProcessId = target.Process.Id, StartedProcess = target.StartedProcess, Scan = scan, Notes = "Keys sent to target application window." }, _jsonOptions)
        };
    }

    private async Task<ToolCallResultDto> GetApplicationElementDetailsAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var target = await ResolveTargetProcessAsync(request, cancellationToken);
        var handle = ParseHandle(GetRequired(request, "handle"));
        EnsureHandleBelongsToProcess(handle, target.Process.Id);
        var maxItems = ParseInt(request.Arguments.TryGetValue("maxItems", out var mi) ? mi : null, 50);
        var details = BuildElementDetails(handle, maxItems);
        return new ToolCallResultDto { Success = true, ToolName = request.ToolName, Result = JsonSerializer.Serialize(details, _jsonOptions) };
    }

    private async Task<ToolCallResultDto> ClickApplicationElementAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var target = await ResolveTargetProcessAsync(request, cancellationToken);
        var handle = ParseHandle(GetRequired(request, "handle"));
        EnsureHandleBelongsToProcess(handle, target.Process.Id);
        var mouseButton = (request.Arguments.TryGetValue("mouseButton", out var mb) ? mb : "left")?.Trim().ToLowerInvariant();
        var doubleClick = ParseBool(request.Arguments.TryGetValue("doubleClick", out var dc) ? dc : null, false);
        var bringToFront = ParseBool(request.Arguments.TryGetValue("bringToFront", out var btf) ? btf : null, true);
        var waitAfterClickMs = ParseInt(request.Arguments.TryGetValue("waitAfterClickMs", out var wac) ? wac : null, 400);
        var rescanAfterClick = ParseBool(request.Arguments.TryGetValue("rescanAfterClick", out var rac) ? rac : null, true);
        var includeChildWindows = ParseBool(request.Arguments.TryGetValue("includeChildWindows", out var icw) ? icw : null, true);
        var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, true);
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;
        var maxChildren = ParseInt(request.Arguments.TryGetValue("maxChildren", out var mc) ? mc : null, 120);

        if (bringToFront) BringElementToFront(handle);
        await Task.Delay(100, cancellationToken);

        var strategy = "mouse";
        var actionPerformed = false;
        var automation = TryGetAutomationElement(handle);
        if (automation is not null && string.Equals(mouseButton, "left", StringComparison.OrdinalIgnoreCase))
        {
            actionPerformed = TryInvokeAutomationElement(automation, doubleClick, out strategy);
        }

        if (!actionPerformed)
        {
            PerformClick(handle, mouseButton ?? "left", doubleClick);
            actionPerformed = true;
            strategy = doubleClick ? "mouse-double-click" : "mouse-click";
        }

        await Task.Delay(waitAfterClickMs, cancellationToken);

        var scan = rescanAfterClick ? BuildScanResult(target.Process, target.StartedProcess, includeChildWindows, maxChildren, captureScreenshot, screenshotPath) : null;
        return new ToolCallResultDto
        {
            Success = actionPerformed,
            ToolName = request.ToolName,
            Result = JsonSerializer.Serialize(new { Clicked = actionPerformed, Strategy = strategy, Handle = FormatHandle(handle), MouseButton = mouseButton, DoubleClick = doubleClick, ProcessId = target.Process.Id, Scan = scan }, _jsonOptions)
        };
    }

    private async Task<ToolCallResultDto> SetApplicationElementTextAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var target = await ResolveTargetProcessAsync(request, cancellationToken);
        var handle = ParseHandle(GetRequired(request, "handle"));
        EnsureHandleBelongsToProcess(handle, target.Process.Id);
        var text = GetRequired(request, "text");
        var clearExisting = ParseBool(request.Arguments.TryGetValue("clearExisting", out var ce) ? ce : null, true);
        var waitAfterSetMs = ParseInt(request.Arguments.TryGetValue("waitAfterSetMs", out var was) ? was : null, 250);
        var rescanAfterSet = ParseBool(request.Arguments.TryGetValue("rescanAfterSet", out var ras) ? ras : null, true);
        var includeChildWindows = ParseBool(request.Arguments.TryGetValue("includeChildWindows", out var icw) ? icw : null, true);
        var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, true);
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;
        var maxChildren = ParseInt(request.Arguments.TryGetValue("maxChildren", out var mc) ? mc : null, 120);

        BringElementToFront(handle);
        var strategy = "wm-settext";
        var currentText = text;
        var automation = TryGetAutomationElement(handle);
        var setOk = false;
        if (automation is not null && automation.Patterns.Value.TryGetPattern(out var valuePattern) && !valuePattern.IsReadOnly.ValueOrDefault)
        {
            currentText = clearExisting ? text : (valuePattern.Value.Value ?? string.Empty) + text;
            valuePattern.SetValue(currentText);
            strategy = "flaui-valuepattern";
            setOk = true;
        }

        if (!setOk)
        {
            currentText = clearExisting ? text : GetWindowTextValue(handle) + text;
            _ = SendMessage(handle, WmSetText, IntPtr.Zero, currentText);
            setOk = true;
        }

        await Task.Delay(waitAfterSetMs, cancellationToken);

        var scan = rescanAfterSet ? BuildScanResult(target.Process, target.StartedProcess, includeChildWindows, maxChildren, captureScreenshot, screenshotPath) : null;
        return new ToolCallResultDto
        {
            Success = setOk,
            ToolName = request.ToolName,
            Result = JsonSerializer.Serialize(new { TextSet = setOk, Strategy = strategy, Handle = FormatHandle(handle), CurrentText = GetWindowTextValue(handle), ProcessId = target.Process.Id, Scan = scan }, _jsonOptions)
        };
    }

    private async Task<ToolCallResultDto> SelectApplicationElementItemAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var target = await ResolveTargetProcessAsync(request, cancellationToken);
        var handle = ParseHandle(GetRequired(request, "handle"));
        EnsureHandleBelongsToProcess(handle, target.Process.Id);
        var waitAfterSelectMs = ParseInt(request.Arguments.TryGetValue("waitAfterSelectMs", out var was) ? was : null, 300);
        var rescanAfterSelect = ParseBool(request.Arguments.TryGetValue("rescanAfterSelect", out var ras) ? ras : null, true);
        var includeChildWindows = ParseBool(request.Arguments.TryGetValue("includeChildWindows", out var icw) ? icw : null, true);
        var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, true);
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;
        var maxChildren = ParseInt(request.Arguments.TryGetValue("maxChildren", out var mc) ? mc : null, 120);

        var className = GetClassNameValue(handle);
        var selectedIndex = ResolveSelectionIndex(request, handle, className);
        var strategy = "win32-selection";
        var selected = false;
        var automation = TryGetAutomationElement(handle);
        if (automation is not null)
        {
            selected = TrySelectWithAutomation(automation, request, selectedIndex, out strategy);
        }

        if (!selected)
        {
            ApplySelection(handle, className, selectedIndex);
            selected = true;
        }

        await Task.Delay(waitAfterSelectMs, cancellationToken);

        var scan = rescanAfterSelect ? BuildScanResult(target.Process, target.StartedProcess, includeChildWindows, maxChildren, captureScreenshot, screenshotPath) : null;
        return new ToolCallResultDto
        {
            Success = selected,
            ToolName = request.ToolName,
            Result = JsonSerializer.Serialize(new { Selected = selected, Strategy = strategy, Handle = FormatHandle(handle), ClassName = className, Index = selectedIndex, ProcessId = target.Process.Id, Scan = scan }, _jsonOptions)
        };
    }

    private async Task<ToolCallResultDto> InspectWindowTreeAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var target = await ResolveTargetProcessAsync(request, cancellationToken);
        var maxDepth = ParseInt(request.Arguments.TryGetValue("maxDepth", out var md) ? md : null, 4);
        var maxChildrenPerNode = ParseInt(request.Arguments.TryGetValue("maxChildrenPerNode", out var mcpn) ? mcpn : null, 40);

        IntPtr rootHandle;
        if (request.Arguments.TryGetValue("handle", out var rawHandle) && !string.IsNullOrWhiteSpace(rawHandle))
        {
            rootHandle = ParseHandle(rawHandle);
            EnsureHandleBelongsToProcess(rootHandle, target.Process.Id);
        }
        else
        {
            rootHandle = ResolveBestWindowForScan(target.Process);
        }

        if (rootHandle == IntPtr.Zero)
            throw new InvalidOperationException("Could not resolve a root window for tree inspection.");

        var tree = CreateWindowTreeNode(rootHandle, 0, maxDepth, maxChildrenPerNode);
        return new ToolCallResultDto
        {
            Success = true,
            ToolName = request.ToolName,
            Result = JsonSerializer.Serialize(new
            {
                ProcessId = target.Process.Id,
                RootHandle = FormatHandle(rootHandle),
                RootClassName = GetClassNameValue(rootHandle),
                WindowTree = tree
            }, _jsonOptions)
        };
    }

    private async Task<ToolCallResultDto> GetDesktopStateSnapshotAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var target = await ResolveTargetProcessAsync(request, cancellationToken);
        var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, true);
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;
        var maxCandidates = ParseInt(request.Arguments.TryGetValue("maxCandidates", out var mc) ? mc : null, 80);
        var bringToFront = ParseBool(request.Arguments.TryGetValue("bringToFront", out var btf) ? btf : null, true);
        if (bringToFront) ActivateMainWindow(target.Process);
        var snapshot = BuildDesktopSnapshot(target.Process, target.StartedProcess, captureScreenshot, screenshotPath, maxCandidates);
        return new ToolCallResultDto { Success = true, ToolName = request.ToolName, Result = JsonSerializer.Serialize(snapshot, _jsonOptions) };
    }

    private async Task<ToolCallResultDto> GetFocusedApplicationElementAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var target = await ResolveTargetProcessAsync(request, cancellationToken);
        var focused = TryGetFocusedElementForProcess(target.Process.Id);
        return new ToolCallResultDto
        {
            Success = focused is not null,
            ToolName = request.ToolName,
            Result = JsonSerializer.Serialize(new
            {
                ProcessId = target.Process.Id,
                FocusedElement = focused,
                Notes = focused is null ? "No focused element for target process was detected." : "Focused element resolved from desktop automation state."
            }, _jsonOptions)
        };
    }

    private async Task<ToolCallResultDto> GetElementInteractionPlanAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var target = await ResolveTargetProcessAsync(request, cancellationToken);
        var handle = ParseHandle(GetRequired(request, "handle"));
        EnsureHandleBelongsToProcess(handle, target.Process.Id);
        var plan = BuildElementInteractionPlan(handle);
        return new ToolCallResultDto { Success = true, ToolName = request.ToolName, Result = JsonSerializer.Serialize(plan, _jsonOptions) };
    }

    private async Task<ToolCallResultDto> MoveMouseToApplicationElementAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var target = await ResolveTargetProcessAsync(request, cancellationToken);
        var handle = ParseHandle(GetRequired(request, "handle"));
        EnsureHandleBelongsToProcess(handle, target.Process.Id);
        var xRatio = ParseDouble(request.Arguments.TryGetValue("xRatio", out var xr) ? xr : null, 0.5d);
        var yRatio = ParseDouble(request.Arguments.TryGetValue("yRatio", out var yr) ? yr : null, 0.5d);
        var rect = GetWindowRectangle(handle);
        var x = rect.Left + (int)Math.Round(Math.Max(0d, Math.Min(1d, xRatio)) * Math.Max(1, rect.Right - rect.Left - 1));
        var y = rect.Top + (int)Math.Round(Math.Max(0d, Math.Min(1d, yRatio)) * Math.Max(1, rect.Bottom - rect.Top - 1));
        SetCursorPos(x, y);
        await Task.Delay(100, cancellationToken);
        return new ToolCallResultDto
        {
            Success = true,
            ToolName = request.ToolName,
            Result = JsonSerializer.Serialize(new { ProcessId = target.Process.Id, Handle = FormatHandle(handle), Mouse = new { X = x, Y = y } }, _jsonOptions)
        };
    }

    private async Task<ToolCallResultDto> HitTestApplicationUnderTestAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var target = await ResolveTargetProcessAsync(request, cancellationToken);
        var x = request.Arguments.TryGetValue("x", out var rawX) && int.TryParse(rawX, out var parsedX) ? parsedX : Cursor.Position.X;
        var y = request.Arguments.TryGetValue("y", out var rawY) && int.TryParse(rawY, out var parsedY) ? parsedY : Cursor.Position.Y;
        var element = TryHitTestElement(target.Process.Id, x, y);
        await Task.Delay(1, cancellationToken);
        return new ToolCallResultDto
        {
            Success = element is not null,
            ToolName = request.ToolName,
            Result = JsonSerializer.Serialize(new { ProcessId = target.Process.Id, X = x, Y = y, HitElement = element }, _jsonOptions)
        };
    }

    private async Task<ToolCallResultDto> WaitForApplicationStateAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var target = await ResolveTargetProcessAsync(request, cancellationToken);
        var expectedWindowTitleContains = request.Arguments.TryGetValue("expectedWindowTitleContains", out var ewt) ? ewt : null;
        var expectedFocusedHandle = request.Arguments.TryGetValue("expectedFocusedHandle", out var efh) && !string.IsNullOrWhiteSpace(efh) ? ParseHandle(efh) : IntPtr.Zero;
        var timeoutMs = ParseInt(request.Arguments.TryGetValue("timeoutMs", out var t) ? t : null, 5000);
        var pollMs = ParseInt(request.Arguments.TryGetValue("pollIntervalMs", out var p) ? p : null, 200);
        var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, true);
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;
        var stopAt = Environment.TickCount64 + Math.Max(250, timeoutMs);
        var matched = false;
        while (Environment.TickCount64 < stopAt)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var foreground = GetForegroundWindow();
            var titleOk = string.IsNullOrWhiteSpace(expectedWindowTitleContains) || GetWindowTextValue(foreground).Contains(expectedWindowTitleContains, StringComparison.OrdinalIgnoreCase);
            var focusedOk = expectedFocusedHandle == IntPtr.Zero || IsExpectedFocusedHandle(target.Process.Id, expectedFocusedHandle);
            if (titleOk && focusedOk)
            {
                matched = true;
                break;
            }
            await Task.Delay(Math.Max(50, pollMs), cancellationToken);
        }

        var snapshot = BuildDesktopSnapshot(target.Process, target.StartedProcess, captureScreenshot, screenshotPath, 60);
        snapshot.Notes = matched ? "Expected application state observed." : "Timed out waiting for expected application state.";
        return new ToolCallResultDto { Success = matched, ToolName = request.ToolName, Result = JsonSerializer.Serialize(snapshot, _jsonOptions) };
    }

    private Task<ToolCallResultDto> SelectFolderInDialogAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        // Backward-compatible alias. The newer tool name is more explicit for agents and uses the robust dialog resolver.
        return SelectBrowseForFolderPathAsync(request, cancellationToken);
    }

    private async Task<ToolCallResultDto> SelectBrowseForFolderPathAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var folderPath = GetRequired(request, "folderPath");
        if (!Path.IsPathRooted(folderPath) || !Directory.Exists(folderPath))
            throw new InvalidOperationException($"Folder path does not exist: {folderPath}");

        var waitForDialogMs = ParseInt(request.Arguments.TryGetValue("waitForDialogMs", out var wfd) ? wfd : null, 5000);
        var waitAfterSelectionMs = ParseInt(request.Arguments.TryGetValue("waitAfterSelectionMs", out var was) ? was : null, 700);
        var waitAfterConfirmMs = ParseInt(request.Arguments.TryGetValue("waitAfterConfirmMs", out var wac) ? wac : null, 1000);
        var confirmSelection = ParseBool(request.Arguments.TryGetValue("confirmSelection", out var c) ? c : null, true);
        var rescanAfterAction = ParseBool(request.Arguments.TryGetValue("rescanAfterAction", out var rs) ? rs : null, false);
        var includeChildWindows = ParseBool(request.Arguments.TryGetValue("includeChildWindows", out var icw) ? icw : null, true);
        var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, false);
        var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;
        var maxChildren = ParseInt(request.Arguments.TryGetValue("maxChildren", out var mc) ? mc : null, 120);
        var titleContains = request.Arguments.TryGetValue("dialogTitleContains", out var dt) ? dt : null;
        if (string.IsNullOrWhiteSpace(titleContains) && request.Arguments.TryGetValue("windowTitleContains", out var wt))
            titleContains = wt;

        var notes = new List<string>();
        Process? targetProcess = null;
        var startedProcess = false;
        int? processId = null;

        if (request.Arguments.TryGetValue("pid", out var rawPid) && int.TryParse(rawPid, out var parsedPid) && parsedPid > 0)
        {
            processId = parsedPid;
            try { targetProcess = Process.GetProcessById(parsedPid); } catch { notes.Add($"PID {parsedPid} is not available; searching visible folder dialogs globally."); }
        }
        else if (HasTargetSelector(request))
        {
            try
            {
                var resolved = await ResolveTargetProcessAsync(request, cancellationToken);
                targetProcess = resolved.Process;
                startedProcess = resolved.StartedProcess;
                processId = targetProcess.Id;
            }
            catch (Exception ex)
            {
                notes.Add($"Target process resolution failed; searching visible folder dialogs globally. Reason: {ex.Message}");
            }
        }

        IntPtr dialogHandle;
        if (request.Arguments.TryGetValue("handle", out var rawHandle) && !string.IsNullOrWhiteSpace(rawHandle))
        {
            dialogHandle = ParseHandle(rawHandle);
            if (processId.HasValue)
                EnsureHandleBelongsToProcess(dialogHandle, processId.Value);
        }
        else
        {
            dialogHandle = await WaitForBrowseForFolderDialogAsync(processId, titleContains, waitForDialogMs, cancellationToken);
            if (dialogHandle == IntPtr.Zero && !string.IsNullOrWhiteSpace(titleContains))
            {
                notes.Add($"No Browse For Folder dialog matched title '{titleContains}'. Retrying without title filter.");
                dialogHandle = await WaitForBrowseForFolderDialogAsync(processId, null, Math.Min(1500, waitForDialogMs), cancellationToken);
            }
        }

        if (dialogHandle == IntPtr.Zero)
        {
            return new ToolCallResultDto
            {
                Success = false,
                ToolName = request.ToolName,
                Result = JsonSerializer.Serialize(new
                {
                    Success = false,
                    FolderPath = folderPath,
                    DialogFound = false,
                    Reason = "No visible classic Browse For Folder dialog (#32770 with SysTreeView32 and OK button) was found.",
                    Notes = string.Join(" ", notes)
                }, _jsonOptions)
            };
        }

        if (targetProcess is null)
        {
            var ownerPid = GetProcessIdFromHandle(dialogHandle);
            if (ownerPid > 0)
            {
                try { targetProcess = Process.GetProcessById(ownerPid); processId = ownerPid; } catch { }
            }
        }

        BringElementToFront(dialogHandle);
        await Task.Delay(Math.Max(100, waitAfterSelectionMs / 2), cancellationToken);

        var dialogClassName = GetClassNameValue(dialogHandle);
        var methodSteps = new List<string>();
        var selectedText = string.Empty;
        var selectionVerified = false;
        var folderSelected = false;

        if (targetProcess is not null && dialogClassName.Equals("#32770", StringComparison.OrdinalIgnoreCase))
        {
            folderSelected = TrySetBrowseForFolderSelection(targetProcess, dialogHandle, folderPath, out var bffmNote);
            methodSteps.Add(targetProcess.Id == Environment.ProcessId ? "BFFM_SETSELECTIONW_SAME_PROCESS" : "BFFM_SETSELECTIONW_REMOTE_MEMORY");
            notes.Add(bffmNote);
            await Task.Delay(waitAfterSelectionMs, cancellationToken);
            selectionVerified = VerifyFolderSelectedByAutomation(dialogHandle, folderPath, out selectedText);
            if (!selectionVerified)
                notes.Add($"BFFM selection was not verified. SelectedTreeItem='{selectedText}'. Trying UIA visible tree-item fallback.");
        }
        else
        {
            notes.Add($"Dialog class '{dialogClassName}' is not #32770 or process is unavailable; using UIA visible tree-item fallback.");
        }

        if (!selectionVerified)
        {
            var uiaSelected = TrySelectVisibleFolderTreeItem(dialogHandle, folderPath, out var uiaNote, out selectedText);
            methodSteps.Add("UIA_VISIBLE_TREE_ITEM_SELECT");
            notes.Add(uiaNote);
            if (uiaSelected)
            {
                folderSelected = true;
                await Task.Delay(waitAfterSelectionMs, cancellationToken);
                selectionVerified = VerifyFolderSelectedByAutomation(dialogHandle, folderPath, out selectedText);
                if (!selectionVerified)
                    selectionVerified = FolderNameMatchesExpected(selectedText, folderPath);
            }
        }

        var okClicked = false;
        var dialogClosed = false;
        if (selectionVerified && confirmSelection)
        {
            var okButton = FindDialogOkButton(dialogHandle);
            if (okButton != IntPtr.Zero)
            {
                PerformClick(okButton, "left", false);
                okClicked = true;
                await Task.Delay(waitAfterConfirmMs, cancellationToken);
            }
            else
            {
                notes.Add("Could not find the OK button in the Browse For Folder dialog.");
            }
        }
        else if (!selectionVerified)
        {
            notes.Add("OK was not clicked because folder selection was not verified.");
        }

        dialogClosed = !IsWindow(dialogHandle) || !IsWindowVisible(dialogHandle);

        object? scan = null;
        if (rescanAfterAction && targetProcess is not null)
        {
            scan = BuildScanResult(targetProcess, startedProcess, includeChildWindows, maxChildren, captureScreenshot, screenshotPath);
        }

        var success = selectionVerified && (!confirmSelection || okClicked);
        var reason = success
            ? "Folder was selected" + (confirmSelection ? " and OK was clicked." : ".")
            : "Could not verify selecting the requested folder in the Browse For Folder dialog.";

        return new ToolCallResultDto
        {
            Success = success,
            ToolName = request.ToolName,
            Result = JsonSerializer.Serialize(new
            {
                Success = success,
                FolderSelected = folderSelected,
                FolderPath = folderPath,
                DialogFound = true,
                DialogHandle = FormatHandle(dialogHandle),
                DialogTitle = GetWindowTextValue(dialogHandle),
                DialogClassName = dialogClassName,
                MethodUsed = string.Join("_THEN_", methodSteps),
                SelectionVerified = selectionVerified,
                SelectedTreeItem = selectedText,
                ConfirmSelection = confirmSelection,
                OkClicked = okClicked,
                DialogClosed = dialogClosed,
                ProcessId = processId,
                Scan = scan,
                Reason = reason,
                Notes = string.Join(" ", notes.Where(n => !string.IsNullOrWhiteSpace(n)))
            }, _jsonOptions)
        };
    }

    /*    private async Task<ToolCallResultDto> SelectFolderInDialogAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
        {
            var target = await ResolveTargetProcessAsync(request, cancellationToken);
            var folderPath = GetRequired(request, "folderPath");
            if (!Path.IsPathRooted(folderPath) || !Directory.Exists(folderPath))
                throw new InvalidOperationException($"Folder path does not exist: {folderPath}");

            var includeChildWindows = ParseBool(request.Arguments.TryGetValue("includeChildWindows", out var icw) ? icw : null, true);
            var captureScreenshot = ParseBool(request.Arguments.TryGetValue("captureScreenshot", out var cs) ? cs : null, true);
            var screenshotPath = request.Arguments.TryGetValue("screenshotPath", out var sp) ? sp : null;
            var maxChildren = ParseInt(request.Arguments.TryGetValue("maxChildren", out var mc) ? mc : null, 120);
            var waitAfterSetMs = ParseInt(request.Arguments.TryGetValue("waitAfterSetMs", out var ws) ? ws : null, 600);
            var waitAfterConfirmMs = ParseInt(request.Arguments.TryGetValue("waitAfterConfirmMs", out var wc) ? wc : null, 1000);
            var confirmSelection = ParseBool(request.Arguments.TryGetValue("confirmSelection", out var c) ? c : null, true);
            var rescanAfterAction = ParseBool(request.Arguments.TryGetValue("rescanAfterAction", out var rs) ? rs : null, true);

            IntPtr dialogHandle;
            if (request.Arguments.TryGetValue("handle", out var rawHandle) && !string.IsNullOrWhiteSpace(rawHandle))
            {
                dialogHandle = ParseHandle(rawHandle);
                EnsureHandleBelongsToProcess(dialogHandle, target.Process.Id);
            }
            else
            {
                dialogHandle = ResolveBestWindowForScan(target.Process);
            }

            if (dialogHandle == IntPtr.Zero)
                throw new InvalidOperationException("Could not resolve a dialog window for folder selection.");

            BringElementToFront(dialogHandle);
            _ = SendMessage(dialogHandle, BffmSetSelectionW, new IntPtr(1), folderPath);
            await Task.Delay(waitAfterSetMs, cancellationToken);

            var okClicked = false;
            if (confirmSelection)
            {
                var okButton = FindDialogOkButton(dialogHandle);
                if (okButton != IntPtr.Zero)
                {
                    PerformClick(okButton, "left", false);
                    okClicked = true;
                    await Task.Delay(waitAfterConfirmMs, cancellationToken);
                }
            }

            var scan = rescanAfterAction ? BuildScanResult(target.Process, target.StartedProcess, includeChildWindows, maxChildren, captureScreenshot, screenshotPath) : null;

            return new ToolCallResultDto
            {
                Success = true,
                ToolName = request.ToolName,
                Result = JsonSerializer.Serialize(new
                {
                    FolderSelected = true,
                    FolderPath = folderPath,
                    DialogHandle = FormatHandle(dialogHandle),
                    ConfirmSelection = confirmSelection,
                    OkClicked = okClicked,
                    ProcessId = target.Process.Id,
                    Scan = scan,
                    Notes = okClicked ? "Folder path selected and confirmed in dialog." : "Folder path selected in dialog without confirmation click."
                }, _jsonOptions)
            };
        }*/

    private static object CreateWindowTreeNode(IntPtr handle, int depth, int maxDepth, int maxChildrenPerNode)
    {
        var info = CreateWindowInfo(handle);
        var children = depth >= maxDepth
            ? Array.Empty<object>()
            : EnumerateChildWindows(handle)
                .Take(Math.Max(1, maxChildrenPerNode))
                .Select(child => CreateWindowTreeNode(child, depth + 1, maxDepth, maxChildrenPerNode))
                .ToArray();

        return new
        {
            info.Handle,
            info.Title,
            info.ClassName,
            info.Visible,
            info.Enabled,
            info.Left,
            info.Top,
            info.Width,
            info.Height,
            Depth = depth,
            ChildCount = children.Length,
            Children = children
        };
    }

    private static bool HasTargetSelector(ToolCallRequestDto request)
        => request.Arguments.ContainsKey("pid")
           || request.Arguments.ContainsKey("filePath")
           || request.Arguments.ContainsKey("windowTitleContains");

    private static async Task<IntPtr> WaitForBrowseForFolderDialogAsync(int? processId, string? titleContains, int timeoutMs, CancellationToken cancellationToken)
    {
        var stopAt = Environment.TickCount64 + Math.Max(250, timeoutMs);
        while (Environment.TickCount64 <= stopAt)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var handle = FindBrowseForFolderDialog(processId, titleContains);
            if (handle != IntPtr.Zero)
                return handle;

            await Task.Delay(150, cancellationToken);
        }

        return IntPtr.Zero;
    }

    private static IntPtr FindBrowseForFolderDialog(int? processId, string? titleContains)
    {
        var matches = new List<IntPtr>();
        EnumWindows((handle, _) =>
        {
            if (!IsWindowVisible(handle))
                return true;

            if (!GetClassNameValue(handle).Equals("#32770", StringComparison.OrdinalIgnoreCase))
                return true;

            if (processId.HasValue)
            {
                GetWindowThreadProcessId(handle, out var ownerPid);
                if (ownerPid != processId.Value)
                    return true;
            }

            var title = GetWindowTextValue(handle);
            if (!string.IsNullOrWhiteSpace(titleContains) && !title.Contains(titleContains, StringComparison.OrdinalIgnoreCase))
                return true;

            var hasTree = FindFirstChildByClass(handle, "SysTreeView32") != IntPtr.Zero;
            var hasOk = FindDialogOkButton(handle) != IntPtr.Zero;
            if (hasTree && hasOk)
                matches.Add(handle);

            return true;
        }, IntPtr.Zero);

        var foreground = GetForegroundWindow();
        var foregroundMatch = matches.FirstOrDefault(h => h == foreground || GetAncestor(foreground, GetRootAncestor) == h);
        return foregroundMatch != IntPtr.Zero ? foregroundMatch : matches.FirstOrDefault();
    }

    private static IntPtr FindFirstChildByClass(IntPtr parent, string className)
    {
        foreach (var child in EnumerateChildWindows(parent))
        {
            if (GetClassNameValue(child).Equals(className, StringComparison.OrdinalIgnoreCase))
                return child;
        }

        return IntPtr.Zero;
    }

    private static bool VerifyFolderSelectedByAutomation(IntPtr dialogHandle, string expectedFolderPath, out string selectedText)
    {
        selectedText = string.Empty;
        var dialog = TryGetAutomationElement(dialogHandle);
        if (dialog is null)
            return false;

        AutomationElement[] items;
        try
        {
            items = dialog.FindAllDescendants(cf => cf.ByControlType(ControlType.TreeItem));
        }
        catch
        {
            return false;
        }

        foreach (var item in items)
        {
            try
            {
                if (!item.Patterns.SelectionItem.TryGetPattern(out var selectionItemPattern))
                    continue;

                if (!selectionItemPattern.IsSelected.Value)
                    continue;

                selectedText = item.Name ?? string.Empty;
                return FolderNameMatchesExpected(selectedText, expectedFolderPath);
            }
            catch
            {
                // Ignore inaccessible shell tree items.
            }
        }

        return false;
    }

    private static bool TrySelectVisibleFolderTreeItem(IntPtr dialogHandle, string folderPath, out string note, out string selectedText)
    {
        selectedText = string.Empty;
        var expectedName = GetExpectedFolderDisplayName(folderPath);
        var dialog = TryGetAutomationElement(dialogHandle);
        if (dialog is null)
        {
            note = "UIA fallback failed: the dialog automation element could not be resolved.";
            return false;
        }

        AutomationElement[] items;
        try
        {
            items = dialog.FindAllDescendants(cf => cf.ByControlType(ControlType.TreeItem));
        }
        catch (Exception ex)
        {
            note = $"UIA fallback failed while reading tree items: {ex.Message}";
            return false;
        }

        var candidates = items
            .Where(i => !i.IsOffscreen)
            .Where(i => FolderNameMatchesExpected(i.Name ?? string.Empty, folderPath) || string.Equals(NormalizeFolderDisplayName(i.Name ?? string.Empty), NormalizeFolderDisplayName(expectedName), StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (candidates.Count == 0)
        {
            note = $"UIA fallback failed: no visible tree item matched '{expectedName}'.";
            return false;
        }

        var selected = candidates.OrderBy(i => (i.Name ?? string.Empty).Length).First();
        selectedText = selected.Name ?? string.Empty;
        try
        {
            if (selected.Patterns.ExpandCollapse.TryGetPattern(out var expandPattern)
                && expandPattern.ExpandCollapseState.Value == ExpandCollapseState.Collapsed)
            {
                expandPattern.Expand();
            }
        }
        catch
        {
            // Expansion is optional for the final item.
        }

        try
        {
            if (selected.Patterns.SelectionItem.TryGetPattern(out var selectionItemPattern))
            {
                selectionItemPattern.Select();
                note = $"UIA fallback selected visible tree item '{selectedText}'.";
                return true;
            }
        }
        catch
        {
            // Fall back to a real click below.
        }

        try
        {
            var rect = selected.BoundingRectangle;
            if (!rect.IsEmpty && rect.Width > 0 && rect.Height > 0)
            {
                SetCursorPos(rect.Left + Math.Max(1, rect.Width / 2), rect.Top + Math.Max(1, rect.Height / 2));
                MouseClick("left");
                note = $"UIA fallback clicked visible tree item '{selectedText}'.";
                return true;
            }
        }
        catch
        {
            // Report failure below.
        }

        note = $"UIA fallback found '{selectedText}' but could not select or click it.";
        return false;
    }

    private static bool FolderNameMatchesExpected(string actualTreeItemName, string expectedFolderPath)
    {
        var actual = NormalizeFolderDisplayName(actualTreeItemName);
        var expected = NormalizeFolderDisplayName(GetExpectedFolderDisplayName(expectedFolderPath));
        if (string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            return true;

        var root = Path.GetPathRoot(expectedFolderPath);
        if (!string.IsNullOrWhiteSpace(root))
        {
            var drive = root.TrimEnd('\\');
            if (drive.Length == 2 && drive[1] == ':')
                return actual.Contains(drive, StringComparison.OrdinalIgnoreCase) || actual.Contains($"({drive})", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    private static string GetExpectedFolderDisplayName(string folderPath)
    {
        var trimmed = folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        if (!string.IsNullOrWhiteSpace(name))
            return name;

        return Path.GetPathRoot(folderPath)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) ?? folderPath;
    }

    private static string NormalizeFolderDisplayName(string value)
        => (value ?? string.Empty).Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static bool TrySetBrowseForFolderSelection(Process process, IntPtr dialogHandle, string folderPath, out string note)
    {
        if (process.Id == Environment.ProcessId)
        {
            _ = SendMessage(dialogHandle, BffmSetSelectionW, new IntPtr(1), folderPath);
            note = "Folder selection message sent in-process with BFFM_SETSELECTIONW.";
            return true;
        }

        var processHandle = IntPtr.Zero;
        var remoteBuffer = IntPtr.Zero;
        try
        {
            var bytes = Encoding.Unicode.GetBytes(folderPath + "\0");
            processHandle = OpenProcess(ProcessVmOperation | ProcessVmWrite | ProcessVmRead | ProcessQueryInformation, false, process.Id);
            if (processHandle == IntPtr.Zero)
            {
                note = "OpenProcess failed for cross-process folder selection.";
                return false;
            }

            remoteBuffer = VirtualAllocEx(processHandle, IntPtr.Zero, (nuint)bytes.Length, MemCommit | MemReserve, PageReadWrite);
            if (remoteBuffer == IntPtr.Zero)
            {
                note = "VirtualAllocEx failed for cross-process folder selection.";
                return false;
            }

            if (!WriteProcessMemory(processHandle, remoteBuffer, bytes, bytes.Length, out var written) || written.ToInt64() < bytes.Length)
            {
                note = "WriteProcessMemory failed for cross-process folder selection.";
                return false;
            }

            var sendOk = SendMessageTimeout(dialogHandle, BffmSetSelectionW, new IntPtr(1), remoteBuffer, SendMessageTimeoutFlags.SmtoNormal | SendMessageTimeoutFlags.SmtoAbortIfHung, 3000, out _);
            note = sendOk != IntPtr.Zero
                ? "Folder selection sent cross-process with remote-memory BFFM_SETSELECTIONW."
                : "SendMessageTimeout failed for cross-process folder selection.";
            return sendOk != IntPtr.Zero;
        }
        finally
        {
            if (remoteBuffer != IntPtr.Zero && processHandle != IntPtr.Zero)
                _ = VirtualFreeEx(processHandle, remoteBuffer, nuint.Zero, MemRelease);
            if (processHandle != IntPtr.Zero)
                _ = CloseHandle(processHandle);
        }
    }

    private DesktopSnapshotDto BuildDesktopSnapshot(Process process, bool startedProcess, bool captureScreenshot, string? screenshotPath, int maxCandidates)
    {
        process.Refresh();
        var foreground = GetForegroundWindow();
        var topLevelWindows = EnumerateTopLevelWindowsForProcess(process.Id)
            .Select(h =>
            {
                var dto = ToDesktopWindowState(h);
                dto.IsForegroundWindow = h == foreground;
                dto.IsMainWindow = process.MainWindowHandle != IntPtr.Zero && h == process.MainWindowHandle;
                return dto;
            })
            .ToList();

        var activeHandle = ResolveBestWindowForScan(process);
        var activeWindow = activeHandle != IntPtr.Zero ? ToDesktopWindowState(activeHandle) : null;
        if (activeWindow is not null)
            activeWindow.IsForegroundWindow = activeHandle == foreground;

        var focus = TryGetFocusedElementForProcess(process.Id);
        var candidates = BuildAutomationCandidates(activeHandle, process.Id, Math.Max(1, maxCandidates));
        var shotPath = captureScreenshot && activeHandle != IntPtr.Zero ? CaptureWindowScreenshot(activeHandle, screenshotPath) : string.Empty;

        return new DesktopSnapshotDto
        {
            ProcessId = process.Id,
            ProcessName = SafeGetProcessName(process),
            StartedProcess = startedProcess,
            ScreenshotPath = shotPath,
            Mouse = new DesktopMouseStateDto { X = Cursor.Position.X, Y = Cursor.Position.Y },
            ActiveWindow = activeWindow,
            FocusedElement = focus,
            TopLevelWindows = topLevelWindows,
            CandidateElements = candidates,
            Notes = "Desktop snapshot combines window geometry, mouse/focus state, and automation candidates."
        };
    }

    private static DesktopWindowStateDto ToDesktopWindowState(IntPtr handle)
    {
        var info = CreateWindowInfo(handle);
        return new DesktopWindowStateDto
        {
            Handle = info.Handle,
            Title = info.Title,
            ClassName = info.ClassName,
            Visible = info.Visible,
            Enabled = info.Enabled,
            Left = info.Left,
            Top = info.Top,
            Width = info.Width,
            Height = info.Height
        };
    }

    private static List<DesktopElementStateDto> BuildAutomationCandidates(IntPtr rootHandle, int processId, int maxCandidates)
    {
        var result = new List<DesktopElementStateDto>();
        var root = rootHandle != IntPtr.Zero ? TryGetAutomationElement(rootHandle) : null;
        if (root is null) return result;

        AutomationElement[] descendants;
        try
        {
            descendants = root.FindAllDescendants();
        }
        catch
        {
            return result;
        }

        foreach (var descendant in descendants)
        {
            if (result.Count >= maxCandidates)
                break;

            if (!IsCandidateAutomationElement(descendant))
                continue;

            var dto = CreateDesktopElementState(descendant, processId);
            if (dto is not null)
                result.Add(dto);
        }

        return result;
    }

    private static bool IsCandidateAutomationElement(AutomationElement element)
    {
        try
        {
            var controlType = element.ControlType;
            if (element.Properties.IsKeyboardFocusable.ValueOrDefault)
                return true;

            return controlType == ControlType.Button
                || controlType == ControlType.Edit
                || controlType == ControlType.ComboBox
                || controlType == ControlType.List
                || controlType == ControlType.ListItem
                || controlType == ControlType.MenuItem
                || controlType == ControlType.TabItem
                || controlType == ControlType.CheckBox
                || controlType == ControlType.RadioButton
                || controlType == ControlType.TreeItem;
        }
        catch
        {
            return false;
        }
    }

    private static DesktopElementStateDto? TryGetFocusedElementForProcess(int processId)
    {
        try
        {
            var focused = SharedAutomation.Value.FocusedElement();
            return CreateDesktopElementState(focused, processId);
        }
        catch
        {
            return null;
        }
    }

    private static object BuildElementInteractionPlan(IntPtr handle)
    {
        var automation = TryGetAutomationElement(handle);
        var element = automation is null ? null : CreateDesktopElementState(automation, null);
        return new
        {
            Handle = FormatHandle(handle),
            AutomationAvailable = automation is not null,
            PreferredAction = element?.PreferredAction ?? InferPreferredActionFromClassName(GetClassNameValue(handle)),
            Element = element,
            Notes = automation is null
                ? "Automation element could not be resolved. Use geometry-aware click or keyboard fallback."
                : "Use the preferred structured action before mouse or SendKeys fallback."
        };
    }

    private static DesktopElementStateDto? TryHitTestElement(int processId, int x, int y)
    {
        try
        {
            var element = SharedAutomation.Value.FromPoint(new Point(x, y));
            return CreateDesktopElementState(element, processId);
        }
        catch
        {
            return null;
        }
    }

    private static bool IsExpectedFocusedHandle(int processId, IntPtr expectedFocusedHandle)
    {
        var focused = TryGetFocusedElementForProcess(processId);
        return focused is not null && string.Equals(focused.Handle, FormatHandle(expectedFocusedHandle), StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryInvokeAutomationElement(AutomationElement automation, bool doubleClick, out string strategy)
    {
        if (automation.Patterns.Invoke.TryGetPattern(out var invokePattern))
        {
            invokePattern.Invoke();
            if (doubleClick) invokePattern.Invoke();
            strategy = doubleClick ? "flaui-invoke-double" : "flaui-invoke";
            return true;
        }

        if (automation.Patterns.SelectionItem.TryGetPattern(out var selectionItemPattern))
        {
            selectionItemPattern.Select();
            if (doubleClick) selectionItemPattern.Select();
            strategy = doubleClick ? "flaui-selectionitem-double" : "flaui-selectionitem";
            return true;
        }

        if (automation.Patterns.Toggle.TryGetPattern(out var togglePattern))
        {
            togglePattern.Toggle();
            strategy = "flaui-toggle";
            return true;
        }

        strategy = "mouse";
        return false;
    }

    private static bool TrySelectWithAutomation(AutomationElement automation, ToolCallRequestDto request, int selectedIndex, out string strategy)
    {
        if (automation.Patterns.ExpandCollapse.TryGetPattern(out var expandPattern)
            && expandPattern.ExpandCollapseState.Value == ExpandCollapseState.Collapsed)
        {
            expandPattern.Expand();
        }

        var desiredText = request.Arguments.TryGetValue("text", out var txt) ? txt : null;
        try
        {
            var items = automation.FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem));
            if (items.Length > 0)
            {
                AutomationElement? choice = null;
                if (!string.IsNullOrWhiteSpace(desiredText))
                {
                    choice = items.FirstOrDefault(candidate => string.Equals(candidate.Name ?? string.Empty, desiredText, StringComparison.OrdinalIgnoreCase));
                }
                else if (selectedIndex >= 0 && selectedIndex < items.Length)
                {
                    choice = items[selectedIndex];
                }

                if (choice is not null && choice.Patterns.SelectionItem.TryGetPattern(out var selectionItemPattern))
                {
                    selectionItemPattern.Select();
                    strategy = "flaui-selectionitem";
                    return true;
                }
            }

            if (automation.ControlType == ControlType.ComboBox)
            {
                var combo = automation.AsComboBox();
                if (!string.IsNullOrWhiteSpace(desiredText))
                {
                    var selected = combo.Select(desiredText);
                    if (selected is not null)
                    {
                        strategy = "flaui-combobox-text";
                        return true;
                    }
                }
                else if (selectedIndex >= 0 && selectedIndex < combo.Items.Length)
                {
                    combo.Select(selectedIndex);
                    strategy = "flaui-combobox-index";
                    return true;
                }
            }
        }
        catch
        {
        }

        strategy = "win32-selection";
        return false;
    }

    private static AutomationElement? TryGetAutomationElement(IntPtr handle)
    {
        if (handle == IntPtr.Zero) return null;
        try { return SharedAutomation.Value.FromHandle(handle); } catch { return null; }
    }

    private static DesktopElementStateDto? CreateDesktopElementState(AutomationElement? element, int? expectedProcessId)
    {
        if (element is null) return null;
        try
        {
            var handle = element.Properties.NativeWindowHandle.ValueOrDefault;
            if (expectedProcessId.HasValue)
            {
                var pid = handle != IntPtr.Zero ? GetProcessIdFromHandle(handle) : element.Properties.ProcessId.ValueOrDefault;
                if (pid != 0 && pid != expectedProcessId.Value) return null;
            }

            var parent = SafeGetParent(element);
            var root = SafeGetTopLevelParent(element);
            var rect = element.BoundingRectangle;
            return new DesktopElementStateDto
            {
                Handle = FormatHandle(handle),
                ParentHandle = FormatHandle(parent?.Properties.NativeWindowHandle.ValueOrDefault ?? IntPtr.Zero),
                RootHandle = FormatHandle(root?.Properties.NativeWindowHandle.ValueOrDefault ?? IntPtr.Zero),
                Name = element.Name ?? string.Empty,
                Text = TryReadAutomationText(element),
                ClassName = !string.IsNullOrWhiteSpace(element.ClassName) ? element.ClassName : (handle != IntPtr.Zero ? GetClassNameValue(handle) : string.Empty),
                ControlType = element.ControlType.ToString() ?? string.Empty,
                AutomationId = element.AutomationId ?? string.Empty,
                IsVisible = !element.IsOffscreen,
                IsEnabled = element.IsEnabled,
                IsKeyboardFocusable = element.Properties.IsKeyboardFocusable.ValueOrDefault,
                IsFocused = element.Properties.HasKeyboardFocus.ValueOrDefault,
                IsOffscreen = element.IsOffscreen,
                SupportsInvoke = element.Patterns.Invoke.IsSupported,
                SupportsValue = element.Patterns.Value.IsSupported,
                SupportsSelectionItem = element.Patterns.SelectionItem.IsSupported,
                SupportsExpandCollapse = element.Patterns.ExpandCollapse.IsSupported,
                SupportsToggle = element.Patterns.Toggle.IsSupported,
                PreferredAction = ResolvePreferredAction(element, handle),
                Left = rect.IsEmpty ? 0 : rect.Left,
                Top = rect.IsEmpty ? 0 : rect.Top,
                Width = rect.IsEmpty ? 0 : Math.Max(0, rect.Width),
                Height = rect.IsEmpty ? 0 : Math.Max(0, rect.Height)
            };
        }
        catch
        {
            return null;
        }
    }

    private static AutomationElement? SafeGetParent(AutomationElement element)
    {
        try { return element.Parent; } catch { return null; }
    }

    private static AutomationElement? SafeGetTopLevelParent(AutomationElement element)
    {
        try
        {
            var current = element;
            var parent = current.Parent;
            while (parent is not null)
            {
                current = parent;
                parent = current.Parent;
            }
            return current;
        }
        catch
        {
            return element;
        }
    }

    private static string ResolvePreferredAction(AutomationElement element, IntPtr handle)
    {
        if (element.Patterns.Value.TryGetPattern(out var valuePattern) && !valuePattern.IsReadOnly.ValueOrDefault)
            return "SetApplicationElementText";
        if (element.Patterns.SelectionItem.IsSupported)
            return "SelectApplicationElementItem";
        if (element.Patterns.ExpandCollapse.IsSupported)
            return "SelectApplicationElementItem";
        if (element.Patterns.Invoke.IsSupported)
            return "ClickApplicationElement";
        if (element.Patterns.Toggle.IsSupported)
            return "ClickApplicationElement";
        return InferPreferredActionFromClassName(handle != IntPtr.Zero ? GetClassNameValue(handle) : element.ClassName ?? string.Empty);
    }

    private static string InferPreferredActionFromClassName(string className)
    {
        return className switch
        {
            "Edit" => "SetApplicationElementText",
            "ComboBox" => "SelectApplicationElementItem",
            "ListBox" => "SelectApplicationElementItem",
            "Button" => "ClickApplicationElement",
            _ => "ClickApplicationElement"
        };
    }

    private static string TryReadAutomationText(AutomationElement element)
    {
        try
        {
            if (element.Patterns.Value.TryGetPattern(out var valuePattern))
                return valuePattern.Value.Value ?? string.Empty;
            if (element.Patterns.Text.TryGetPattern(out var textPattern))
                return textPattern.DocumentRange.GetText(200) ?? string.Empty;
        }
        catch
        {
        }
        return element.Name ?? string.Empty;
    }

    private static int GetProcessIdFromHandle(IntPtr handle)
    {
        if (handle == IntPtr.Zero) return 0;
        GetWindowThreadProcessId(handle, out var processId);
        return processId;
    }

    private async Task<ResolvedTargetProcess> ResolveTargetProcessAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        var waitForWindowMs = ParseInt(request.Arguments.TryGetValue("waitForWindowMs", out var wf) ? wf : null, 5000);

        if (request.Arguments.TryGetValue("pid", out var rawPid) && int.TryParse(rawPid, out var pid) && pid > 0)
        {
            try
            {
                var processById = Process.GetProcessById(pid);
                await WaitForMainWindowAsync(processById, waitForWindowMs, cancellationToken);
                return new ResolvedTargetProcess(processById, false);
            }
            catch
            {
                // Fall through to other selectors when the PID is stale or inaccessible.
            }
        }

        request.Arguments.TryGetValue("filePath", out var filePath);
        var hasFilePath = !string.IsNullOrWhiteSpace(filePath);
        if (hasFilePath && (!Path.IsPathRooted(filePath!) || !File.Exists(filePath!)))
            throw new InvalidOperationException($"Program path does not exist: {filePath}");

        if (request.Arguments.TryGetValue("windowTitleContains", out var titlePart) && !string.IsNullOrWhiteSpace(titlePart))
        {
            var byWindow = FindProcessByWindowTitle(titlePart);
            if (byWindow is not null)
            {
                await WaitForMainWindowAsync(byWindow, waitForWindowMs, cancellationToken);
                return new ResolvedTargetProcess(byWindow, false);
            }

            if (!hasFilePath)
                throw new InvalidOperationException($"Could not find a visible window containing title fragment: {titlePart}");
        }

        if (!hasFilePath)
            throw new InvalidOperationException("Missing target selector. Provide pid, windowTitleContains, or filePath.");

        var launchIfNeeded = ParseBool(request.Arguments.TryGetValue("launchIfNeeded", out var launch) ? launch : null, true);
        request.Arguments.TryGetValue("arguments", out var arguments);
        request.Arguments.TryGetValue("workingDirectory", out var workingDirectory);

        var existing = FindProcessByExecutablePath(filePath!);
        if (existing is not null)
        {
            await WaitForMainWindowAsync(existing, waitForWindowMs, cancellationToken);
            return new ResolvedTargetProcess(existing, false);
        }

        if (!launchIfNeeded) throw new InvalidOperationException("Target process is not running and launchIfNeeded=false.");

        var started = StartGuiProcess(filePath!, arguments, workingDirectory);
        await WaitForMainWindowAsync(started, waitForWindowMs, cancellationToken);
        return new ResolvedTargetProcess(started, true);
    }

    private static Process StartGuiProcess(string filePath, string? arguments, string? workingDirectory)
        => Process.Start(new ProcessStartInfo(filePath, arguments ?? string.Empty)
        {
            UseShellExecute = true,
            WorkingDirectory = string.IsNullOrWhiteSpace(workingDirectory) ? Path.GetDirectoryName(filePath)! : workingDirectory
        }) ?? throw new InvalidOperationException("Failed to start process.");

    private ApplicationScanResultDto BuildScanResult(Process process, bool startedProcess, bool includeChildWindows, int maxChildren, bool captureScreenshot, string? screenshotPath)
    {
        process.Refresh();
        var topLevelHandles = EnumerateTopLevelWindowsForProcess(process.Id).ToList();
        var topLevelWindows = topLevelHandles.Select(CreateWindowInfo).ToList();
        ApplicationWindowInfoDto? mainWindow = process.MainWindowHandle != IntPtr.Zero ? CreateWindowInfo(process.MainWindowHandle) : topLevelWindows.FirstOrDefault();

        var activeHandle = ResolveBestWindowForScan(process);
        ApplicationWindowInfoDto? activeWindow = activeHandle != IntPtr.Zero ? CreateWindowInfo(activeHandle) : mainWindow;

        var childWindows = new List<ApplicationWindowInfoDto>();
        if (includeChildWindows && activeHandle != IntPtr.Zero)
        {
            childWindows = EnumerateChildWindows(activeHandle).Take(Math.Max(1, maxChildren)).Select(CreateWindowInfo).ToList();
        }

        var safeShotPath = string.Empty;
        if (captureScreenshot && activeWindow is not null && activeHandle != IntPtr.Zero && activeWindow.Width > 0 && activeWindow.Height > 0)
        {
            safeShotPath = CaptureWindowScreenshot(activeHandle, screenshotPath);
        }

        return new ApplicationScanResultDto
        {
            StartedProcess = startedProcess,
            ProcessId = process.Id,
            ProcessName = SafeGetProcessName(process),
            MainWindowTitle = mainWindow?.Title ?? string.Empty,
            ActiveWindowTitle = activeWindow?.Title ?? string.Empty,
            ScreenshotPath = safeShotPath,
            MainWindow = mainWindow,
            ActiveWindow = activeWindow,
            TopLevelWindows = topLevelWindows,
            ChildWindows = childWindows
        };
    }

    private static object BuildElementDetails(IntPtr handle, int maxItems)
    {
        var windowInfo = CreateWindowInfo(handle);
        var className = windowInfo.ClassName;
        var items = TryReadItems(handle, className, maxItems);
        return new
        {
            Handle = windowInfo.Handle,
            Title = windowInfo.Title,
            ClassName = className,
            Visible = windowInfo.Visible,
            Enabled = windowInfo.Enabled,
            Bounds = new { windowInfo.Left, windowInfo.Top, windowInfo.Width, windowInfo.Height },
            ParentHandle = FormatHandle(GetParent(handle)),
            RootHandle = FormatHandle(GetAncestor(handle, GetRootAncestor)),
            ItemCount = items.Count,
            Items = items
        };
    }

    private static int ResolveSelectionIndex(ToolCallRequestDto request, IntPtr handle, string className)
    {
        if (request.Arguments.TryGetValue("index", out var rawIndex) && int.TryParse(rawIndex, out var explicitIndex) && explicitIndex >= 0)
            return explicitIndex;

        if (request.Arguments.TryGetValue("text", out var text) && !string.IsNullOrWhiteSpace(text))
        {
            var items = TryReadItems(handle, className, 500);
            var foundIndex = items.FindIndex(i => string.Equals(i, text, StringComparison.OrdinalIgnoreCase));
            if (foundIndex >= 0) return foundIndex;
            throw new InvalidOperationException($"Could not find item text '{text}'.");
        }

        throw new InvalidOperationException("Provide either index or text for SelectApplicationElementItem.");
    }

    private static void ApplySelection(IntPtr handle, string className, int selectedIndex)
    {
        var normalizedClass = className?.Trim() ?? string.Empty;
        if (normalizedClass.Equals("ComboBox", StringComparison.OrdinalIgnoreCase))
        {
            _ = SendMessage(handle, CbSetCurSel, new IntPtr(selectedIndex), IntPtr.Zero);
            NotifyParentSelectionChanged(handle, ComboSelectionChangeCode);
            return;
        }

        if (normalizedClass.Equals("ListBox", StringComparison.OrdinalIgnoreCase))
        {
            _ = SendMessage(handle, LbSetCurSel, new IntPtr(selectedIndex), IntPtr.Zero);
            NotifyParentSelectionChanged(handle, ListSelectionChangeCode);
            return;
        }

        if (normalizedClass.Equals("SysTabControl32", StringComparison.OrdinalIgnoreCase))
        {
            _ = SendMessage(handle, TcmSetCurSel, new IntPtr(selectedIndex), IntPtr.Zero);
            NotifyParentSelectionChanged(handle, 0);
            return;
        }

        throw new InvalidOperationException($"Selection is not supported for class '{normalizedClass}'.");
    }

    private static void NotifyParentSelectionChanged(IntPtr handle, int notificationCode)
    {
        var parent = GetParent(handle);
        if (parent == IntPtr.Zero) return;
        var controlId = GetDlgCtrlID(handle);
        var wParam = MakeWParam(controlId, notificationCode);
        _ = SendMessage(parent, WmCommand, wParam, handle);
    }

    private static List<string> TryReadItems(IntPtr handle, string className, int maxItems)
    {
        var normalizedClass = className?.Trim() ?? string.Empty;
        return normalizedClass switch
        {
            "ComboBox" => ReadComboBoxItems(handle, maxItems),
            "ListBox" => ReadListBoxItems(handle, maxItems),
            _ => new List<string>()
        };
    }

    private static List<string> ReadComboBoxItems(IntPtr handle, int maxItems)
    {
        var count = SendMessage(handle, CbGetCount, IntPtr.Zero, IntPtr.Zero).ToInt32();
        if (count <= 0) return new List<string>();
        var result = new List<string>();
        for (var i = 0; i < Math.Min(count, maxItems); i++) result.Add(ReadComboBoxItemText(handle, i));
        return result;
    }

    private static string ReadComboBoxItemText(IntPtr handle, int index)
    {
        var len = SendMessage(handle, CbGetLbTextLen, new IntPtr(index), IntPtr.Zero).ToInt32();
        if (len < 0) return string.Empty;
        var sb = new StringBuilder(len + 2);
        _ = SendMessage(handle, CbGetLbText, new IntPtr(index), sb);
        return sb.ToString();
    }

    private static List<string> ReadListBoxItems(IntPtr handle, int maxItems)
    {
        var count = SendMessage(handle, LbGetCount, IntPtr.Zero, IntPtr.Zero).ToInt32();
        if (count <= 0) return new List<string>();
        var result = new List<string>();
        for (var i = 0; i < Math.Min(count, maxItems); i++) result.Add(ReadListBoxItemText(handle, i));
        return result;
    }

    private static string ReadListBoxItemText(IntPtr handle, int index)
    {
        var len = SendMessage(handle, LbGetTextLen, new IntPtr(index), IntPtr.Zero).ToInt32();
        if (len < 0) return string.Empty;
        var sb = new StringBuilder(len + 2);
        _ = SendMessage(handle, LbGetText, new IntPtr(index), sb);
        return sb.ToString();
    }

    private static void PerformClick(IntPtr handle, string mouseButton, bool doubleClick)
    {
        var className = GetClassNameValue(handle);
        if (className.Equals("Button", StringComparison.OrdinalIgnoreCase) && string.Equals(mouseButton, "left", StringComparison.OrdinalIgnoreCase))
        {
            _ = SendMessage(handle, BmClick, IntPtr.Zero, IntPtr.Zero);
            if (doubleClick) _ = SendMessage(handle, BmClick, IntPtr.Zero, IntPtr.Zero);
            return;
        }

        var rect = GetWindowRectangle(handle);
        var x = rect.Left + Math.Max(1, (rect.Right - rect.Left) / 2);
        var y = rect.Top + Math.Max(1, (rect.Bottom - rect.Top) / 2);
        SetCursorPos(x, y);
        MouseClick(mouseButton);
        if (doubleClick) MouseClick(mouseButton);
    }

    private static void MouseClick(string mouseButton)
    {
        if (string.Equals(mouseButton, "right", StringComparison.OrdinalIgnoreCase))
        {
            mouse_event(MouseEventfRightDown, 0, 0, 0, UIntPtr.Zero);
            mouse_event(MouseEventfRightUp, 0, 0, 0, UIntPtr.Zero);
            return;
        }

        mouse_event(MouseEventfLeftDown, 0, 0, 0, UIntPtr.Zero);
        mouse_event(MouseEventfLeftUp, 0, 0, 0, UIntPtr.Zero);
    }

    private static IntPtr ResolveBestWindowForScan(Process process)
    {
        process.Refresh();
        var foreground = GetForegroundWindow();
        if (foreground != IntPtr.Zero)
        {
            GetWindowThreadProcessId(foreground, out var foregroundPid);
            if (foregroundPid == process.Id && IsWindowVisible(foreground))
            {
                return foreground;
            }
        }

        if (process.MainWindowHandle != IntPtr.Zero && IsWindowVisible(process.MainWindowHandle))
        {
            return process.MainWindowHandle;
        }

        return EnumerateTopLevelWindowsForProcess(process.Id).FirstOrDefault();
    }

    private static IntPtr FindDialogOkButton(IntPtr dialogHandle)
    {
        foreach (var child in EnumerateChildWindows(dialogHandle))
        {
            var className = GetClassNameValue(child);
            if (!string.Equals(className, "Button", StringComparison.OrdinalIgnoreCase))
                continue;

            if (GetDlgCtrlID(child) == 1)
                return child;

            var title = GetWindowTextValue(child);
            if (string.Equals(title, "OK", StringComparison.OrdinalIgnoreCase))
                return child;
        }

        return IntPtr.Zero;
    }

    private static void EnsureHandleBelongsToProcess(IntPtr handle, int expectedProcessId)
    {
        if (handle == IntPtr.Zero) throw new InvalidOperationException("Window handle is invalid.");
        GetWindowThreadProcessId(handle, out var actualProcessId);
        if (actualProcessId != expectedProcessId)
            throw new InvalidOperationException($"Handle {FormatHandle(handle)} does not belong to process {expectedProcessId}.");
    }

    private static IntPtr ParseHandle(string value)
    {
        var text = value.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) text = text[2..];
        if (long.TryParse(text, System.Globalization.NumberStyles.HexNumber, null, out var hexValue)) return new IntPtr(hexValue);
        if (long.TryParse(text, out var decValue)) return new IntPtr(decValue);
        throw new InvalidOperationException($"Invalid handle value: {value}");
    }

    private static string FormatHandle(IntPtr handle) => handle == IntPtr.Zero ? string.Empty : $"0x{handle.ToInt64():X}";

    private static async Task WaitForMainWindowAsync(Process process, int waitForWindowMs, CancellationToken cancellationToken)
    {
        var stopAt = Environment.TickCount64 + Math.Max(250, waitForWindowMs);
        while (Environment.TickCount64 < stopAt)
        {
            cancellationToken.ThrowIfCancellationRequested();
            process.Refresh();
            if (process.HasExited) return;
            if (process.MainWindowHandle != IntPtr.Zero) return;
            await Task.Delay(150, cancellationToken);
        }
    }

    private static void ActivateMainWindow(Process process)
    {
        process.Refresh();
        if (process.MainWindowHandle != IntPtr.Zero) BringElementToFront(process.MainWindowHandle);
    }

    private static void BringElementToFront(IntPtr handle)
    {
        var root = GetAncestor(handle, GetRootAncestor);
        var toActivate = root != IntPtr.Zero ? root : handle;
        ShowWindow(toActivate, ShowWindowRestore);
        SetForegroundWindow(toActivate);
        SetFocus(handle);
    }

    private static Process? FindProcessByExecutablePath(string filePath)
    {
        var normalized = Path.GetFullPath(filePath);
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (process.HasExited) continue;
                var moduleName = process.MainModule?.FileName;
                if (!string.IsNullOrWhiteSpace(moduleName) && string.Equals(Path.GetFullPath(moduleName), normalized, StringComparison.OrdinalIgnoreCase)) return process;
            }
            catch
            {
            }
        }
        return null;
    }

    private static Process? FindProcessByWindowTitle(string titleFragment)
    {
        var fragment = titleFragment.Trim();
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (process.HasExited) continue;
                process.Refresh();
                if (process.MainWindowHandle == IntPtr.Zero) continue;
                if (process.MainWindowTitle.Contains(fragment, StringComparison.OrdinalIgnoreCase)) return process;
            }
            catch
            {
            }
        }
        return null;
    }

    private static IEnumerable<IntPtr> EnumerateTopLevelWindowsForProcess(int processId)
    {
        var list = new List<IntPtr>();
        EnumWindows((handle, _) =>
        {
            GetWindowThreadProcessId(handle, out var pid);
            if (pid == processId && IsWindowVisible(handle)) list.Add(handle);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    private static IEnumerable<IntPtr> EnumerateChildWindows(IntPtr parent)
    {
        var list = new List<IntPtr>();
        EnumChildWindows(parent, (handle, _) => { list.Add(handle); return true; }, IntPtr.Zero);
        return list;
    }

    private static ApplicationWindowInfoDto CreateWindowInfo(IntPtr handle)
    {
        var rect = GetWindowRectangle(handle);
        return new ApplicationWindowInfoDto
        {
            Handle = FormatHandle(handle),
            Title = GetWindowTextValue(handle),
            ClassName = GetClassNameValue(handle),
            Visible = IsWindowVisible(handle),
            Enabled = IsWindowEnabled(handle),
            Left = rect.Left,
            Top = rect.Top,
            Width = Math.Max(0, rect.Right - rect.Left),
            Height = Math.Max(0, rect.Bottom - rect.Top)
        };
    }

    private static string CaptureWindowScreenshot(IntPtr handle, string? screenshotPath)
    {
        var rect = GetWindowRectangle(handle);
        var width = Math.Max(1, rect.Right - rect.Left);
        var height = Math.Max(1, rect.Bottom - rect.Top);
        if (width <= 1 || height <= 1) return string.Empty;

        var path = string.IsNullOrWhiteSpace(screenshotPath) ? Path.Combine(Path.GetTempPath(), $"app_scan_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png") : screenshotPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var bitmap = new Bitmap(width, height);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen(rect.Left, rect.Top, 0, 0, new Size(width, height));
        }
        bitmap.Save(path, ImageFormat.Png);
        return path;
    }

    private static RECT GetWindowRectangle(IntPtr handle)
    {
        if (!GetWindowRect(handle, out var rect)) return default;
        return rect;
    }

    private static string GetWindowTextValue(IntPtr handle)
    {
        var sb = new StringBuilder(1024);
        _ = GetWindowText(handle, sb, sb.Capacity);
        return sb.ToString();
    }

    private static string GetClassNameValue(IntPtr handle)
    {
        var sb = new StringBuilder(512);
        _ = GetClassName(handle, sb, sb.Capacity);
        return sb.ToString();
    }

    private static string SafeGetProcessName(Process process)
    {
        try { return process.ProcessName; } catch { return string.Empty; }
    }

    private static string GetRequired(ToolCallRequestDto request, string key)
        => request.Arguments.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : throw new InvalidOperationException($"Missing required argument '{key}'.");

    private static bool ParseBool(string? value, bool fallback) => bool.TryParse(value, out var parsed) ? parsed : fallback;
    private static int ParseInt(string? value, int fallback) => int.TryParse(value, out var parsed) && parsed > 0 ? parsed : fallback;
    private static double ParseDouble(string? value, double fallback) => double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : fallback;
    private static IntPtr MakeWParam(int lowWord, int highWord) => new((highWord << 16) | (lowWord & 0xFFFF));

    private sealed record ResolvedTargetProcess(Process Process, bool StartedProcess);

    private const int ShowWindowRestore = 9;
    private const uint WmSetText = 0x000C;
    private const uint WmCommand = 0x0111;
    private const uint BmClick = 0x00F5;
    private const uint CbGetCount = 0x0146;
    private const uint CbGetLbText = 0x0148;
    private const uint CbGetLbTextLen = 0x0149;
    private const uint CbSetCurSel = 0x014E;
    private const uint LbGetCount = 0x018B;
    private const uint LbGetText = 0x0189;
    private const uint LbGetTextLen = 0x018A;
    private const uint LbSetCurSel = 0x0186;
    private const uint TcmSetCurSel = 0x130C;
    private const uint BffmSetSelectionW = 0x467;
    private const int ComboSelectionChangeCode = 1;
    private const uint ProcessVmOperation = 0x0008;
    private const uint ProcessVmRead = 0x0010;
    private const uint ProcessVmWrite = 0x0020;
    private const uint ProcessQueryInformation = 0x0400;
    private const uint MemCommit = 0x1000;
    private const uint MemReserve = 0x2000;
    private const uint MemRelease = 0x8000;
    private const uint PageReadWrite = 0x04;
    private const int ListSelectionChangeCode = 1;
    private const uint MouseEventfLeftDown = 0x0002;
    private const uint MouseEventfLeftUp = 0x0004;
    private const uint MouseEventfRightDown = 0x0008;
    private const uint MouseEventfRightUp = 0x0010;
    private const uint GetRootAncestor = 2;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder className, int maxCount);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int processId);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetParent(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hWnd, uint gaFlags);

    [DllImport("user32.dll")]
    private static extern int GetDlgCtrlID(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, string lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, StringBuilder lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, SendMessageTimeoutFlags fuFlags, uint uTimeout, out IntPtr lpdwResult);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint processAccess, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr VirtualAllocEx(IntPtr hProcess, IntPtr lpAddress, nuint dwSize, uint flAllocationType, uint flProtect);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, byte[] lpBuffer, int nSize, out IntPtr lpNumberOfBytesWritten);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualFreeEx(IntPtr hProcess, IntPtr lpAddress, nuint dwSize, uint dwFreeType);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [Flags]
    private enum SendMessageTimeoutFlags : uint
    {
        SmtoNormal = 0x0000,
        SmtoBlock = 0x0001,
        SmtoAbortIfHung = 0x0002,
        SmtoNotimeoutifnothung = 0x0008
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}
