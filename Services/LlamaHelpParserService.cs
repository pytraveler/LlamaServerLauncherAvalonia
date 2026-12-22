using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using LlamaServerLauncher.Models;

namespace LlamaServerLauncher.Services;

public static class LlamaHelpParserService
{
    private const int HelpTimeoutSeconds = 10;

    private const int MinPlausibleFlagCount = 10;

    public static async Task<HashSet<string>?> GetSupportedFlagsAsync(string executablePath)
    {
        var result = await GetSupportedFlagsWithHelpAsync(executablePath);
        return result?.Flags;
    }

    public static async Task<HelpParseResult?> GetSupportedFlagsWithHelpAsync(string executablePath)
    {
        var probe = await ProbeHelpAsync(executablePath);
        return probe.Parsed;
    }

    public static async Task<HelpProbeResult> ProbeHelpAsync(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
            return new HelpProbeResult { FailureReason = "executable path is not set" };

        if (!System.IO.File.Exists(executablePath))
            return new HelpProbeResult { FailureReason = "executable does not exist" };

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = executablePath,
                Arguments = "--help",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8
            };

            using var process = new Process { StartInfo = psi };
            process.Start();

            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();

            using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(HelpTimeoutSeconds));
            try
            {
                await process.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return new HelpProbeResult
                {
                    TimedOut = true,
                    FailureReason = $"'--help' did not finish within {HelpTimeoutSeconds}s and was killed"
                };
            }

            var output = await outputTask;
            var error = await errorTask;

            var fullOutput = output + "\n" + error;
            var exitCode = process.ExitCode;

            if (string.IsNullOrWhiteSpace(fullOutput))
            {
                return new HelpProbeResult
                {
                    ExitCode = exitCode,
                    FailureReason = $"'--help' exited with code {ProcessExitCodeInfo.Describe(exitCode)} and printed nothing"
                };
            }

            var flags = ParseFlagsFromHelp(fullOutput);
            if (flags.Count < MinPlausibleFlagCount)
            {
                return new HelpProbeResult
                {
                    ExitCode = exitCode,
                    OutputTail = Tail(fullOutput),
                    FailureReason = $"'--help' exited with code {ProcessExitCodeInfo.Describe(exitCode)} and produced only {flags.Count} recognizable flag(s)"
                };
            }

            return new HelpProbeResult
            {
                ExitCode = exitCode,
                Parsed = new HelpParseResult { Flags = flags, HelpText = fullOutput }
            };
        }
        catch (Exception ex)
        {
            return new HelpProbeResult { FailureReason = $"could not run '--help': {ex.GetType().Name}: {ex.Message}" };
        }
    }

    private static string Tail(string text, int maxChars = 300)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "";

        var flat = text.Replace("\r", " ").Replace("\n", " | ").Trim();
        return flat.Length <= maxChars ? flat : "..." + flat[^maxChars..];
    }

    public static HashSet<string> ParseFlagsFromHelp(string helpText)
    {
        var flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(helpText))
            return flags;

        foreach (var argument in ParseArgumentDescriptions(helpText, enrich: false))
            foreach (var flag in argument.AllFlags)
                if (!IsExcludedFlag(flag))
                    flags.Add(flag);
        return flags;
    }

    private static bool IsExcludedFlag(string flag)
    {
        switch (flag.ToLowerInvariant())
        {
            case "-h":
            case "--help":
            case "--usage":
            case "--version":
            case "--license":
                return true;
            default:
                return false;
        }
    }

    public static List<string> ParseFlagValues(string helpText, string flag)
    {
        var values = new List<string>();

        if (string.IsNullOrWhiteSpace(helpText) || string.IsNullOrWhiteSpace(flag))
            return values;

        var escapedFlag = Regex.Escape(flag);
        var pattern = escapedFlag + @"\s*(?:\[([^\]]+)\]|<([^>]+)>)";
        var match = Regex.Match(helpText, pattern, RegexOptions.IgnoreCase);

        if (!match.Success)
            return values;

        var capturedGroup = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
        foreach (var val in capturedGroup.Split('|'))
        {
            var trimmed = val.Trim();
            if (!string.IsNullOrEmpty(trimmed))
                values.Add(trimmed);
        }

        return values;
    }

    private static readonly Regex DescriptionFlagRegex = new(
        @"(?<![\w-])--?[a-zA-Z](?:[\w-]|\.(?=\w))*",
        RegexOptions.Compiled);

    public static List<HelpArgumentInfo> ParseArgumentDescriptions(string helpText, bool enrich = true)
    {
        var result = new List<HelpArgumentInfo>();
        if (string.IsNullOrWhiteSpace(helpText))
            return result;

        var lines = helpText.Split('\n');
        HelpArgumentInfo? current = null;
        var descriptionLines = new List<string>();
        string currentCategory = "other";

        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.TrimStart();

            if (trimmed.StartsWith("-----") && trimmed.Contains("params"))
            {
                currentCategory = ParseCategoryFromSection(trimmed);
                continue;
            }

            if (trimmed.StartsWith("-") && trimmed.Length > 1 && !char.IsWhiteSpace(trimmed[1])
                && (!char.IsWhiteSpace(line[0]) || line.Length - trimmed.Length < 8))
            {
                if (current != null)
                {
                    FinalizeArgument(current, descriptionLines);
                    result.Add(current);
                }

                int boundary = FindFlagsDescriptionBoundary(trimmed);

                string flagsPart;
                string descPart;
                if (boundary >= 0 && boundary < trimmed.Length)
                {
                    flagsPart = trimmed.Substring(0, boundary).TrimEnd();
                    descPart = trimmed.Substring(boundary).TrimStart();
                }
                else
                {
                    flagsPart = trimmed.TrimEnd();
                    descPart = "";
                }

                var flagMatches = DescriptionFlagRegex.Matches(flagsPart);
                var allFlags = new List<string>();
                foreach (Match m in flagMatches)
                {
                    if (m.Success && !string.IsNullOrEmpty(m.Value))
                        allFlags.Add(m.Value);
                }

                string primaryFlag = "";
                foreach (var f in allFlags)
                {
                    if (f.StartsWith("--"))
                    {
                        primaryFlag = f;
                        break;
                    }
                }
                if (string.IsNullOrEmpty(primaryFlag) && allFlags.Count > 0)
                    primaryFlag = allFlags[0];

                current = new HelpArgumentInfo
                {
                    PrimaryFlag = primaryFlag,
                    AllFlags = allFlags,
                    Category = currentCategory
                };
                descriptionLines.Clear();
                if (!string.IsNullOrWhiteSpace(descPart))
                    descriptionLines.Add(descPart);
            }
            else if (current != null && !string.IsNullOrWhiteSpace(line))
            {
                if (line.StartsWith(" ") || line.StartsWith("\t"))
                {
                    descriptionLines.Add(trimmed);
                }
                else
                {
                    FinalizeArgument(current, descriptionLines);
                    result.Add(current);
                    current = null;
                    descriptionLines.Clear();
                }
            }
        }

        if (current != null)
        {
            FinalizeArgument(current, descriptionLines);
            result.Add(current);
        }

        result.RemoveAll(a => a.PrimaryFlag.Length == 0 || IsRemovedArgument(a));
        if (enrich) EnrichFromRegistry(result);

        return result;
    }

    private static bool IsRemovedArgument(HelpArgumentInfo arg) =>
        arg.Description.StartsWith("the argument has been removed", StringComparison.OrdinalIgnoreCase);

    private static string ParseCategoryFromSection(string sectionLine)
    {
        var lower = sectionLine.ToLowerInvariant();
        if (lower.Contains("common")) return "common";
        if (lower.Contains("sampling")) return "sampling";
        if (lower.Contains("speculative")) return "speculative";
        if (lower.Contains("example-specific") || lower.Contains("server-specific")) return "server";
        return "other";
    }

    private static void EnrichFromRegistry(List<HelpArgumentInfo> arguments)
    {
        foreach (var arg in arguments)
        {
            var def = LlamaArgumentRegistry.GetDefinition(arg.PrimaryFlag);
            if (def == null)
            {
                foreach (var flag in arg.AllFlags)
                {
                    def = LlamaArgumentRegistry.GetDefinition(flag);
                    if (def != null) break;
                }
            }

            if (def == null) continue;

            arg.Description = LlamaArgumentRegistry.GetLocalizedDescription(def);
            arg.DefaultValue = CleanDefaultValue(def.DefaultValue) ?? arg.DefaultValue;
            arg.AllowedValues = def.AllowedValues;
            arg.Category = def.Category;

            var registryFlags = def.Aliases;
            if (registryFlags.Count > arg.AllFlags.Count)
            {
                foreach (var f in registryFlags)
                {
                    if (!arg.AllFlags.Contains(f, StringComparer.OrdinalIgnoreCase))
                        arg.AllFlags.Add(f);
                }
            }
        }
    }

    private static int FindFlagsDescriptionBoundary(string line)
    {
        for (int i = 0; i < line.Length - 1; i++)
        {
            if ((line[i] == ' ' && line[i + 1] == ' ') || line[i] == '\t')
            {
                int j = i;
                while (j < line.Length && (line[j] == ' ' || line[j] == '\t'))
                    j++;
                if (i > 0 && line[i - 1] == ',')
                {
                    i = j - 1;
                    continue;
                }
                return j;
            }
        }

        var matches = DescriptionFlagRegex.Matches(line);
        if (matches.Count > 0)
        {
            var lastMatch = matches[^1];
            var afterLast = line.Substring(lastMatch.Index + lastMatch.Length);
            var trimmedAfter = afterLast.TrimStart();

            if (!trimmedAfter.StartsWith("-") && !string.IsNullOrWhiteSpace(trimmedAfter))
            {
                var spaceIdx = trimmedAfter.IndexOf(' ');
                if (spaceIdx >= 0)
                {
                    return lastMatch.Index + lastMatch.Length + (afterLast.Length - trimmedAfter.Length) + spaceIdx + 1;
                }
            }
        }

        return -1;
    }

    private static void FinalizeArgument(HelpArgumentInfo arg, List<string> descriptionLines)
    {
        var desc = string.Join(" ", descriptionLines).Trim();
        var (def, _) = ExtractMeta(desc);

        desc = Regex.Replace(desc, @"\s*\(default:\s*[^)]+\)", "");
        desc = Regex.Replace(desc, @"\s*\(env:\s*[^)]+\)", "");
        desc = desc.Trim();

        arg.Description = desc;
        arg.DefaultValue = CleanDefaultValue(def);
    }

    private static readonly string[] DefaultValueAsides = { ", ", "; ", " - " };

    private static readonly HashSet<string> NonValueDefaults = new(StringComparer.OrdinalIgnoreCase)
    {
        "enabled", "disabled", "on", "off", "true", "false", "yes", "no", "auto", "none", "unset", "unused", "\"\"",
    };

    private static string? CleanDefaultValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        value = Regex.Replace(value, @"\s+", " ").Trim();
        foreach (var aside in DefaultValueAsides)
        {
            int cut = value.IndexOf(aside, StringComparison.Ordinal);
            if (cut > 0) value = value[..cut].TrimEnd();
        }

        if (value.Contains(' ') || NonValueDefaults.Contains(value)) return null;
        if (Regex.IsMatch(value, @"^--?[A-Za-z]")) return null;
        return value;
    }

    private static readonly Regex ContextDefaultRegex = new(
        @"--ctx-size\b[^\n]*?\(default:\s*(?<value>\d+)", RegexOptions.Compiled);

    public static int? ParseContextDefault(string? helpText)
    {
        if (string.IsNullOrEmpty(helpText)) return null;
        var match = ContextDefaultRegex.Match(helpText);
        return match.Success && int.TryParse(match.Groups["value"].Value, out int value) ? value : null;
    }

    private static (string? defaultValue, string? envVar) ExtractMeta(string description)
    {
        string? def = null;
        string? env = null;

        var defMatch = Regex.Match(description, @"\(default:\s*([^)]+)\)");
        if (defMatch.Success)
            def = defMatch.Groups[1].Value.Trim();

        var envMatch = Regex.Match(description, @"\(env:\s*([^)]+)\)");
        if (envMatch.Success)
            env = envMatch.Groups[1].Value.Trim();

        return (def, env);
    }

    public static List<string> ParseCacheTypeValues(string helpText)
    {
        var values = new List<string>();

        if (string.IsNullOrWhiteSpace(helpText))
            return values;

        var lines = helpText.Split('\n');

        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];

            if (!line.Contains("cache-type-k", StringComparison.OrdinalIgnoreCase)
                && !line.Contains("-ctk", StringComparison.OrdinalIgnoreCase))
                continue;

            for (int j = i; j < Math.Min(i + 6, lines.Length); j++)
            {
                var subLine = lines[j];
                var avIdx = subLine.IndexOf("allowed values:", StringComparison.OrdinalIgnoreCase);
                if (avIdx < 0)
                    continue;

                var remaining = subLine.Substring(avIdx + "allowed values:".Length);
                var collected = remaining;

                for (int k = j + 1; k < Math.Min(j + 4, lines.Length); k++)
                {
                    var nextLine = lines[k].TrimStart();
                    if (string.IsNullOrEmpty(nextLine))
                        break;
                    if (nextLine.StartsWith("(") || nextLine.StartsWith("-") || nextLine.StartsWith("--"))
                        break;
                    collected += ", " + nextLine;
                }

                foreach (var val in collected.Split(','))
                {
                    var trimmed = val.Trim();
                    if (!string.IsNullOrEmpty(trimmed) && trimmed != "..."
                        && !values.Contains(trimmed))
                        values.Add(trimmed);
                }

                return values; 
            }
        }

        foreach (var line in lines)
        {
            if (!line.Contains("cache-type", StringComparison.OrdinalIgnoreCase)
                && !line.Contains("-ctk", StringComparison.OrdinalIgnoreCase)
                && !line.Contains("-ctv", StringComparison.OrdinalIgnoreCase))
                continue;

            foreach (Match m in Regex.Matches(line, @"\[([^\]]+)\]"))
            {
                foreach (var val in m.Groups[1].Value.Split('|'))
                {
                    var trimmed = val.Trim();
                    if (!string.IsNullOrEmpty(trimmed) && trimmed != "..."
                        && !values.Contains(trimmed))
                        values.Add(trimmed);
                }
            }

            foreach (Match m in Regex.Matches(line, @"<([^>]+)>"))
            {
                foreach (var val in m.Groups[1].Value.Split('|'))
                {
                    var trimmed = val.Trim();
                    if (!string.IsNullOrEmpty(trimmed) && trimmed != "..."
                        && !values.Contains(trimmed))
                        values.Add(trimmed);
                }
            }
        }

        return values;
    }

    public static List<string> ParseSpecTypeValues(string helpText)
    {
        var values = new List<string>();

        if (string.IsNullOrWhiteSpace(helpText))
            return values;

        foreach (var line in helpText.Split('\n'))
        {
            if (!line.Contains("--spec-type", StringComparison.OrdinalIgnoreCase))
                continue;

            var bracketPattern = @"\[([^\]]+)\]";
            foreach (Match m in Regex.Matches(line, bracketPattern))
            {
                foreach (var val in m.Groups[1].Value.Split('|'))
                {
                    var trimmed = val.Trim();
                    if (!string.IsNullOrEmpty(trimmed) && trimmed != "..."
                        && !values.Contains(trimmed))
                        values.Add(trimmed);
                }
            }

            var anglePattern = @"<([^>]+)>";
            foreach (Match m in Regex.Matches(line, anglePattern))
            {
                foreach (var val in m.Groups[1].Value.Split('|'))
                {
                    var trimmed = val.Trim();
                    if (!string.IsNullOrEmpty(trimmed) && trimmed != "..."
                        && !values.Contains(trimmed))
                        values.Add(trimmed);
                }
            }

            var commaMatch = Regex.Match(line, @"--spec-type\s+([a-zA-Z][\w,-]*(?:,[\w-]+)+)");
            if (commaMatch.Success)
            {
                foreach (var val in commaMatch.Groups[1].Value.Split(','))
                {
                    var trimmed = val.Trim();
                    if (!string.IsNullOrEmpty(trimmed) && trimmed != "..."
                        && !values.Contains(trimmed))
                        values.Add(trimmed);
                }
            }
        }

        return values;
    }
}

public class HelpParseResult
{
    public HashSet<string> Flags { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string HelpText { get; set; } = "";
}

public class HelpProbeResult
{
    public HelpParseResult? Parsed { get; set; }
    public string FailureReason { get; set; } = "";
    public int? ExitCode { get; set; }
    public bool TimedOut { get; set; }
    public string OutputTail { get; set; } = "";

    public bool Success => Parsed != null;

    public bool Crashed => ExitCode.HasValue && ProcessExitCodeInfo.IsCrash(ExitCode.Value);

    public string? CrashHint => ExitCode.HasValue ? ProcessExitCodeInfo.GetCrashHint(ExitCode.Value) : null;
}
