using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using LlamaServerLauncher.Services;

namespace LlamaServerLauncher.Models;

public static class CommandLineBuilder
{
    public static string Build(ServerConfiguration config, HashSet<string>? supportedFlags = null, List<string>? validSpecTypeValues = null, List<string>? validCacheTypeValues = null)
    {
        var args = new List<string>();
        
        var processedProperties = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var customTokens = ActiveCustomTokens(config);
        var customArgValues = CommandLineParser.GetArgumentValues(customTokens);

        bool IsOverriddenByAlias(string flag)
        {
            if (customArgValues.ContainsKey(flag))
                return true;
            
            foreach (var kvp in ServerConfiguration.KnownArguments)
            {
                if (kvp.Value.PropertyName == GetPropertyNameForFlag(flag) && 
                    customArgValues.ContainsKey(kvp.Key))
                {
                    return true;
                }
            }
            
            return false;
        }

        string? GetCustomValue(string flag)
        {
            if (customArgValues.TryGetValue(flag, out var val) && !string.IsNullOrWhiteSpace(val))
                return val;
            
            foreach (var kvp in ServerConfiguration.KnownArguments)
            {
                if (kvp.Value.PropertyName == GetPropertyNameForFlag(flag))
                {
                    if (customArgValues.TryGetValue(kvp.Key, out val) && !string.IsNullOrWhiteSpace(val))
                        return val;
                }
            }
            
            return null;
        }

        bool IsFlagPresentInCustomArgs(string flag)
        {
            if (customArgValues.ContainsKey(flag))
                return true;
            
            foreach (var kvp in ServerConfiguration.KnownArguments)
            {
                if (kvp.Value.PropertyName == GetPropertyNameForFlag(flag))
                {
                    if (customArgValues.ContainsKey(kvp.Key))
                        return true;
                }
            }
            
            return false;
        }

        string? GetActualCustomFlag(string flag, string invertedFlag = "")
        {
            string? propertyName = GetPropertyNameForFlag(flag);
            if (propertyName == null)
            {
                return customArgValues.ContainsKey(flag) ? flag : null;
            }
            
            foreach (var kvp in ServerConfiguration.KnownArguments)
            {
                if (kvp.Value.PropertyName.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    if (customArgValues.ContainsKey(kvp.Key))
                        return kvp.Key;
                }
            }
            
            return null;
        }

        string? ResolveSupportedFlag(string flag)
        {
            if (supportedFlags == null)
                return flag;

            if (supportedFlags.Contains(flag))
                return flag;

            string? propertyName = GetPropertyNameForFlag(flag);
            if (propertyName == null)
                return null;

            foreach (var kvp in ServerConfiguration.KnownArguments)
            {
                if (kvp.Value.PropertyName.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    if (supportedFlags.Contains(kvp.Key))
                        return kvp.Key;
                }
            }

            return null;
        }

        void AddIfNotOverridden(List<string> list, string flag, string? uiValue)
        {
            string? customValue = GetCustomValue(flag);
            string? resolved = ResolveSupportedFlag(flag);
            
            if (customValue != null)
            {
                if (resolved != null)
                    list.Add($"{resolved} {QuoteIfNeeded(customValue)}");
            }
            else if (!IsFlagPresentInCustomArgs(flag) && !string.IsNullOrEmpty(uiValue))
            {
                if (resolved != null)
                    list.Add($"{resolved} {uiValue}");
            }
        }

        void AddBoolOnOff(List<string> list, string flag, bool? uiValue, string invertedFlag = "")
        {
            string? customValue = GetCustomValue(flag);
            string? resolved = ResolveSupportedFlag(flag);
            
            if (customValue != null)
            {
                if (resolved != null)
                    list.Add($"{resolved} {customValue}");
            }
            else if (uiValue.HasValue)
            {
                if (resolved != null)
                    list.Add($"{resolved} {(uiValue.Value ? "on" : "off")}");
            }
        }

        void AddBoolFlag(List<string> list, string flag, bool? uiValue, string invertedFlag = "")
        {
            string? propertyName = GetPropertyNameForFlag(flag);
            if (propertyName != null && !processedProperties.Add(propertyName))
                return;
            
            string? actualFlag = GetActualCustomFlag(flag, invertedFlag);
            
            if (actualFlag != null)
            {
                if (ResolveSupportedFlag(flag) != null || ResolveSupportedFlag(invertedFlag) != null)
                    list.Add(actualFlag);
                return;
            }

            if (!uiValue.HasValue)
                return;

            if (uiValue.Value)
            {
                var resolved = ResolveSupportedFlag(flag);
                if (resolved != null)
                    list.Add(resolved);
            }
            else if (!string.IsNullOrEmpty(invertedFlag))
            {
                var resolved = ResolveSupportedFlag(invertedFlag);
                if (resolved != null)
                    list.Add(resolved);
            }
        }

        if (!IsOverriddenByAlias("-m"))
        {
            if (!string.IsNullOrEmpty(config.ModelPath))
                args.Add($"-m \"{EscapePath(config.ModelPath)}\"");
            else if (!string.IsNullOrEmpty(config.ModelsDir))
                args.Add($"--models-dir \"{EscapePath(config.ModelsDir)}\"");
        }

        AddIfNotOverridden(args, "--host", config.Host);
        AddIfNotOverridden(args, "--port", config.Port.ToString());
        AddIfNotOverridden(args, "-c", config.ContextSize?.ToString());
        AddIfNotOverridden(args, "-t", config.Threads?.ToString());
        AddIfNotOverridden(args, "-ngl", config.GpuLayers?.ToString());
        AddIfNotOverridden(args, "--n-cpu-moe", config.CpuMoe?.ToString());
        AddIfNotOverridden(args, "--moe-cache-mib", config.MoeCacheMib?.ToString());
        AddBoolFlag(args, "--moe-cache-fit", config.MoeCacheFit);
        AddIfNotOverridden(args, "--moe-cache-cpu-share", config.MoeCacheCpuShare?.ToString(CultureInfo.InvariantCulture));
        AddIfNotOverridden(args, "--cache-disk", string.IsNullOrWhiteSpace(config.CacheDisk) ? null : QuoteValue(EscapePath(config.CacheDisk)));
        AddIfNotOverridden(args, "--cache-disk-max-size", config.CacheDiskMaxSize?.ToString(CultureInfo.InvariantCulture));
        AddIfNotOverridden(args, "--cache-disk-min-tokens", config.CacheDiskMinTokens?.ToString(CultureInfo.InvariantCulture));
        AddIfNotOverridden(args, "--cache-ram", config.CacheRam?.ToString(CultureInfo.InvariantCulture));
        AddIfNotOverridden(args, "--n-cpu-ffn", config.CpuFfn?.ToString());
        AddIfNotOverridden(args, "--temp", config.Temperature?.ToString(CultureInfo.InvariantCulture));
        AddIfNotOverridden(args, "-n", config.MaxTokens?.ToString());
        AddIfNotOverridden(args, "-b", config.BatchSize?.ToString());
        AddIfNotOverridden(args, "-ub", config.UBatchSize?.ToString());
        AddIfNotOverridden(args, "--min-p", config.MinP?.ToString(CultureInfo.InvariantCulture));
        
        string? mmCustomValue = GetCustomValue("-mm");
        
        if (mmCustomValue != null)
        {
            args.Add($"-mm {QuoteIfNeeded(mmCustomValue)}");
        }
        else if (!string.IsNullOrEmpty(config.MmprojPath))
        {
            args.Add($"-mm \"{EscapePath(config.MmprojPath)}\"");
        }

        AddBoolFlag(args, "--mmproj-offload", config.MmprojOffload, "--no-mmproj-offload");
        
        bool cacheTypeKValid = string.IsNullOrEmpty(config.CacheTypeK)
            || validCacheTypeValues == null
            || validCacheTypeValues.Count == 0
            || validCacheTypeValues.Contains(config.CacheTypeK);
        if (cacheTypeKValid)
            AddIfNotOverridden(args, "-ctk", config.CacheTypeK);

        bool cacheTypeVValid = string.IsNullOrEmpty(config.CacheTypeV)
            || validCacheTypeValues == null
            || validCacheTypeValues.Count == 0
            || validCacheTypeValues.Contains(config.CacheTypeV);
        if (cacheTypeVValid)
            AddIfNotOverridden(args, "-ctv", config.CacheTypeV);

        AddIfNotOverridden(args, "--top-k", config.TopK?.ToString(CultureInfo.InvariantCulture));
        AddIfNotOverridden(args, "--top-p", config.TopP?.ToString(CultureInfo.InvariantCulture));
        AddIfNotOverridden(args, "--repeat-penalty", config.RepeatPenalty?.ToString(CultureInfo.InvariantCulture));

        AddIfNotOverridden(args, "-np", config.ParallelSlots?.ToString());
        AddIfNotOverridden(args, "--kv-unified-per-slot", config.ContextPerSlot?.ToString());
        AddIfNotOverridden(args, "-to", config.Timeout?.ToString());
        AddIfNotOverridden(args, "-s", config.Seed?.ToString());
        AddIfNotOverridden(args, "--presence-penalty", config.PresencePenalty?.ToString(CultureInfo.InvariantCulture));
        AddIfNotOverridden(args, "--frequency-penalty", config.FrequencyPenalty?.ToString(CultureInfo.InvariantCulture));
        AddIfNotOverridden(args, "--reasoning-budget", config.ReasoningBudget?.ToString());
        AddIfNotOverridden(args, "--reasoning-effort",
            string.IsNullOrWhiteSpace(config.ReasoningEffort) ? null : QuoteIfNeeded(config.ReasoningEffort.Trim()));

        AddBoolFlag(args, "--jinja", config.Jinja, "--no-jinja");

        AddBoolOnOff(args, "-rea", config.Reasoning);
        AddBoolFlag(args, "--reasoning-preserve", config.ReasoningPreserve, "--no-reasoning-preserve");

        AddBoolFlag(args, "-cb", config.ContBatching, "--no-cont-batching");
        AddBoolFlag(args, "--cache-prompt", config.CachePrompt, "--no-cache-prompt");
        AddBoolFlag(args, "--context-shift", config.ContextShift, "--no-context-shift");
        var loadModeFlag = ResolveLoadModeFlag(supportedFlags);
        var manualLoadMode = customArgValues.ContainsKey("-lm") || customArgValues.ContainsKey("--load-mode");

        if (manualLoadMode)
        {
            MarkProcessed("--mmap");
            MarkProcessed("--mlock");
        }
        else if (loadModeFlag != null
                 && !CustomArgsRequestDirectIo(customArgValues)
                 && !IsFlagPresentInCustomArgs("--mmap")
                 && !IsFlagPresentInCustomArgs("--mlock"))
        {
            MarkProcessed("--mmap");
            MarkProcessed("--mlock");

            var loadMode = LoadModeFor(config.Mmap, config.Mlock);
            if (loadMode != null)
                args.Add($"{loadModeFlag} {loadMode}");
        }
        else
        {
            AddBoolFlag(args, "--mmap", config.Mmap, "--no-mmap");

            if (config.Mlock == true)
            {
                string? mlockProp = GetPropertyNameForFlag("--mlock");
                if (mlockProp != null && !processedProperties.Contains(mlockProp))
                {
                    processedProperties.Add(mlockProp);
                    args.Add("--mlock");
                }
            }
        }

        void MarkProcessed(string flag)
        {
            var propertyName = GetPropertyNameForFlag(flag);
            if (propertyName != null)
                processedProperties.Add(propertyName);
        }

        AddBoolOnOff(args, "-fa", config.FlashAttention);

        if (!string.IsNullOrEmpty(config.SpecType) && config.SpecType != "none")
        {
            bool specTypeValueValid = validSpecTypeValues == null
                || validSpecTypeValues.Count == 0
                || SupportsSpecTypes(config.SpecType, validSpecTypeValues);

            if (specTypeValueValid)
            {
                AddIfNotOverridden(args, "--spec-type", config.SpecType);
            }
        }

        string? draftModelCustomValue = GetCustomValue("-md");
        var mdResolved = ResolveSupportedFlag("-md");
        if (draftModelCustomValue != null)
        {
            if (mdResolved != null)
                args.Add($"{mdResolved} {QuoteIfNeeded(draftModelCustomValue)}");
        }
        else if (!string.IsNullOrEmpty(config.SpecDraftModel))
        {
            if (mdResolved != null)
                args.Add($"{mdResolved} \"{EscapePath(config.SpecDraftModel)}\"");
        }

        {
            var ngldVal = string.IsNullOrEmpty(config.SpecDraftGpuLayers) ? null : config.SpecDraftGpuLayers;
            AddIfNotOverridden(args, "-ngld", ngldVal);
        }

        {
            var nmaxVal = config.SpecDraftNMax?.ToString();
            AddIfNotOverridden(args, "--spec-draft-n-max", nmaxVal);
        }
        {
            var nminVal = config.SpecDraftNMin?.ToString();
            AddIfNotOverridden(args, "--spec-draft-n-min", nminVal);
        }
        {
            var psplitVal = config.SpecDraftPSplit?.ToString(CultureInfo.InvariantCulture);
            AddIfNotOverridden(args, "--spec-draft-p-split", psplitVal);
        }
        {
            var pminVal = config.SpecDraftPMin?.ToString(CultureInfo.InvariantCulture);
            AddIfNotOverridden(args, "--spec-draft-p-min", pminVal);
        }

        AddIfNotOverridden(args, "-hf", config.HfRepo);
        AddIfNotOverridden(args, "-hff", config.HfFile);
        AddIfNotOverridden(args, "-hfd", config.HfRepoDraft);
        if (config.Offline)
            args.Add("--offline");

        string? actualWebuiFlag = GetActualCustomFlag("--webui", "--no-webui");
        
        if (actualWebuiFlag != null)
        {
            args.Add(actualWebuiFlag);
        }
        else if (config.EnableWebUI == true)
        {
            args.Add("--webui");
        }
        else if (config.EnableWebUI == false)
        {
            args.Add("--no-webui");
        }

        AddBoolFlag(args, "--embedding", config.EmbeddingMode);
        AddBoolFlag(args, "--embeddings", config.EmbeddingMode);
        AddBoolFlag(args, "--slots", config.EnableSlots, "--no-slots");
        AddBoolFlag(args, "--metrics", config.EnableMetrics);

        AddIfNotOverridden(args, "--mcp-servers-config",
            string.IsNullOrEmpty(config.McpConfigPath) ? null : $"\"{EscapePath(config.McpConfigPath)}\"");

        AddIfNotOverridden(args, "--api-key", string.IsNullOrEmpty(config.ApiKey) ? null : $"\"{config.ApiKey}\"");
        AddIfNotOverridden(args, "--log-file", string.IsNullOrEmpty(config.LogFilePath) ? null : $"\"{config.LogFilePath}\"");
        AddIfNotOverridden(args, "--alias", string.IsNullOrEmpty(config.Alias) ? null : $"\"{config.Alias}\"");

        AddBoolFlag(args, "-v", config.VerboseLogging);

        AddRemainingCustomArgs(args, customTokens);

        return string.Join(" ", args);
    }

    public static List<string> ObsoleteArguments(ServerConfiguration config, HashSet<string> flags) =>
        ActiveCustomArguments(config).Keys.Where(k => !flags.Contains(k) && k is
            "-dt" or "--defrag-thold" or "--draft" or "--draft-n" or "--draft-max" or "--draft-min"
            or "--draft-n-min" or "--spec-ngram-size-n" or "--spec-ngram-size-m" or "--spec-ngram-min-hits").ToList();

    public static bool NeedsToolApiKey(ServerConfiguration config)
    {
        var custom = ActiveCustomArguments(config);
        if (custom.ContainsKey("--allow-unauthenticated-tools")) return false;
        if (string.IsNullOrEmpty(config.McpConfigPath) &&
            !custom.Keys.Any(k => k is "--tools" or "--agent" or "-ag" or "--mcp-servers-config"
                or "--mcp-servers-json" or "--ui-mcp-proxy" or "--webui-mcp-proxy")) return false;
        var hosts = custom.GetValueOrDefault("--host") ?? config.Host;
        return (config.RunInDocker || EndpointSnippets.SplitHosts(hosts).Any(h =>
            !EndpointSnippets.IsUnixSocket(h) && h is not ("localhost" or "::1" or "[::1]")
            && !h.StartsWith("127.", StringComparison.Ordinal)))
            && string.IsNullOrWhiteSpace(ClientApiKey(config))
            && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LLAMA_API_KEY"))
            && string.IsNullOrWhiteSpace(FirstApiKeyFromFile(Environment.GetEnvironmentVariable("LLAMA_ARG_API_KEY_FILE")));
    }

    private static bool MissingShardPath(List<string> tokens, int i) =>
        IsShardFlag(tokens[i]) && (i + 1 == tokens.Count || CommandLineParser.IsFlag(tokens[i + 1])
            || tokens[i + 1].Split(',').Any(string.IsNullOrWhiteSpace));

    public static bool HasMissingShardPath(ServerConfiguration config)
    {
        var tokens = ActiveCustomTokens(config);
        for (int i = 0; i < tokens.Count; i++)
            if (MissingShardPath(tokens, i)) return true;
        return false;
    }

    internal static IEnumerable<string> ShardArguments(ServerConfiguration config, string flag, IEnumerable<string> paths)
    {
        var seen = new HashSet<string>(ExtraShards(config),
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(config.ModelPath)) seen.Add(config.ModelPath);
        foreach (var path in paths)
            if (!string.IsNullOrWhiteSpace(path) && seen.Add(path))
                yield return $"{flag} {QuoteValue(path)}";
    }

    public static IEnumerable<string> ExtraShards(ServerConfiguration config)
    {
        var tokens = ActiveCustomTokens(config);
        for (int i = 0; i + 1 < tokens.Count; i++)
        {
            if (!IsShardFlag(tokens[i]) || MissingShardPath(tokens, i)) continue;
            foreach (var path in tokens[++i].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                yield return path;
        }
    }

    public static bool SupportsSpecTypes(string types, List<string> supported) =>
        types.Split(',').All(type => supported.Contains(type));

    public static Dictionary<string, string?> ActiveCustomArguments(ServerConfiguration config) =>
        CommandLineParser.GetArgumentValues(ActiveCustomTokens(config));

    public static bool LacksExperts(GgufModelInfo? model) =>
        model != null && !string.IsNullOrEmpty(model.Architecture) && !model.IsProjector
        && model.ExpertCount is not > 0;

    internal static bool HasMoeCacheSettings(ServerConfiguration config) =>
        config.MoeCacheFit || config.MoeCacheCpuShare != null || config.MoeCacheMib != null
        || ActiveCustomArguments(config).Keys.Any(k => k is "--moe-cache-mib" or "--moe-cache-fit" or "--moe-cache-cpu-share");

    public static ServerConfiguration ForModel(ServerConfiguration config, GgufModelInfo? model)
    {
        if (!LacksExperts(model) || !HasMoeCacheSettings(config)) return config;
        var copy = config.Clone();
        foreach (var flag in new[] { "--moe-cache-mib", "--moe-cache-fit", "--moe-cache-cpu-share" })
            copy.CustomArgumentToggleStates[flag] = false;
        copy.MoeCacheMib = null;
        copy.MoeCacheFit = false;
        copy.MoeCacheCpuShare = null;
        return copy;
    }

    public static string? ClientApiKey(ServerConfiguration config)
    {
        var custom = ActiveCustomArguments(config);

        if (custom.TryGetValue("--api-key", out var inline))
            return FirstApiKey(inline);

        return FirstApiKey(config.ApiKey)
            ?? (custom.TryGetValue("--api-key-file", out var file) ? FirstApiKeyFromFile(file) : null);
    }

    private static string? FirstApiKey(string? keys) =>
        keys?.Split(',').FirstOrDefault(k => k.Length > 0);

    private static string? FirstApiKeyFromFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            return File.ReadLines(path).FirstOrDefault(l => l.Length > 0 && l[0] != '#');
        }
        catch (Exception)
        {
            return null;
        }
    }

    internal static bool IsShardFlag(string flag) => flag is "--shard" or "--ple";

    internal static string ToggleKey(string flag, Dictionary<string, int> counts)
    {
        if (!IsShardFlag(flag)) return flag;
        int n = counts[flag] = counts.GetValueOrDefault(flag) + 1;
        return n == 1 ? flag : $"{flag}#{n}";
    }

    private static List<string> ActiveCustomTokens(ServerConfiguration config)
    {
        var tokens = CommandLineParser.ParseArguments(CommandLineParser.NormalizeSpecialCharacters(config.CustomArguments));
        var states = config.CustomArgumentToggleStates;
        if (states == null || !states.ContainsValue(false)) return tokens;

        var counts = new Dictionary<string, int>();
        var active = new List<string>();
        var disabled = states.Where(p => !p.Value).Select(p => p.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < tokens.Count; i++)
        {
            string flag = tokens[i];
            if (!CommandLineParser.IsFlag(flag)) continue;
            string key = ToggleKey(flag, counts);
            if (disabled.Contains(key) || (!states.ContainsKey(key) && disabled.Contains(flag)))
            {
                if (i + 1 < tokens.Count && !CommandLineParser.IsFlag(tokens[i + 1])) i++;
                continue;
            }
            active.Add(flag);
            if (i + 1 < tokens.Count && !CommandLineParser.IsFlag(tokens[i + 1])) active.Add(tokens[++i]);
        }
        return active;
    }

    private static string? GetPropertyNameForFlag(string flag)
    {
        if (ServerConfiguration.KnownArguments.TryGetValue(flag, out var mapping))
            return mapping.PropertyName;
        return null;
    }

    private static readonly string[] DirectIoFlags =
    {
        "-dio", "--direct-io", "-ndio", "--no-direct-io"
    };

    private static bool CustomArgsRequestDirectIo(Dictionary<string, string?> customArgValues)
    {
        foreach (var flag in DirectIoFlags)
        {
            if (customArgValues.ContainsKey(flag))
                return true;
        }

        return false;
    }

    internal static string? ResolveLoadModeFlag(HashSet<string>? supportedFlags)
    {
        if (supportedFlags == null)
            return null;

        if (supportedFlags.Contains("--load-mode"))
            return "--load-mode";

        return supportedFlags.Contains("-lm") ? "-lm" : null;
    }

    internal static string? LoadModeFor(bool? mmap, bool? mlock)
    {
        if (mlock != true)
        {
            if (mmap == true) return "mmap";
            if (mmap == false) return "none";
            return null;
        }

        return mmap == false ? "mlock" : "mmap+mlock";
    }

    private static string QuoteIfNeeded(string value)
    {
        if (!value.Contains(' ') && !value.Contains('\t') && !value.Contains('"') && !value.Contains('\''))
        {
            return value;
        }
        return QuoteValue(value);
    }

    public static string QuoteValue(string value)
    {
        var sb = new StringBuilder();
        sb.Append('"');
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '\\' && i + 1 < value.Length && (value[i + 1] == '"' || value[i + 1] == '\\'))
            {
                sb.Append(c);
                sb.Append(value[i + 1]);
                i++;
            }
            else if (c == '"')
            {
                sb.Append("\\\"");
            }
            else
            {
                sb.Append(c);
            }
        }
        sb.Append('"');
        return sb.ToString();
    }

    private static string? StripQuotes(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return value;
        
        if ((value.StartsWith('"') && value.EndsWith('"')) || 
            (value.StartsWith('\'') && value.EndsWith('\'')))
        {
            return value.Length > 2 ? value[1..^1] : string.Empty;
        }
        
        return value;
    }

    private static string EscapePath(string path)
    {
        return path.Replace("\\", "\\\\");
    }

    public static string UnescapePath(string path)
    {
        if (string.IsNullOrEmpty(path))
            return path;
        
        return path.Replace(@"\\", @"\");
    }

    private static readonly HashSet<string> PathProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "ModelPath",
        "ModelsDir",
        "CacheDisk",
        "MmprojPath",
        "ExecutablePath",
        "SpecDraftModel",
        "McpConfigPath"
    };

    public static bool IsPathProperty(string propertyName) => PathProperties.Contains(propertyName);

    private static bool IsFlagAlreadyEmitted(List<string> args, string flag)
    {
        var equivalents = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { flag };

        string? propertyName = GetPropertyNameForFlag(flag);
        if (propertyName != null)
        {
            foreach (var kvp in ServerConfiguration.KnownArguments)
            {
                if (kvp.Value.PropertyName.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
                    equivalents.Add(kvp.Key);
            }
        }

        foreach (var existing in args)
        {
            int sep = existing.IndexOfAny(new[] { ' ', '\t' });
            string emitted = sep >= 0 ? existing.Substring(0, sep) : existing;
            if (equivalents.Contains(emitted))
                return true;
        }

        return false;
    }

    private static void AddRemainingCustomArgs(List<string> args, List<string> parsed)
    {
        for (int i = 0; i < parsed.Count; i++)
        {
            string arg = parsed[i];
            if (!CommandLineParser.IsFlag(arg))
                continue;

            if (MissingShardPath(parsed, i)) continue;
            if (!IsShardFlag(arg) && IsFlagAlreadyEmitted(args, arg))
            {
                if (i + 1 < parsed.Count && !CommandLineParser.IsFlag(parsed[i + 1]))
                    i++;
                continue;
            }

            if (i + 1 < parsed.Count && !CommandLineParser.IsFlag(parsed[i + 1]))
            {
                args.Add($"{arg} {QuoteIfNeeded(parsed[i + 1])}");
                i++;
            }
            else
            {
                args.Add(arg);
            }
        }
    }

    public static string BuildFullCommand(ServerConfiguration config, HashSet<string>? supportedFlags = null, List<string>? validSpecTypeValues = null, List<string>? validCacheTypeValues = null)
    {
        if (config.RunInDocker)
            return BuildDockerCommand(config, supportedFlags, validSpecTypeValues, validCacheTypeValues);
        var args = Build(config, supportedFlags, validSpecTypeValues, validCacheTypeValues);
        var exePart = string.IsNullOrWhiteSpace(config.ExecutablePath) ? "llama-server" : config.ExecutablePath;
        return $"\"{exePart}\" {args}";
    }

    public static string BuildDockerCommand(ServerConfiguration config, HashSet<string>? supportedFlags = null, List<string>? validSpecTypeValues = null, List<string>? validCacheTypeValues = null)
    {
        var dockerArgs = new List<string>();
        dockerArgs.Add("run");

        if (config.DockerRm)
            dockerArgs.Add("--rm");

        if (config.DockerGpuAll)
            dockerArgs.Add("--gpus all");

        if (!string.IsNullOrWhiteSpace(config.DockerContainerName))
            dockerArgs.Add($"--name \"{config.DockerContainerName}\"");

        dockerArgs.Add("-p");
        dockerArgs.Add($"{config.Port}:{config.Port}");

        var rewrittenConfig = RewritePathsForDocker(config, out var volumes);
        foreach (var vol in volumes)
            dockerArgs.Add($"-v \"{vol}\"");

        dockerArgs.Add(config.DockerImage);

        var llamaArgs = Build(rewrittenConfig, supportedFlags, validSpecTypeValues, validCacheTypeValues);
        if (!string.IsNullOrEmpty(llamaArgs))
            dockerArgs.Add(llamaArgs);

        return "docker " + string.Join(" ", dockerArgs);
    }

    private static string? MountDirectory(string path)
    {
        if (!OperatingSystem.IsWindows() && CommandLineParser.IsWindowsPath(path))
        {
            int slash = Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\'));
            return slash > 0 ? path[..(slash == 2 ? 3 : slash)] : null;
        }
        return Path.GetDirectoryName(Path.GetFullPath(path));
    }

    private static ServerConfiguration RewritePathsForDocker(ServerConfiguration config, out List<string> volumes)
    {
        volumes = new List<string>();
        var rewritten = config.Clone();

        rewritten.Host = "0.0.0.0";

        var mountMap = new Dictionary<string, string>();

        if (!string.IsNullOrEmpty(config.ModelPath))
        {
            var dir = MountDirectory(config.ModelPath);
            if (!string.IsNullOrEmpty(dir) && !mountMap.ContainsKey(dir))
            {
                var mountPoint = $"/models/{mountMap.Count}";
                mountMap[dir] = mountPoint;
            }
        }

        if (!string.IsNullOrEmpty(config.ModelsDir))
        {
            var dir = Path.GetFullPath(config.ModelsDir);
            if (!mountMap.ContainsKey(dir))
            {
                var mountPoint = $"/models/{mountMap.Count}";
                mountMap[dir] = mountPoint;
            }
        }

        if (!string.IsNullOrEmpty(config.MmprojPath))
        {
            var dir = MountDirectory(config.MmprojPath);
            if (!string.IsNullOrEmpty(dir) && !mountMap.ContainsKey(dir))
            {
                var mountPoint = $"/models/{mountMap.Count}";
                mountMap[dir] = mountPoint;
            }
        }

        if (!string.IsNullOrEmpty(config.SpecDraftModel))
        {
            var dir = MountDirectory(config.SpecDraftModel);
            if (!string.IsNullOrEmpty(dir) && !mountMap.ContainsKey(dir))
            {
                var mountPoint = $"/models/{mountMap.Count}";
                mountMap[dir] = mountPoint;
            }
        }

        foreach (var kvp in mountMap)
            volumes.Add($"{kvp.Key}:{kvp.Value}");

        if (!string.IsNullOrEmpty(rewritten.ModelPath))
        {
            var dir = MountDirectory(config.ModelPath);
            if (!string.IsNullOrEmpty(dir) && mountMap.TryGetValue(dir, out var mp))
                rewritten.ModelPath = mp + "/" + CommandLineParser.FileName(config.ModelPath);
        }

        if (!string.IsNullOrEmpty(rewritten.ModelsDir))
        {
            var dir = Path.GetFullPath(config.ModelsDir);
            if (mountMap.TryGetValue(dir, out var mp))
                rewritten.ModelsDir = mp;
        }

        if (!string.IsNullOrEmpty(rewritten.MmprojPath))
        {
            var dir = MountDirectory(config.MmprojPath);
            if (!string.IsNullOrEmpty(dir) && mountMap.TryGetValue(dir, out var mp))
                rewritten.MmprojPath = mp + "/" + CommandLineParser.FileName(config.MmprojPath);
        }

        if (!string.IsNullOrEmpty(rewritten.SpecDraftModel))
        {
            var dir = MountDirectory(config.SpecDraftModel);
            if (!string.IsNullOrEmpty(dir) && mountMap.TryGetValue(dir, out var mp))
                rewritten.SpecDraftModel = mp + "/" + CommandLineParser.FileName(config.SpecDraftModel);
        }

        if (!string.IsNullOrWhiteSpace(config.CacheDisk) && Path.IsPathFullyQualified(config.CacheDisk)
            && !ActiveCustomArguments(config).Keys.Any(k => k is "--cache-disk" or "-cdisk"))
        {
            volumes.Add($"{config.CacheDisk}:/prompt-cache");
            rewritten.CacheDisk = "/prompt-cache";
        }

        if (!string.IsNullOrEmpty(rewritten.McpConfigPath))
        {
            var dir = MountDirectory(config.McpConfigPath);
            if (!string.IsNullOrEmpty(dir))
            {
                volumes.Add($"{dir}:/mcp");
                rewritten.McpConfigPath = "/mcp/" + CommandLineParser.FileName(config.McpConfigPath);
            }
        }

        return rewritten;
    }
}