using System.Threading;
using System.Threading.Tasks;
using MultiAgentOllamaWinForms.Models;

namespace MultiAgentOllamaWinForms.Services;

public interface IScreenshotAnalysisService
{
    Task<ScreenshotAnalysisResultDto?> AnalyzeAsync(string screenshotPath, string taskText, string executablePathHint, string agentName, string toolName, CancellationToken cancellationToken);
    Task<ScreenshotAnalysisResultDto?> AnalyzeImageFileAsync(string imagePath, string taskText, string agentName, CancellationToken cancellationToken);
}
