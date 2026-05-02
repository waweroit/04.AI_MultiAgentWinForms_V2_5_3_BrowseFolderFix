using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using MultiAgentOllamaWinForms.Models;

namespace MultiAgentOllamaWinForms.Services;

public sealed class ScreenshotAnalysisService : IScreenshotAnalysisService
{
    private readonly AppConfig _config;
    private readonly HttpClient _httpClient;
    private readonly JsonSerializerOptions _jsonOptions = new() { PropertyNameCaseInsensitive = true, WriteIndented = true };

    public ScreenshotAnalysisService(AppConfig config)
    {
        _config = config;
        _httpClient = new HttpClient { Timeout = _config.AgentHttpTimeout };
    }

    public async Task<ScreenshotAnalysisResultDto?> AnalyzeAsync(string screenshotPath, string taskText, string executablePathHint, string agentName, string toolName, CancellationToken cancellationToken)
    {
        if (!CanAnalyzeVisualFile(screenshotPath)) return null;

        var prompt = BuildScreenshotPrompt(taskText, executablePathHint, agentName, toolName);
        return await AnalyzeVisualFileInternalAsync(screenshotPath, prompt, cancellationToken);
    }

    public async Task<ScreenshotAnalysisResultDto?> AnalyzeImageFileAsync(string imagePath, string taskText, string agentName, CancellationToken cancellationToken)
    {
        if (!CanAnalyzeVisualFile(imagePath)) return null;

        var prompt = BuildStandaloneImagePrompt(taskText, agentName);
        return await AnalyzeVisualFileInternalAsync(imagePath, prompt, cancellationToken);
    }

    private bool CanAnalyzeVisualFile(string path)
    {
        if (!_config.ScreenshotAnalysisEnabled) return false;
        if (string.Equals(_config.ScreenshotAnalysisProvider, "Disabled", StringComparison.OrdinalIgnoreCase)) return false;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
        return true;
    }

    private async Task<ScreenshotAnalysisResultDto> AnalyzeVisualFileInternalAsync(string filePath, string prompt, CancellationToken cancellationToken)
    {
        var encodedImage = EncodeImageForTransport(filePath);
        return string.Equals(_config.ScreenshotAnalysisProvider, "OllamaVision", StringComparison.OrdinalIgnoreCase)
            ? await AnalyzeWithOllamaAsync(filePath, prompt, encodedImage, cancellationToken)
            : await AnalyzeWithOpenAiCompatibleAsync(filePath, prompt, encodedImage, cancellationToken);
    }

    private async Task<ScreenshotAnalysisResultDto> AnalyzeWithOllamaAsync(string screenshotPath, string prompt, string base64Image, CancellationToken cancellationToken)
    {
        var url = _config.ScreenshotAnalysisBaseUrl.TrimEnd('/') + "/api/chat";
        var payload = new
        {
            model = _config.ScreenshotAnalysisModelName,
            stream = false,
            format = "json",
            messages = new[]
            {
                new
                {
                    role = "user",
                    content = prompt,
                    images = new[] { base64Image }
                }
            }
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        response.EnsureSuccessStatusCode();

        var content = ExtractOllamaContent(body);
        return BuildResult("OllamaVision", screenshotPath, content, body);
    }

    private async Task<ScreenshotAnalysisResultDto> AnalyzeWithOpenAiCompatibleAsync(string screenshotPath, string prompt, string base64Image, CancellationToken cancellationToken)
    {
        var url = _config.ScreenshotAnalysisBaseUrl.TrimEnd('/') + "/chat/completions";
        var payload = new
        {
            model = _config.ScreenshotAnalysisModelName,
            temperature = 0.1,
            messages = new object[]
            {
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "text", text = prompt },
                        new { type = "image_url", image_url = new { url = "data:image/jpeg;base64," + base64Image } }
                    }
                }
            }
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };

        if (!string.IsNullOrWhiteSpace(_config.ScreenshotAnalysisApiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _config.ScreenshotAnalysisApiKey);
        }

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        response.EnsureSuccessStatusCode();

        var content = ExtractOpenAiCompatibleContent(body);
        return BuildResult("OpenAICompatible", screenshotPath, content, body);
    }

    private ScreenshotAnalysisResultDto BuildResult(string provider, string screenshotPath, string content, string rawResponse)
    {
        var parsed = TryDeserialize(content) ?? new ScreenshotAnalysisWireDto
        {
            Summary = string.IsNullOrWhiteSpace(content) ? "No screenshot analysis content returned." : content
        };

        var combinedText = string.Join("\n",
            parsed.Summary ?? string.Empty,
            parsed.VisibleControlsSummary ?? string.Empty,
            parsed.SuggestedNextAction ?? string.Empty,
            parsed.Observations is null ? string.Empty : string.Join("\n", parsed.Observations));

        var success = !LooksLikeVisionAccessFailure(combinedText);

        return new ScreenshotAnalysisResultDto
        {
            Success = success,
            Provider = provider,
            Model = _config.ScreenshotAnalysisModelName,
            ScreenshotPath = screenshotPath,
            Summary = parsed.Summary,
            PrimaryWindowTitle = parsed.PrimaryWindowTitle,
            DialogTitle = parsed.DialogTitle,
            ModalDialogLikely = parsed.ModalDialogLikely,
            ErrorMessageLikely = parsed.ErrorMessageLikely,
            VisibleControlsSummary = parsed.VisibleControlsSummary,
            SuggestedNextAction = parsed.SuggestedNextAction,
            Observations = parsed.Observations ?? new List<string>(),
            RawResponse = rawResponse
        };
    }

    private ScreenshotAnalysisWireDto? TryDeserialize(string content)
    {
        if (string.IsNullOrWhiteSpace(content)) return null;
        try
        {
            return JsonSerializer.Deserialize<ScreenshotAnalysisWireDto>(ExtractJson(content), _jsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static string ExtractOllamaContent(string rawJson)
    {
        using var doc = JsonDocument.Parse(rawJson);
        if (doc.RootElement.TryGetProperty("message", out var message) && message.TryGetProperty("content", out var content))
        {
            return content.GetString() ?? string.Empty;
        }

        return string.Empty;
    }

    private static string ExtractOpenAiCompatibleContent(string rawJson)
    {
        using var doc = JsonDocument.Parse(rawJson);
        if (doc.RootElement.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array)
        {
            var first = choices.EnumerateArray().FirstOrDefault();
            if (first.ValueKind == JsonValueKind.Object && first.TryGetProperty("message", out var message) && message.TryGetProperty("content", out var content))
            {
                if (content.ValueKind == JsonValueKind.String)
                {
                    return content.GetString() ?? string.Empty;
                }

                if (content.ValueKind == JsonValueKind.Array)
                {
                    var sb = new StringBuilder();
                    foreach (var item in content.EnumerateArray())
                    {
                        if (item.TryGetProperty("text", out var text))
                        {
                            sb.Append(text.GetString());
                        }
                    }
                    return sb.ToString();
                }
            }
        }

        return string.Empty;
    }

    private static bool LooksLikeVisionAccessFailure(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return true;

        var value = text.ToLowerInvariant();

        return value.Contains("without direct image access")
            || value.Contains("unable to verify visual details")
            || value.Contains("unable to verify")
            || value.Contains("not accessible or provided")
            || value.Contains("not accessible")
            || value.Contains("not provided")
            || value.Contains("cannot be analyzed as it is not accessible")
            || value.Contains("without visual confirmation")
            || value.Contains("no visual confirmation")
            || value.Contains("image file not accessible")
            || value.Contains("no visual content available");
    }

    private string BuildScreenshotPrompt(string taskText, string executablePathHint, string agentName, string toolName)
    {
        return $$"""
Analyze this desktop application screenshot.

Context:
- Task: {{taskText}}
- Executable: {{executablePathHint}}
- Agent: {{agentName}}
- Tool: {{toolName}}

Focus on visible GUI state only. Do not invent hidden behavior.
Return strict JSON with this shape:
{
  "summary": "short concise summary",
  "primaryWindowTitle": "main visible window title or empty",
  "dialogTitle": "modal/dialog title or empty",
  "modalDialogLikely": false,
  "errorMessageLikely": false,
  "visibleControlsSummary": "brief summary of visible controls or visual state",
  "suggestedNextAction": "best next UI action based only on what is visible",
  "observations": ["obs1", "obs2"]
}
""";
    }

    private string BuildStandaloneImagePrompt(string taskText, string agentName)
    {
        return $$"""
Analyze this standalone image file.

Context:
- Task: {{taskText}}
- Agent: {{agentName}}

Describe only what is visually present in the image. Do not pretend to know hidden metadata, file origin, or off-screen context.
If something is uncertain, say so briefly in the summary or observations.
Return strict JSON with this shape:
{
  "summary": "what is visible in the image in 1-3 sentences",
  "primaryWindowTitle": "",
  "dialogTitle": "",
  "modalDialogLikely": false,
  "errorMessageLikely": false,
  "visibleControlsSummary": "main visible subjects, objects, scene, text, or layout",
  "suggestedNextAction": "optional follow-up inspection idea or empty",
  "observations": ["obs1", "obs2"]
}
""";
    }

    private string EncodeImageForTransport(string screenshotPath)
    {
        using var image = Image.FromFile(screenshotPath);
        var resized = ResizePreservingAspect(image, _config.ScreenshotAnalysisMaxImageWidth);
        using var ms = new MemoryStream();
        var jpegCodec = ImageCodecInfo.GetImageEncoders().FirstOrDefault(x => x.MimeType == "image/jpeg");
        if (jpegCodec is null)
        {
            resized.Save(ms, ImageFormat.Jpeg);
        }
        else
        {
            using var encoderParams = new EncoderParameters(1);
            encoderParams.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, Math.Clamp(_config.ScreenshotAnalysisJpegQuality, 40, 100));
            resized.Save(ms, jpegCodec, encoderParams);
        }

        return Convert.ToBase64String(ms.ToArray());
    }

    private static Bitmap ResizePreservingAspect(Image image, int maxWidth)
    {
        if (image.Width <= maxWidth)
        {
            return new Bitmap(image);
        }

        var ratio = (double)maxWidth / image.Width;
        var width = maxWidth;
        var height = Math.Max(1, (int)Math.Round(image.Height * ratio));
        var bitmap = new Bitmap(width, height);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        graphics.DrawImage(image, 0, 0, width, height);
        return bitmap;
    }

    private static string ExtractJson(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        try
        {
            var node = JsonNode.Parse(text);
            return node?.ToJsonString() ?? text;
        }
        catch
        {
            var firstBrace = text.IndexOf('{');
            var lastBrace = text.LastIndexOf('}');
            return firstBrace >= 0 && lastBrace > firstBrace ? text[firstBrace..(lastBrace + 1)] : text;
        }
    }
}
