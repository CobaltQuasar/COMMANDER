using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Media;
using System.Xml;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Highlighting.Xshd;

namespace GlyphCommander
{
    public sealed class LanguageDefinition
    {
        public required string Id { get; init; }
        public required string DisplayName { get; init; }
        public string[] Extensions { get; init; } = Array.Empty<string>();
        public string? HighlightingName { get; init; }
        public string[] Aliases { get; init; } = Array.Empty<string>();
    }

    public static class LanguageService
    {
        public const int MaxHighlightLength = 2_000_000;

        private static readonly object Sync = new();
        private static bool _initialized;
        private static readonly List<IHighlightingDefinition> LoadedDefinitions = new();

        public static readonly IReadOnlyList<LanguageDefinition> Languages = new List<LanguageDefinition>
        {
            new() { Id = "plain", DisplayName = "Plain Text", HighlightingName = null },
            new() { Id = "c", DisplayName = "C", Extensions = new[] { ".c", ".h" }, HighlightingName = "C++" },
            new() { Id = "cpp", DisplayName = "C++", Extensions = new[] { ".cpp", ".cc", ".cxx", ".hpp", ".hxx", ".hh" }, HighlightingName = "C++" },
            new() { Id = "csharp", DisplayName = "C#", Extensions = new[] { ".cs" }, HighlightingName = "C#" },
            new() { Id = "java", DisplayName = "Java", Extensions = new[] { ".java" }, HighlightingName = "Java" },
            new() { Id = "javascript", DisplayName = "JavaScript", Extensions = new[] { ".js", ".jsx", ".mjs", ".cjs" }, HighlightingName = "JavaScript" },
            new() { Id = "typescript", DisplayName = "TypeScript", Extensions = new[] { ".ts", ".tsx" }, HighlightingName = "TypeScript" },
            new() { Id = "python", DisplayName = "Python", Extensions = new[] { ".py", ".pyw" }, HighlightingName = "Python" },
            new() { Id = "lua", DisplayName = "Lua", Extensions = new[] { ".lua" }, HighlightingName = "Lua" },
            new() { Id = "sql", DisplayName = "SQL", Extensions = new[] { ".sql" }, HighlightingName = "TSQL" },
            new() { Id = "go", DisplayName = "Go", Extensions = new[] { ".go" }, HighlightingName = "Go" },
            new() { Id = "json", DisplayName = "JSON", Extensions = new[] { ".json", ".jsonc" }, HighlightingName = "Json" },
            new() { Id = "xml", DisplayName = "XML", Extensions = new[] { ".xml", ".xaml", ".svg", ".plist" }, HighlightingName = "XML" },
            new() { Id = "html", DisplayName = "HTML", Extensions = new[] { ".html", ".htm", ".xhtml" }, HighlightingName = "HTML" },
            new() { Id = "css", DisplayName = "CSS", Extensions = new[] { ".css" }, HighlightingName = "CSS" },
            new() { Id = "powershell", DisplayName = "PowerShell", Extensions = new[] { ".ps1", ".psm1", ".psd1" }, HighlightingName = "PowerShell" },
            new() { Id = "batch", DisplayName = "Windows Batch", Extensions = new[] { ".bat", ".cmd" }, HighlightingName = "Batch" },
            new() { Id = "ini", DisplayName = "INI / Config", Extensions = new[] { ".ini", ".cfg", ".conf", ".properties" }, HighlightingName = "INI" },
            new() { Id = "markdown", DisplayName = "Markdown", Extensions = new[] { ".md", ".markdown" }, HighlightingName = "MarkDown" }
        };

        public static void Initialize()
        {
            lock (Sync)
            {
                if (_initialized)
                {
                    return;
                }

                _initialized = true;

                HighlightingManager manager = HighlightingManager.Instance;
                manager.RegisterHighlighting("Lua", new[] { ".lua" }, () => LoadEmbedded("Lua"));
                manager.RegisterHighlighting("Go", new[] { ".go" }, () => LoadEmbedded("Go"));
                manager.RegisterHighlighting("INI", new[] { ".ini", ".cfg", ".conf", ".properties" }, () => LoadEmbedded("Ini"));
                manager.RegisterHighlighting("Batch", new[] { ".bat", ".cmd" }, () => LoadEmbedded("Batch"));
                manager.RegisterHighlighting("TypeScript", new[] { ".ts", ".tsx" }, () => manager.GetDefinition("JavaScript"));

                foreach (LanguageDefinition language in Languages)
                {
                    if (language.HighlightingName == null)
                    {
                        continue;
                    }

                    try
                    {
                        IHighlightingDefinition? definition = manager.GetDefinition(language.HighlightingName);
                        if (definition != null && !LoadedDefinitions.Contains(definition))
                        {
                            LoadedDefinitions.Add(definition);
                        }
                    }
                    catch
                    {
                    }
                }

                ApplyTheme();
            }
        }

        public static void ApplyTheme()
        {
            lock (Sync)
            {
                foreach (IHighlightingDefinition definition in LoadedDefinitions)
                {
                    PatchDefinition(definition);
                }
            }
        }

        public static IHighlightingDefinition? GetDefinition(string? languageId)
        {
            if (string.IsNullOrWhiteSpace(languageId) || languageId == "plain")
            {
                return null;
            }

            LanguageDefinition? language = GetLanguage(languageId);
            if (language?.HighlightingName == null)
            {
                return null;
            }

            try
            {
                IHighlightingDefinition? definition = HighlightingManager.Instance.GetDefinition(language.HighlightingName);
                if (definition != null)
                {
                    PatchDefinition(definition);
                }

                return definition;
            }
            catch
            {
                return null;
            }
        }

        public static LanguageDefinition? GetLanguage(string? languageId)
        {
            return Languages.FirstOrDefault(language =>
                string.Equals(language.Id, languageId, StringComparison.OrdinalIgnoreCase));
        }

        public static string GetDisplayName(string? languageId)
        {
            return GetLanguage(languageId)?.DisplayName ?? "Plain Text";
        }

        public static string DetectLanguageId(string? filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return "plain";
            }

            string extension = Path.GetExtension(filePath);
            if (string.IsNullOrEmpty(extension))
            {
                return "plain";
            }

            foreach (LanguageDefinition language in Languages)
            {
                if (language.Extensions.Any(ext => string.Equals(ext, extension, StringComparison.OrdinalIgnoreCase)))
                {
                    return language.Id;
                }
            }

            return "plain";
        }

        public static string ResolveLanguageId(string? filePath, string? languageSelection)
        {
            if (!string.IsNullOrWhiteSpace(languageSelection) &&
                !string.Equals(languageSelection, "auto", StringComparison.OrdinalIgnoreCase))
            {
                return languageSelection;
            }

            return DetectLanguageId(filePath);
        }

        private static IHighlightingDefinition LoadEmbedded(string resourceName)
        {
            Assembly assembly = typeof(LanguageService).Assembly;
            string fullName = "GlyphCommander.Syntax." + resourceName + ".xshd";
            using Stream? stream = assembly.GetManifestResourceStream(fullName);
            if (stream == null)
            {
                throw new InvalidOperationException("Missing syntax resource: " + fullName);
            }

            using XmlReader reader = XmlReader.Create(stream);
            return HighlightingLoader.Load(reader, HighlightingManager.Instance);
        }

        private static void PatchDefinition(IHighlightingDefinition definition)
        {
            var visitedColors = new HashSet<HighlightingColor>();
            var visitedRuleSets = new HashSet<HighlightingRuleSet>();

            void PatchColor(HighlightingColor? color)
            {
                if (color == null || !visitedColors.Add(color))
                {
                    return;
                }

                try
                {
                    Brush brush = ThemeManager.GetSyntaxBrush(color.Name);
                    if (brush is SolidColorBrush solid)
                    {
                        color.Foreground = new SimpleHighlightingBrush(solid.Color);
                    }
                }
                catch
                {
                }
            }

            void PatchRuleSet(HighlightingRuleSet? ruleSet)
            {
                if (ruleSet == null || !visitedRuleSets.Add(ruleSet))
                {
                    return;
                }

                foreach (HighlightingRule rule in ruleSet.Rules)
                {
                    PatchColor(rule.Color);
                }

                foreach (HighlightingSpan span in ruleSet.Spans)
                {
                    PatchColor(span.StartColor);
                    PatchColor(span.SpanColor);
                    PatchColor(span.EndColor);
                    PatchRuleSet(span.RuleSet);
                }
            }

            try
            {
                PatchRuleSet(definition.MainRuleSet);
                foreach (HighlightingColor color in definition.NamedHighlightingColors)
                {
                    PatchColor(color);
                }
            }
            catch
            {
            }
        }
    }
}
