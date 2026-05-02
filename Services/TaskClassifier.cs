using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using MultiAgentOllamaWinForms.Models;

namespace MultiAgentOllamaWinForms.Services;

public static class TaskClassifier
{
    private static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp"];
    private static readonly string[] ExecutableExtensions = [".exe"];
    private static readonly Regex WindowsPathRegex = new(@"(?i)(?:[A-Z]:\\[^\r\n\""<>|]+)", RegexOptions.Compiled);

    private static readonly string[] GuiKeywords =
    [
        // PL
        "gui", "okno", "okna", "kontrolki", "kontrolka", "przycisk", "przyciski",
        "dialog", "interfejs", "formularz", "ekran", "widok", "kliknij", "kliknąć",
        "test", "przetestuj", "sprawdź aplikację", "sprawdz aplikację", "aplikacj",

        // EN
        "window", "windows", "button", "buttons", "dialog", "ui", "user interface",
        "screen", "view", "form", "click", "test app", "test application",
        "check application", "verify ui", "verify gui"
    ];

    private static readonly string[] ImageAnalysisKeywords =
    [
        // PL
        "co widzisz", "co jest na zdjęciu", "co jest na zdjeciu", "co jest na obrazie",
        "opisz obraz", "opisz zdjęcie", "opisz zdjecie", "przeanalizuj obraz",
        "przeanalizuj zdjęcie", "przeanalizuj zdjecie", "rozpoznaj obraz",
        "rozpoznaj zdjęcie", "rozpoznaj zdjecie", "analiza obrazu", "analiza zdjęcia",
        "analiza zdjecia", "na zdjęciu", "na zdjeciu", "na obrazie",
        "co przedstawia", "powiedz co widzisz", "zobacz obraz", "sprawdź obraz",
        "sprawdz obraz", "sprawdź zdjęcie", "sprawdz zdjecie",
        "jak wygląda", "jak wyglada", "co znajduje się na", "co znajduje sie na",

        // EN
        "what do you see", "what is in", "what's in", "what is on the image",
        "what is on the photo", "describe image", "describe the image",
        "describe photo", "describe the photo", "analyze image", "analyse image",
        "analyze photo", "analyse photo", "analyze picture", "analyse picture",
        "recognize image", "recognise image", "recognize photo", "recognise photo",
        "image analysis", "photo analysis", "picture analysis", "in the image",
        "in the photo", "on the image", "on the photo", "look at the image",
        "check the image", "inspect the image", "tell me what you see",
        "what can you see", "what does the image show", "what does the photo show"
    ];

    private static readonly string[] FileSystemKeywords =
    [
        // PL
        "folder", "plik", "katalog", "utwórz", "utworz", "stwórz", "stworz",
        "skopiuj", "kopiuj", "przenieś", "przenies", "zmień nazwę", "zmien nazwe",
        "usuń", "usun", "kasuj",

        // EN
        "file", "files", "directory", "create", "copy", "move", "rename", "delete"
    ];

    private static readonly string[] CodeKeywords =
    [
        // neutral / technical
        "build", "csproj", ".sln", ".cs", "dotnet", "compile", "solution",
        "refactor", "debug", "fix", "code", "class", "method", "methods",
        "implement", "implementation", "console app", "console application",

        // PL
        "projekt", "program", "programowanie", "refakt", "napraw", "kod",
        "zaimplementuj", "metod", "aplikację konsolową", "aplikacje konsolowa",
        "program konsolowy", "klasa",

        // EN
        "project", "coding", "programming", "repair", "create program"
    ];

    private static readonly string[] ShellKeywords =
    [
        // PL
        "cmd", "powershell", "komenda", "polecenie", "terminal", "wiersz poleceń", "wiersz polecen",

        // EN
        "shell", "command", "terminal", "command line"
    ];

    private static readonly string[] ConsoleKeywords =
    [
        // PL
        "console", "konsol", "stdout", "cli", "terminal", "wiersz poleceń",
        "wiersz polecen", "output konsoli", "wyjście konsoli", "wyjscie konsoli",
        "program konsolowy", "aplikacja konsolowa", "tekst na konsoli",

        // EN
        "command line", "output text", "console app", "console application",
        "stdout app", "cli tool", "console output", "terminal output", "text output"
    ];

    private static readonly string[] WindowsWorkflowKeywords =
    [
        // PL
        "folder", "plik", "katalog", "utwórz", "utworz", "stwórz", "stworz",
        "skopiuj", "kopiuj", "przenieś", "przenies", "zmień nazwę", "zmien nazwe",
        "usuń", "usun", "uruchom", "proces", "workflow", "windows", "pulpit",

        // EN
        "file", "directory", "create", "copy", "move", "rename", "delete",
        "run", "process", "workflow", "windows", "desktop"
    ];

    public static TaskKind Classify(string taskText)
    {
        if (string.IsNullOrWhiteSpace(taskText)) return TaskKind.Unknown;

        var lowered = taskText.ToLowerInvariant();
        var paths = ExtractWindowsPaths(taskText);

        if (paths.Any(p => HasExtension(p, ExecutableExtensions)) &&
            ContainsAny(lowered, GuiKeywords))
        {
            return TaskKind.ApplicationGuiTest;
        }

        if (paths.Any(p => HasExtension(p, ImageExtensions)) &&
            ContainsAny(lowered, ImageAnalysisKeywords))
        {
            return TaskKind.StandaloneImageAnalysis;
        }

        if (ContainsAny(lowered, FileSystemKeywords))
        {
            return TaskKind.FileSystemTask;
        }

        if (ContainsAny(lowered, CodeKeywords))
        {
            return TaskKind.CodeProjectTask;
        }

        if (ContainsAny(lowered, ShellKeywords))
        {
            return TaskKind.ShellTask;
        }

        if (paths.Any(p => HasExtension(p, ExecutableExtensions)))
        {
            return TaskKind.ApplicationGuiTest;
        }

        if (paths.Any(p => HasExtension(p, ImageExtensions)))
        {
            return TaskKind.StandaloneImageAnalysis;
        }

        return TaskKind.Unknown;
    }

    public static bool IsCodingLikeRequest(string taskText)
    {
        if (string.IsNullOrWhiteSpace(taskText)) return false;
        var lowered = taskText.ToLowerInvariant();
        return ContainsAny(lowered, CodeKeywords);
    }

    public static bool IsConsoleLikeRequest(string taskText)
    {
        if (string.IsNullOrWhiteSpace(taskText)) return false;
        var lowered = taskText.ToLowerInvariant();
        return ContainsAny(lowered, ConsoleKeywords);
    }

    public static bool IsWindowsWorkflowLikeRequest(string taskText)
    {
        if (string.IsNullOrWhiteSpace(taskText)) return false;
        var lowered = taskText.ToLowerInvariant();
        return ContainsAny(lowered, WindowsWorkflowKeywords);
    }

    public static string? TryExtractStandaloneImagePath(string taskText)
    {
        return ExtractWindowsPaths(taskText).FirstOrDefault(p => HasExtension(p, ImageExtensions));
    }

    public static string? TryExtractExecutablePath(string taskText)
    {
        return ExtractWindowsPaths(taskText).FirstOrDefault(p => HasExtension(p, ExecutableExtensions));
    }

    private static List<string> ExtractWindowsPaths(string taskText)
    {
        return WindowsPathRegex.Matches(taskText)
            .Select(m => m.Value.Trim().TrimEnd('.', ',', ';', ':', ')', ']', '}'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool HasExtension(string path, string[] extensions)
    {
        try
        {
            var ext = Path.GetExtension(path);
            return extensions.Contains(ext, StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static bool ContainsAny(string text, params string[] values) => values.Any(text.Contains);
}