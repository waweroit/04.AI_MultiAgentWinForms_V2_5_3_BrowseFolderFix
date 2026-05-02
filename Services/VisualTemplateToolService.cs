using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using MultiAgentOllamaWinForms.Models;
using OpenCvSharp;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace MultiAgentOllamaWinForms.Services;

public sealed class VisualTemplateToolService : IVisualTemplateToolService
{
    private const double DefaultThreshold = 0.85;
    private const double AmbiguityDelta = 0.03;
    private readonly string _defaultCsvPath;

    public VisualTemplateToolService(string? defaultCsvPath = null)
    {
        _defaultCsvPath = defaultCsvPath?.Trim() ?? string.Empty;
    }

    public Task<ToolCallResultDto> ExecuteAsync(ToolCallRequestDto request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult(request.ToolName switch
        {
            "LoadPictureTemplates" => LoadPictureTemplates(request),
            "FindTemplateOnScreen" => FindTemplateOnScreen(request, click: false),
            "ClickTemplateOnScreen" => FindTemplateOnScreen(request, click: true),
            _ => new ToolCallResultDto { Success = false, ToolName = request.ToolName, Result = "Unknown visual template tool." }
        });
    }

    private ToolCallResultDto LoadPictureTemplates(ToolCallRequestDto request)
    {
        var csvPath = GetCsvPath(request);
        if (string.IsNullOrWhiteSpace(csvPath))
        {
            return Failure(request.ToolName, "Picture template CSV path is empty. Select PictureTemplate.csv in the WinForms UI or pass csvPath explicitly.");
        }

        var templates = ParseTemplates(csvPath, out var error);
        if (!string.IsNullOrWhiteSpace(error))
        {
            return Failure(request.ToolName, error);
        }

        return new ToolCallResultDto
        {
            Success = true,
            ToolName = request.ToolName,
            Result = JsonSerializer.Serialize(new
            {
                CsvPath = csvPath,
                Count = templates.Count,
                Templates = templates.Select(t => new { t.Name, t.TemplatePath, t.Threshold })
            }, JsonOptions())
        };
    }

    private ToolCallResultDto FindTemplateOnScreen(ToolCallRequestDto request, bool click)
    {
        var csvPath = GetCsvPath(request);
        var templateName = GetArg(request, "templateName", "name", "buttonName");
        var thresholdOverride = ParseDoubleOrNull(GetArg(request, "threshold", "minConfidence"));

        if (string.IsNullOrWhiteSpace(csvPath))
        {
            return Failure(request.ToolName, "Picture template CSV path is empty. Select PictureTemplate.csv in the WinForms UI or pass csvPath explicitly.");
        }

        if (string.IsNullOrWhiteSpace(templateName))
        {
            return Failure(request.ToolName, "templateName/name/buttonName argument is empty.");
        }

        var templates = ParseTemplates(csvPath, out var error);
        if (!string.IsNullOrWhiteSpace(error))
        {
            return Failure(request.ToolName, error);
        }

        var template = templates.FirstOrDefault(t => string.Equals(t.Name, templateName, StringComparison.OrdinalIgnoreCase));
        if (template is null)
        {
            return Failure(request.ToolName, $"Template '{templateName}' was not found in CSV. Available={string.Join(", ", templates.Select(t => t.Name))}");
        }

        var threshold = thresholdOverride ?? template.Threshold;
        var result = MatchTemplate(template.Name, template.TemplatePath, threshold);

        if (click && result.Found)
        {
            var mouseButton = GetArg(request, "mouseButton");
            var doubleClick = ParseBool(GetArg(request, "doubleClick"));
            result.Clicked = ClickAt(result.CenterX, result.CenterY, mouseButton, doubleClick, out var clickError);
            if (!result.Clicked)
            {
                result.Error = clickError;
            }
        }

        return new ToolCallResultDto
        {
            Success = result.Found && (!click || result.Clicked),
            ToolName = request.ToolName,
            Result = JsonSerializer.Serialize(result, JsonOptions())
        };
    }

    private VisualTemplateMatchDto MatchTemplate(string name, string templatePath, double threshold)
    {
        var result = new VisualTemplateMatchDto
        {
            Name = name,
            TemplatePath = templatePath,
            Threshold = threshold
        };

        try
        {
            if (string.IsNullOrWhiteSpace(templatePath) || !File.Exists(templatePath))
            {
                result.Error = $"Template file does not exist: {templatePath}";
                return result;
            }

            using var screenshot = CaptureVirtualScreen(out var bounds);
            using var screenMat = BitmapToMat(screenshot);
            using var templateMat = Cv2.ImRead(templatePath, ImreadModes.Color);

            if (screenMat.Empty())
            {
                result.Error = "Screen capture could not be converted to OpenCV Mat.";
                return result;
            }

            if (templateMat.Empty())
            {
                result.Error = $"Template image could not be loaded: {templatePath}";
                return result;
            }

            if (templateMat.Width > screenMat.Width || templateMat.Height > screenMat.Height)
            {
                result.Error = "Template image is larger than the virtual-screen screenshot.";
                return result;
            }

            using var matchResult = new Mat();
            Cv2.MatchTemplate(screenMat, templateMat, matchResult, TemplateMatchModes.CCoeffNormed);
            Cv2.MinMaxLoc(matchResult, out _, out var maxVal, out _, out OpenCvSharp.Point maxLoc);

            var secondBest = FindSecondBestConfidence(matchResult, maxLoc, templateMat.Width, templateMat.Height);
            result.Confidence = maxVal;
            result.SecondBestConfidence = secondBest;
            result.AmbiguousMatch = maxVal >= threshold && secondBest >= threshold && Math.Abs(maxVal - secondBest) < AmbiguityDelta;
            result.X = bounds.Left + maxLoc.X;
            result.Y = bounds.Top + maxLoc.Y;
            result.Width = templateMat.Width;
            result.Height = templateMat.Height;
            result.CenterX = result.X + result.Width / 2;
            result.CenterY = result.Y + result.Height / 2;
            result.Found = maxVal >= threshold;

            if (!result.Found)
            {
                result.Error = $"Template '{name}' not found on any screen. Confidence={maxVal:0.000}; Threshold={threshold:0.000}.";
            }
            else if (result.AmbiguousMatch)
            {
                result.Error = $"Template '{name}' was found but match is ambiguous. Best={maxVal:0.000}; SecondBest={secondBest:0.000}.";
            }

            return result;
        }
        catch (OpenCvSharpException ex)
        {
            result.Error = $"OpenCV error: {ex.Message}";
            return result;
        }
        catch (Exception ex)
        {
            result.Error = $"Unexpected visual-template error: {ex.Message}";
            return result;
        }
    }

    private static double FindSecondBestConfidence(Mat matchResult, OpenCvSharp.Point bestLocation, int templateWidth, int templateHeight)
    {
        using var clone = matchResult.Clone();
        var left = Math.Max(0, bestLocation.X - templateWidth / 2);
        var top = Math.Max(0, bestLocation.Y - templateHeight / 2);
        var right = Math.Min(clone.Width, bestLocation.X + templateWidth / 2);
        var bottom = Math.Min(clone.Height, bestLocation.Y + templateHeight / 2);
        var width = Math.Max(0, right - left);
        var height = Math.Max(0, bottom - top);

        if (width > 0 && height > 0)
        {
            using var roi = new Mat(clone, new OpenCvSharp.Rect(left, top, width, height));
            roi.SetTo(new Scalar(-1.0));
        }

        Cv2.MinMaxLoc(clone, out _, out var secondBest, out _, out _);
        return secondBest;
    }

    private static Bitmap CaptureVirtualScreen(out Rectangle bounds)
    {
        bounds = SystemInformation.VirtualScreen;
        var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format24bppRgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
        return bitmap;
    }

    private static Mat BitmapToMat(Bitmap bitmap)
    {
        using var ms = new MemoryStream();
        bitmap.Save(ms, ImageFormat.Bmp);
        return Cv2.ImDecode(ms.ToArray(), ImreadModes.Color);
    }

    private static bool ClickAt(int x, int y, string mouseButton, bool doubleClick, out string error)
    {
        error = string.Empty;
        if (!SetCursorPos(x, y))
        {
            error = $"SetCursorPos failed for X={x}, Y={y}.";
            return false;
        }

        var normalized = string.IsNullOrWhiteSpace(mouseButton) ? "left" : mouseButton.Trim().ToLowerInvariant();
        var down = normalized == "right" ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_LEFTDOWN;
        var up = normalized == "right" ? MOUSEEVENTF_RIGHTUP : MOUSEEVENTF_LEFTUP;

        DoClick(down, up);
        if (doubleClick)
        {
            Thread.Sleep(80);
            DoClick(down, up);
        }

        return true;
    }

    private static void DoClick(uint down, uint up)
    {
        mouse_event(down, 0, 0, 0, UIntPtr.Zero);
        mouse_event(up, 0, 0, 0, UIntPtr.Zero);
    }

    private string GetCsvPath(ToolCallRequestDto request)
    {
        var fromArgs = GetArg(request, "csvPath", "pictureTemplateCsvPath", "path");
        return string.IsNullOrWhiteSpace(fromArgs) ? _defaultCsvPath : fromArgs.Trim();
    }

    private static List<PictureTemplateRecord> ParseTemplates(string csvPath, out string error)
    {
        error = string.Empty;
        var records = new List<PictureTemplateRecord>();

        if (!File.Exists(csvPath))
        {
            error = $"Picture template CSV does not exist: {csvPath}";
            return records;
        }

        var lines = File.ReadAllLines(csvPath, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true));
        var lineNumber = 0;
        foreach (var rawLine in lines)
        {
            lineNumber++;
            var line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#", StringComparison.Ordinal))
            {
                continue;
            }

            var parts = line.Split(';').Select(p => p.Trim().Trim('"')).ToArray();
            if (parts.Length < 2)
            {
                error = $"Invalid CSV line {lineNumber}. Expected: Name;TemplatePath;Threshold";
                return records;
            }

            if (lineNumber == 1 && parts[0].Equals("Name", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var name = parts[0];
            var templatePath = parts[1];
            var threshold = parts.Length >= 3 && !string.IsNullOrWhiteSpace(parts[2])
                ? ParseDoubleOrDefault(parts[2], DefaultThreshold)
                : DefaultThreshold;

            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(templatePath))
            {
                error = $"Invalid CSV line {lineNumber}. Name and TemplatePath are required.";
                return records;
            }

            records.Add(new PictureTemplateRecord(name, templatePath, threshold));
        }

        if (records.Count == 0)
        {
            error = "Picture template CSV contains no template records.";
        }

        return records;
    }

    private static string GetArg(ToolCallRequestDto request, params string[] names)
    {
        foreach (var name in names)
        {
            if (request.Arguments.TryGetValue(name, out var value))
            {
                return value ?? string.Empty;
            }
        }

        return string.Empty;
    }

    private static double? ParseDoubleOrNull(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
    }

    private static double ParseDoubleOrDefault(string value, double fallback)
    {
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : fallback;
    }

    private static bool ParseBool(string value)
    {
        return value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1" || value.Equals("yes", StringComparison.OrdinalIgnoreCase);
    }

    private static ToolCallResultDto Failure(string toolName, string message)
    {
        return new ToolCallResultDto
        {
            Success = false,
            ToolName = toolName,
            Result = JsonSerializer.Serialize(new { Found = false, Error = message }, JsonOptions())
        };
    }

    private static JsonSerializerOptions JsonOptions() => new() { WriteIndented = false };

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetCursorPos(int X, int Y);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);

    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;

    private sealed record PictureTemplateRecord(string Name, string TemplatePath, double Threshold);
}
