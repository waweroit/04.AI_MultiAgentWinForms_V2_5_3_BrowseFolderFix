using System;
using System.Web;
using MultiAgentOllamaWinForms.AI;

namespace MultiAgentOllamaWinForms;

public sealed class AppConfig
{
    public AiProviderKind AgentProvider { get; set; } = AiProviderKind.Ollama;
    public string AgentBaseUrl { get; set; } = "http://78.9.232.15:11434";
    public string AgentModelName { get; set; } = "qwen3:14b";
    public string AgentApiKey { get; set; } = string.Empty;
    public TimeSpan AgentHttpTimeout { get; set; } = TimeSpan.FromMinutes(15);
    public int OpenAiMaxRetries { get; set; } = 4;
    public int OpenAiRetryBaseDelayMs { get; set; } = 5500;

    public string OllamaBaseUrl { get; set; } = "http://78.9.232.15:11434";
    public string OllamaModelName { get; set; } = "qwen3:8b";
    public string OpenAiBaseUrl { get; set; } = "https://api.openai.com/v1";
    public string OpenAiModelName { get; set; } = "gpt-5.4-mini";
    public string OpenAiApiKey { get; set; } = "sk-proj-XXXXXXXXXXXXXXXXX";

    public int MaxAttempts { get; set; } = 50;
    public int WebAgentMaxTurns { get; set; } = 18;
    public int ExecutorMaxTurns { get; set; } = 10;
    public int CoderMaxTurns { get; set; } = 10;
    public int WindowsNavigatorMaxTurns { get; set; } = 8;
    public int TesterMaxTurns { get; set; } = 5;
    public int VerifierMaxTurns { get; set; } = 10;
    public int KnowledgeHintsPerAgent { get; set; } = 100;
    public bool ShowDebugLogsByDefault { get; set; } = true;
    public string AgentKnowledgeDirectoryName { get; set; } = "AgentKnowledge";
    public string WorklogDirectoryName { get; set; } = "AgentWorklog";

    public static string AgentDirecory => "Agents";
    public string PlannerPromptTemplate { get; set; } = Path.Combine(AppContext.BaseDirectory, AgentDirecory, "planner_prompt.txt");
    public string WebAgentPromptTemplate { get; set; } = Path.Combine(AppContext.BaseDirectory, AgentDirecory, "web_agent_prompt.txt");
    public string ExecutorPromptTemplate { get; set; } = Path.Combine(AppContext.BaseDirectory, AgentDirecory, "executor_prompt.txt");
    public string CoderPromptTemplate { get; set; } = Path.Combine(AppContext.BaseDirectory, AgentDirecory, "coder_prompt.txt");
    public string WindowsNavigatorPromptTemplate { get; set; } = Path.Combine(AppContext.BaseDirectory, AgentDirecory, "windows_navigator_prompt.txt");
    public string TesterPromptTemplate { get; set; } = Path.Combine(AppContext.BaseDirectory, AgentDirecory, "tester_prompt.txt");
    public string VerifierPromptTemplate { get; set; } = Path.Combine(AppContext.BaseDirectory, AgentDirecory, "verifier_prompt.txt");


    public bool EnableMixedAdaptiveRouting { get; set; } = true;
    public bool EnableMixedFallbackEscalation { get; set; } = true;
    public int MaxInlinePowerShellLength { get; set; } = 4000;
    public int MaxInlineCommandLength { get; set; } = 3000;

    public bool ScreenshotAnalysisEnabled { get; set; } = true;
    public string ScreenshotAnalysisProvider { get; set; } = "OllamaVision"; // Disabled | OllamaVision | OpenAICompatible
    public string ScreenshotAnalysisBaseUrl { get; set; } = "http://78.9.232.15:11434";
    public string ScreenshotAnalysisApiKey { get; set; } = string.Empty;
    public string ScreenshotAnalysisModelName { get; set; } = "qwen3-vl:8b";
    public int ScreenshotAnalysisRecentEntriesPerAgent { get; set; } = 4;
    public int ScreenshotAnalysisMaxImageWidth { get; set; } = 1440;
    public int ScreenshotAnalysisJpegQuality { get; set; } = 85;
    public bool ScreenshotAnalyzeOnScan { get; set; } = true;
    public bool ScreenshotAnalyzeOnInteractiveChange { get; set; } = true;
}
