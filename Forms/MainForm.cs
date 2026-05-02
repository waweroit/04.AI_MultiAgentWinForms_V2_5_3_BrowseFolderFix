using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MultiAgentOllamaWinForms.AI;
using MultiAgentOllamaWinForms.Agents;
using MultiAgentOllamaWinForms.Logging;
using MultiAgentOllamaWinForms.Models;
using MultiAgentOllamaWinForms.Orchestration;
using MultiAgentOllamaWinForms.Services;

namespace MultiAgentOllamaWinForms.Forms;

public sealed class MainForm : Form
{
    private readonly TextBox _taskTextBox = new() { Multiline = true, Dock = DockStyle.Top, Height = 100, ScrollBars = ScrollBars.Vertical };
    private readonly TextBox _workspaceTextBox = new() { Dock = DockStyle.Top, Text = @"C:\" };
    private readonly TextBox _pictureTemplateCsvTextBox = new() { Dock = DockStyle.Top };
    private readonly Button _browsePictureTemplateCsvButton = new() { Dock = DockStyle.Top, Text = "Browse PictureTemplate.csv" };

    private readonly ComboBox _agentProviderCombo = new() { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };

    private readonly TextBox _ollamaBaseUrlTextBox = new() { Dock = DockStyle.Top };
    private readonly TextBox _ollamaModelTextBox = new() { Dock = DockStyle.Top };

    private readonly TextBox _openAiBaseUrlTextBox = new() { Dock = DockStyle.Top };
    private readonly TextBox _openAiModelTextBox = new() { Dock = DockStyle.Top };
    private readonly TextBox _openAiApiKeyTextBox = new() { Dock = DockStyle.Top, UseSystemPasswordChar = true };

    private readonly ComboBox _visionProviderCombo = new() { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _visionBaseUrlTextBox = new() { Dock = DockStyle.Top };
    private readonly TextBox _visionModelTextBox = new() { Dock = DockStyle.Top };
    private readonly TextBox _visionApiKeyTextBox = new() { Dock = DockStyle.Top, UseSystemPasswordChar = true };

    private readonly Button _runButton = new() { Dock = DockStyle.Top, Text = "Run" };
    private readonly Button _cancelButton = new() { Dock = DockStyle.Top, Text = "Cancel", Enabled = false };
    private readonly CheckBox _showDebugCheckBox = new() { Dock = DockStyle.Top, Text = "Pokaż debug", Checked = true };
    private readonly TextBox _logTextBox = new() { Multiline = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Both, ReadOnly = true };
    private readonly AppConfig _config = new();
    private readonly AppLogger _logger = new();
    private CancellationTokenSource? _cts;

    public MainForm()
    {
        Text = "MultiAgentWinForms V2.3 - Browser Automation + Reflection + Injection";
        Width = 1280;
        Height = 1080;

        _agentProviderCombo.Items.AddRange([AiProviderKind.Ollama, AiProviderKind.OpenAI, AiProviderKind.Mixed]);
        _agentProviderCombo.SelectedItem = _config.AgentProvider;
        _agentProviderCombo.SelectedIndexChanged += (_, _) => ApplyProviderDefaultsAndUiState();

        _ollamaBaseUrlTextBox.Text = _config.OllamaBaseUrl;
        _ollamaModelTextBox.Text = _config.OllamaModelName;
        _openAiBaseUrlTextBox.Text = _config.OpenAiBaseUrl;
        _openAiModelTextBox.Text = _config.OpenAiModelName;
        _openAiApiKeyTextBox.Text = _config.OpenAiApiKey;

        _visionProviderCombo.Items.AddRange(["Disabled", "OllamaVision", "OpenAICompatible"]);
        _visionProviderCombo.SelectedItem = _config.ScreenshotAnalysisProvider;
        _visionBaseUrlTextBox.Text = _config.ScreenshotAnalysisBaseUrl;
        _visionModelTextBox.Text = _config.ScreenshotAnalysisModelName;
        _visionApiKeyTextBox.Text = _config.ScreenshotAnalysisApiKey;

        Controls.Add(_logTextBox);
        Controls.Add(_showDebugCheckBox);
        Controls.Add(_cancelButton);
        Controls.Add(_runButton);

        Controls.Add(new Label { Dock = DockStyle.Top, Text = "Screenshot analyzer API key" });
        Controls.Add(_visionApiKeyTextBox);
        Controls.Add(new Label { Dock = DockStyle.Top, Text = "Screenshot analyzer model" });
        Controls.Add(_visionModelTextBox);
        Controls.Add(new Label { Dock = DockStyle.Top, Text = "Screenshot analyzer base URL" });
        Controls.Add(_visionBaseUrlTextBox);
        Controls.Add(new Label { Dock = DockStyle.Top, Text = "Screenshot analyzer provider" });
        Controls.Add(_visionProviderCombo);

        Controls.Add(new Label { Dock = DockStyle.Top, Text = "OpenAI API key" });
        Controls.Add(_openAiApiKeyTextBox);
        Controls.Add(new Label { Dock = DockStyle.Top, Text = "OpenAI model" });
        Controls.Add(_openAiModelTextBox);
        Controls.Add(new Label { Dock = DockStyle.Top, Text = "OpenAI base URL" });
        Controls.Add(_openAiBaseUrlTextBox);

        Controls.Add(new Label { Dock = DockStyle.Top, Text = "Ollama model" });
        Controls.Add(_ollamaModelTextBox);
        Controls.Add(new Label { Dock = DockStyle.Top, Text = "Ollama base URL" });
        Controls.Add(_ollamaBaseUrlTextBox);
        Controls.Add(new Label { Dock = DockStyle.Top, Text = "Agent provider (Ollama / OpenAI / Mixed)" });
        Controls.Add(_agentProviderCombo);

        Controls.Add(_workspaceTextBox);
        Controls.Add(new Label { Dock = DockStyle.Top, Text = "PictureTemplate.csv path (optional)" });
        Controls.Add(_pictureTemplateCsvTextBox);
        Controls.Add(_browsePictureTemplateCsvButton);
        Controls.Add(_taskTextBox);

        _taskTextBox.Text = @"przetestuj program C:\Temp\MyApp\MyApp.exe, zweryfikuj GUI i przygotuj raport";
        _showDebugCheckBox.Checked = _config.ShowDebugLogsByDefault;
        _logger.MessageLogged += OnLogged;
        _browsePictureTemplateCsvButton.Click += (_, _) => BrowsePictureTemplateCsv();
        _runButton.Click += async (_, _) => await RunAsync();
        _cancelButton.Click += (_, _) => _cts?.Cancel();
        ApplyProviderDefaultsAndUiState();
    }

    private void BrowsePictureTemplateCsv()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Select PictureTemplate.csv",
            Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _pictureTemplateCsvTextBox.Text = dialog.FileName;
        }
    }

    private void ApplyProviderDefaultsAndUiState()
    {
        var provider = _agentProviderCombo.SelectedItem is AiProviderKind selected ? selected : AiProviderKind.Ollama;

        if (string.IsNullOrWhiteSpace(_ollamaBaseUrlTextBox.Text) || _ollamaBaseUrlTextBox.Text.Contains("api.openai.com", StringComparison.OrdinalIgnoreCase))
        {
            _ollamaBaseUrlTextBox.Text = "http://localhost:11434";
        }

        if (string.IsNullOrWhiteSpace(_ollamaModelTextBox.Text) || _ollamaModelTextBox.Text.StartsWith("gpt-", StringComparison.OrdinalIgnoreCase))
        {
            _ollamaModelTextBox.Text = "qwen3:14b";
        }

        if (string.IsNullOrWhiteSpace(_openAiBaseUrlTextBox.Text) || _openAiBaseUrlTextBox.Text.Contains("11434", StringComparison.OrdinalIgnoreCase))
        {
            _openAiBaseUrlTextBox.Text = "https://api.openai.com/v1";
        }

        if (string.IsNullOrWhiteSpace(_openAiModelTextBox.Text) || _openAiModelTextBox.Text.Contains("qwen", StringComparison.OrdinalIgnoreCase) || _openAiModelTextBox.Text.Contains("deepseek", StringComparison.OrdinalIgnoreCase))
        {
            _openAiModelTextBox.Text = "gpt-5.4-mini";
        }

        var ollamaEnabled = provider == AiProviderKind.Ollama || provider == AiProviderKind.Mixed;
        var openAiEnabled = provider == AiProviderKind.OpenAI || provider == AiProviderKind.Mixed;

        _ollamaBaseUrlTextBox.Enabled = ollamaEnabled;
        _ollamaModelTextBox.Enabled = ollamaEnabled;

        _openAiBaseUrlTextBox.Enabled = openAiEnabled;
        _openAiModelTextBox.Enabled = openAiEnabled;
        _openAiApiKeyTextBox.Enabled = openAiEnabled;
    }

    private void OnLogged(string message, bool isDebug)
    {
        if (InvokeRequired) { BeginInvoke(new Action(() => OnLogged(message, isDebug))); return; }
        if (isDebug && !_showDebugCheckBox.Checked) return;
        _logTextBox.AppendText(message + Environment.NewLine);
    }

    private async Task RunAsync()
    {
        _runButton.Enabled = false;
        _cancelButton.Enabled = true;
        _logTextBox.Clear();
        _cts = new CancellationTokenSource();

        try
        {
            _config.AgentProvider = _agentProviderCombo.SelectedItem is AiProviderKind provider ? provider : AiProviderKind.Ollama;
            _config.OllamaBaseUrl = _ollamaBaseUrlTextBox.Text.Trim();
            _config.OllamaModelName = _ollamaModelTextBox.Text.Trim();
            _config.OpenAiBaseUrl = _openAiBaseUrlTextBox.Text.Trim();
            _config.OpenAiModelName = _openAiModelTextBox.Text.Trim();
            _config.OpenAiApiKey = _openAiApiKeyTextBox.Text.Trim();

            var defaultAgentConfig = BuildDefaultAgentConfig(_config);
            _config.AgentBaseUrl = defaultAgentConfig.AgentBaseUrl;
            _config.AgentModelName = defaultAgentConfig.AgentModelName;
            _config.AgentApiKey = defaultAgentConfig.AgentApiKey;

            _config.ScreenshotAnalysisProvider = _visionProviderCombo.SelectedItem?.ToString() ?? "Disabled";
            _config.ScreenshotAnalysisBaseUrl = _visionBaseUrlTextBox.Text.Trim();
            _config.ScreenshotAnalysisModelName = _visionModelTextBox.Text.Trim();
            _config.ScreenshotAnalysisApiKey = _visionApiKeyTextBox.Text;

            var taskKind = TaskClassifier.Classify(_taskTextBox.Text);
            var isCoding = TaskClassifier.IsCodingLikeRequest(_taskTextBox.Text) || taskKind == TaskKind.CodeProjectTask;
            var isConsoleLike = TaskClassifier.IsConsoleLikeRequest(_taskTextBox.Text);

            var plannerAiClient = new AgentAiClient(BuildPlannerConfig(_config));
            var verifierPrimaryConfig = BuildVerifierConfig(_config);
            var verifierFallbackConfig = BuildVerifierFallbackConfig(_config);
            var executorPrimaryConfig = BuildExecutorConfig(_config, isCoding);
            var executorFallbackConfig = BuildExecutorFallbackConfig(_config, isCoding);
            var coderPrimaryConfig = BuildCoderConfig(_config);
            var coderFallbackConfig = BuildCoderFallbackConfig(_config);
            var windowsNavigatorPrimaryConfig = BuildWindowsNavigatorConfig(_config);
            var windowsNavigatorFallbackConfig = BuildWindowsNavigatorFallbackConfig(_config);
            var testerPrimaryConfig = BuildTesterConfig(_config, isConsoleLike);
            var testerFallbackConfig = BuildTesterFallbackConfig(_config, isConsoleLike);

            var webAgentAiClient = new AgentAiClient(BuildTesterConfig(_config, false));
            var verifierAiClient = new AgentAiClient(verifierPrimaryConfig);
            var executorAiClient = new AgentAiClient(executorPrimaryConfig);
            var coderAiClient = new AgentAiClient(coderPrimaryConfig);
            var windowsNavigatorAiClient = new AgentAiClient(windowsNavigatorPrimaryConfig);
            var testerAiClient = new AgentAiClient(testerPrimaryConfig);
            AgentAiClient? verifierFallbackAiClient = verifierFallbackConfig is null ? null : new AgentAiClient(verifierFallbackConfig);
            AgentAiClient? executorFallbackAiClient = executorFallbackConfig is null ? null : new AgentAiClient(executorFallbackConfig);
            AgentAiClient? coderFallbackAiClient = coderFallbackConfig is null ? null : new AgentAiClient(coderFallbackConfig);
            AgentAiClient? windowsNavigatorFallbackAiClient = windowsNavigatorFallbackConfig is null ? null : new AgentAiClient(windowsNavigatorFallbackConfig);
            AgentAiClient? testerFallbackAiClient = testerFallbackConfig is null ? null : new AgentAiClient(testerFallbackConfig);

            var fileTool = new FileToolService(_workspaceTextBox.Text);
            var commandTool = new CommandToolService();
            var powerShellTool = new PowerShellToolService();
            var processTool = new ProcessToolService();
            var dotnetTool = new DotNetProjectToolService(_workspaceTextBox.Text);
            var reflectionTool = new ReflectionToolService();
            var injectionTool = new InjectionToolService();
            injectionTool.Seed("workspaceRoot", _workspaceTextBox.Text);
            injectionTool.Seed("userTask", _taskTextBox.Text);
            var extractedExePath = ExecutablePathExtractor.Extract(_taskTextBox.Text);
            if (!string.IsNullOrWhiteSpace(extractedExePath)) injectionTool.Seed("primaryExePath", extractedExePath);
            var interactiveTool = new InteractiveAppTestToolService();
            var browserTool = new BrowserAutomationToolService(_workspaceTextBox.Text);
            var pictureTemplateCsvPath = _pictureTemplateCsvTextBox.Text.Trim();
            if (!string.IsNullOrWhiteSpace(pictureTemplateCsvPath))
            {
                injectionTool.Seed("pictureTemplateCsvPath", pictureTemplateCsvPath);
                injectionTool.Seed("visualTemplateCsvPath", pictureTemplateCsvPath);
            }
            var visualTemplateTool = new VisualTemplateToolService(pictureTemplateCsvPath);
            var worklogService = new FileWorklogService(_workspaceTextBox.Text, _config);
            var experienceStoreService = new JsonExperienceStoreService(_config, _logger);
            var applicationSessionService = new ApplicationSessionService();
            var screenshotAnalysisService = new ScreenshotAnalysisService(_config);

            _logger.Info($"Agent provider mode: {_config.AgentProvider}");
            if (_config.AgentProvider == AiProviderKind.Mixed)
            {
                _logger.Info($"Mixed routing: Planner=OpenAI, CoderPrimary={coderPrimaryConfig.AgentProvider}, CoderFallback={(coderFallbackConfig?.AgentProvider.ToString() ?? "None")}, WindowsNavigatorPrimary={windowsNavigatorPrimaryConfig.AgentProvider}, WindowsNavigatorFallback={(windowsNavigatorFallbackConfig?.AgentProvider.ToString() ?? "None")}, ExecutorPrimary={executorPrimaryConfig.AgentProvider}, ExecutorFallback={(executorFallbackConfig?.AgentProvider.ToString() ?? "None")}, TesterPrimary={testerPrimaryConfig.AgentProvider}, TesterFallback={(testerFallbackConfig?.AgentProvider.ToString() ?? "None")}, VerifierPrimary={verifierPrimaryConfig.AgentProvider}, VerifierFallback={(verifierFallbackConfig?.AgentProvider.ToString() ?? "None")}");
                _logger.Info($"Routing classification: TaskKind={taskKind}, CodingLike={isCoding}, ConsoleLike={isConsoleLike}, WindowsWorkflowLike={TaskClassifier.IsWindowsWorkflowLikeRequest(_taskTextBox.Text)}");
            }

            var planner = new PlannerAgent(plannerAiClient, _logger, experienceStoreService, _config);
            var webAgent = new WebAgent(webAgentAiClient, injectionTool, browserTool, visualTemplateTool, worklogService, experienceStoreService, applicationSessionService, screenshotAnalysisService, _logger, _config);
            var executor = new ExecutorAgent(executorAiClient, fileTool, commandTool, powerShellTool, processTool, dotnetTool, reflectionTool, injectionTool, interactiveTool, browserTool, visualTemplateTool, worklogService, experienceStoreService, applicationSessionService, screenshotAnalysisService, _logger, _config);
            var coderExecutor = new ExecutorAgent(coderAiClient, fileTool, commandTool, powerShellTool, processTool, dotnetTool, reflectionTool, injectionTool, interactiveTool, browserTool, visualTemplateTool, worklogService, experienceStoreService, applicationSessionService, screenshotAnalysisService, _logger, _config, "CoderAgent", _config.CoderPromptTemplate, _config.CoderMaxTurns);
            var windowsNavigatorExecutor = new ExecutorAgent(windowsNavigatorAiClient, fileTool, commandTool, powerShellTool, processTool, dotnetTool, reflectionTool, injectionTool, interactiveTool, browserTool, visualTemplateTool, worklogService, experienceStoreService, applicationSessionService, screenshotAnalysisService, _logger, _config, "WindowsNavigatorAgent", _config.WindowsNavigatorPromptTemplate, _config.WindowsNavigatorMaxTurns);
            var executorFallback = executorFallbackAiClient is null ? null : new ExecutorAgent(executorFallbackAiClient, fileTool, commandTool, powerShellTool, processTool, dotnetTool, reflectionTool, injectionTool, interactiveTool, browserTool, visualTemplateTool, worklogService, experienceStoreService, applicationSessionService, screenshotAnalysisService, _logger, _config);
            var coderFallbackExecutor = coderFallbackAiClient is null ? null : new ExecutorAgent(coderFallbackAiClient, fileTool, commandTool, powerShellTool, processTool, dotnetTool, reflectionTool, injectionTool, interactiveTool, browserTool, visualTemplateTool, worklogService, experienceStoreService, applicationSessionService, screenshotAnalysisService, _logger, _config, "CoderAgent", _config.CoderPromptTemplate, _config.CoderMaxTurns);
            var windowsNavigatorFallbackExecutor = windowsNavigatorFallbackAiClient is null ? null : new ExecutorAgent(windowsNavigatorFallbackAiClient, fileTool, commandTool, powerShellTool, processTool, dotnetTool, reflectionTool, injectionTool, interactiveTool, browserTool, visualTemplateTool, worklogService, experienceStoreService, applicationSessionService, screenshotAnalysisService, _logger, _config, "WindowsNavigatorAgent", _config.WindowsNavigatorPromptTemplate, _config.WindowsNavigatorMaxTurns);
            var tester = new TesterAgent(testerAiClient, fileTool, commandTool, powerShellTool, processTool, dotnetTool, reflectionTool, injectionTool, interactiveTool, browserTool, visualTemplateTool, worklogService, experienceStoreService, applicationSessionService, screenshotAnalysisService, _logger, _config);
            var testerFallback = testerFallbackAiClient is null ? null : new TesterAgent(testerFallbackAiClient, fileTool, commandTool, powerShellTool, processTool, dotnetTool, reflectionTool, injectionTool, interactiveTool, browserTool, visualTemplateTool, worklogService, experienceStoreService, applicationSessionService, screenshotAnalysisService, _logger, _config);
            var verifier = new VerifierAgent(verifierAiClient, fileTool, commandTool, powerShellTool, dotnetTool, reflectionTool, injectionTool, interactiveTool, browserTool, visualTemplateTool, worklogService, experienceStoreService, applicationSessionService, screenshotAnalysisService, _logger, _config);
            var verifierFallback = verifierFallbackAiClient is null ? null : new VerifierAgent(verifierFallbackAiClient, fileTool, commandTool, powerShellTool, dotnetTool, reflectionTool, injectionTool, interactiveTool, browserTool, visualTemplateTool, worklogService, experienceStoreService, applicationSessionService, screenshotAnalysisService, _logger, _config);
            var coordinator = new AgentWorkflowCoordinator(planner, webAgent, executor, coderExecutor, windowsNavigatorExecutor, tester, verifier, worklogService, experienceStoreService, applicationSessionService, screenshotAnalysisService, _logger, _config, executorFallback, coderFallbackExecutor, windowsNavigatorFallbackExecutor, testerFallback, verifierFallback);
            var result = await coordinator.RunAsync(new UserTaskRequest { TaskText = _taskTextBox.Text, WorkspaceRoot = _workspaceTextBox.Text }, _cts.Token);
            _logger.Info(result.FinalMessage);
            _logger.Info(result.FinalOutput);
            _logger.Info($"RunId: {result.RunId}");
        }
        catch (OperationCanceledException)
        {
            _logger.Info("Anulowano.");
        }
        finally
        {
            _runButton.Enabled = true;
            _cancelButton.Enabled = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private static AppConfig BuildDefaultAgentConfig(AppConfig source)
    {
        return source.AgentProvider == AiProviderKind.OpenAI
            ? CloneWithProvider(source, AiProviderKind.OpenAI)
            : CloneWithProvider(source, AiProviderKind.Ollama);
    }

    private static AppConfig BuildPlannerConfig(AppConfig source)
    {
        return source.AgentProvider == AiProviderKind.Mixed
            ? CloneWithProvider(source, AiProviderKind.OpenAI)
            : BuildDefaultAgentConfig(source);
    }

    private static AppConfig BuildExecutorConfig(AppConfig source, bool isCodingLike)
    {
        if (source.AgentProvider != AiProviderKind.Mixed)
        {
            return BuildDefaultAgentConfig(source);
        }

        return isCodingLike
            ? CloneWithProvider(source, AiProviderKind.OpenAI)
            : CloneWithProvider(source, AiProviderKind.Ollama);
    }

    private static AppConfig? BuildExecutorFallbackConfig(AppConfig source, bool isCodingLike)
    {
        if (source.AgentProvider != AiProviderKind.Mixed)
        {
            return null;
        }

        return isCodingLike ? null : CloneWithProvider(source, AiProviderKind.OpenAI);
    }


    private static AppConfig BuildCoderConfig(AppConfig source)
    {
        if (source.AgentProvider != AiProviderKind.Mixed)
        {
            return BuildDefaultAgentConfig(source);
        }

        return CloneWithProvider(source, AiProviderKind.Ollama);
    }

    private static AppConfig? BuildCoderFallbackConfig(AppConfig source)
    {
        if (source.AgentProvider != AiProviderKind.Mixed)
        {
            return null;
        }

        return CloneWithProvider(source, AiProviderKind.OpenAI);
    }

    private static AppConfig BuildWindowsNavigatorConfig(AppConfig source)
    {
        if (source.AgentProvider != AiProviderKind.Mixed)
        {
            return BuildDefaultAgentConfig(source);
        }

        return CloneWithProvider(source, AiProviderKind.Ollama);
    }

    private static AppConfig? BuildWindowsNavigatorFallbackConfig(AppConfig source)
    {
        if (source.AgentProvider != AiProviderKind.Mixed)
        {
            return null;
        }

        return CloneWithProvider(source, AiProviderKind.OpenAI);
    }

    private static AppConfig BuildTesterConfig(AppConfig source, bool isConsoleLike)
    {
        if (source.AgentProvider != AiProviderKind.Mixed)
        {
            return BuildDefaultAgentConfig(source);
        }

        return isConsoleLike
            ? CloneWithProvider(source, AiProviderKind.OpenAI)
            : CloneWithProvider(source, AiProviderKind.Ollama);
    }

    private static AppConfig? BuildTesterFallbackConfig(AppConfig source, bool isConsoleLike)
    {
        if (source.AgentProvider != AiProviderKind.Mixed)
        {
            return null;
        }

        return isConsoleLike ? null : CloneWithProvider(source, AiProviderKind.OpenAI);
    }

    private static AppConfig BuildVerifierConfig(AppConfig source)
    {
        return source.AgentProvider == AiProviderKind.Mixed
            ? CloneWithProvider(source, AiProviderKind.Ollama)
            : BuildDefaultAgentConfig(source);
    }

    private static AppConfig? BuildVerifierFallbackConfig(AppConfig source)
    {
        if (source.AgentProvider != AiProviderKind.Mixed)
        {
            return null;
        }

        return CloneWithProvider(source, AiProviderKind.OpenAI);
    }

    private static AppConfig CloneWithProvider(AppConfig source, AiProviderKind provider)
    {
        return new AppConfig
        {
            AgentProvider = provider,
            AgentHttpTimeout = source.AgentHttpTimeout,
            AgentBaseUrl = provider == AiProviderKind.OpenAI ? source.OpenAiBaseUrl : source.OllamaBaseUrl,
            AgentModelName = provider == AiProviderKind.OpenAI ? source.OpenAiModelName : source.OllamaModelName,
            AgentApiKey = provider == AiProviderKind.OpenAI ? source.OpenAiApiKey : string.Empty,
            OllamaBaseUrl = source.OllamaBaseUrl,
            OllamaModelName = source.OllamaModelName,
            OpenAiBaseUrl = source.OpenAiBaseUrl,
            OpenAiModelName = source.OpenAiModelName,
            OpenAiApiKey = source.OpenAiApiKey,
            MaxAttempts = source.MaxAttempts,
            WebAgentMaxTurns = source.WebAgentMaxTurns,
            ExecutorMaxTurns = source.ExecutorMaxTurns,
            CoderMaxTurns = source.CoderMaxTurns,
            WindowsNavigatorMaxTurns = source.WindowsNavigatorMaxTurns,
            TesterMaxTurns = source.TesterMaxTurns,
            VerifierMaxTurns = source.VerifierMaxTurns,
            KnowledgeHintsPerAgent = source.KnowledgeHintsPerAgent,
            ShowDebugLogsByDefault = source.ShowDebugLogsByDefault,
            AgentKnowledgeDirectoryName = source.AgentKnowledgeDirectoryName,
            WorklogDirectoryName = source.WorklogDirectoryName,
            EnableMixedAdaptiveRouting = source.EnableMixedAdaptiveRouting,
            EnableMixedFallbackEscalation = source.EnableMixedFallbackEscalation,
            ScreenshotAnalysisEnabled = source.ScreenshotAnalysisEnabled,
            ScreenshotAnalysisProvider = source.ScreenshotAnalysisProvider,
            ScreenshotAnalysisBaseUrl = source.ScreenshotAnalysisBaseUrl,
            ScreenshotAnalysisApiKey = source.ScreenshotAnalysisApiKey,
            ScreenshotAnalysisModelName = source.ScreenshotAnalysisModelName,
            ScreenshotAnalysisRecentEntriesPerAgent = source.ScreenshotAnalysisRecentEntriesPerAgent,
            ScreenshotAnalysisMaxImageWidth = source.ScreenshotAnalysisMaxImageWidth,
            ScreenshotAnalysisJpegQuality = source.ScreenshotAnalysisJpegQuality,
            ScreenshotAnalyzeOnScan = source.ScreenshotAnalyzeOnScan,
            ScreenshotAnalyzeOnInteractiveChange = source.ScreenshotAnalyzeOnInteractiveChange,
            PlannerPromptTemplate = source.PlannerPromptTemplate,
            WebAgentPromptTemplate = source.WebAgentPromptTemplate,
            ExecutorPromptTemplate = source.ExecutorPromptTemplate,
            CoderPromptTemplate = source.CoderPromptTemplate,
            WindowsNavigatorPromptTemplate = source.WindowsNavigatorPromptTemplate,
            TesterPromptTemplate = source.TesterPromptTemplate,
            VerifierPromptTemplate = source.VerifierPromptTemplate
        };
    }
}
