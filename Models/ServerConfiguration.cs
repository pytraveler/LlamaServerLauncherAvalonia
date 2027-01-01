using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace LlamaServerLauncher.Models;

public class ServerConfiguration
{
    [JsonPropertyName("executablePath")]
    public string ExecutablePath { get; set; } = string.Empty;

    [JsonPropertyName("modelPath")]
    public string ModelPath { get; set; } = string.Empty;

    [JsonPropertyName("modelsDir")]
    public string ModelsDir { get; set; } = string.Empty;

    [JsonPropertyName("host")]
    public string Host { get; set; } = "127.0.0.1";

    [JsonPropertyName("port")]
    public int Port { get; set; } = 8080;

    [JsonPropertyName("contextSize")]
    public int? ContextSize { get; set; }

    [JsonPropertyName("threads")]
    public int? Threads { get; set; }

    [JsonPropertyName("gpuLayers")]
    public int? GpuLayers { get; set; }

    [JsonPropertyName("cpuMoe")]
    public int? CpuMoe { get; set; }

    [JsonPropertyName("moeCacheMib")]
    public int? MoeCacheMib { get; set; }

    [JsonPropertyName("moeCacheFit")]
    public bool MoeCacheFit { get; set; }
    [JsonPropertyName("moeCacheCpuShare")]
    public double? MoeCacheCpuShare { get; set; }
    [JsonPropertyName("cacheDisk")]
    public string CacheDisk { get; set; } = "";
    [JsonPropertyName("cacheDiskMaxSize")]
    public int? CacheDiskMaxSize { get; set; }
    [JsonPropertyName("cacheDiskMinTokens")]
    public int? CacheDiskMinTokens { get; set; }
    [JsonPropertyName("cacheRam")]
    public int? CacheRam { get; set; }

    [JsonPropertyName("cpuFfn")]
    public int? CpuFfn { get; set; }

    [JsonPropertyName("temperature")]
    public double? Temperature { get; set; }

    [JsonPropertyName("maxTokens")]
    public int? MaxTokens { get; set; }

    [JsonPropertyName("batchSize")]
    public int? BatchSize { get; set; }

    [JsonPropertyName("uBatchSize")]
    public int? UBatchSize { get; set; }

    [JsonPropertyName("minP")]
    public double? MinP { get; set; }

    [JsonPropertyName("mmprojPath")]
    public string MmprojPath { get; set; } = string.Empty;

    [JsonPropertyName("mmprojOffload")]
    public bool? MmprojOffload { get; set; }

    [JsonPropertyName("cacheTypeK")]
    public string CacheTypeK { get; set; } = string.Empty;

    [JsonPropertyName("cacheTypeV")]
    public string CacheTypeV { get; set; } = string.Empty;

    [JsonPropertyName("topK")]
    public int? TopK { get; set; }

    [JsonPropertyName("topP")]
    public double? TopP { get; set; }

    [JsonPropertyName("repeatPenalty")]
    public double? RepeatPenalty { get; set; }

    [JsonPropertyName("flashAttention")]
    public bool? FlashAttention { get; set; }

    [JsonPropertyName("enableWebUI")]
    public bool? EnableWebUI { get; set; }

    [JsonPropertyName("embeddingMode")]
    public bool? EmbeddingMode { get; set; }

    [JsonPropertyName("enableSlots")]
    public bool? EnableSlots { get; set; }

    [JsonPropertyName("enableMetrics")]
    public bool? EnableMetrics { get; set; }

    [JsonPropertyName("apiKey")]
    public string ApiKey { get; set; } = string.Empty;

    [JsonPropertyName("logFilePath")]
    public string LogFilePath { get; set; } = string.Empty;

    [JsonPropertyName("verboseLogging")]
    public bool? VerboseLogging { get; set; }

    [JsonPropertyName("alias")]
    public string Alias { get; set; } = string.Empty;

    [JsonPropertyName("customArguments")]
    public string CustomArguments { get; set; } = string.Empty;

    [JsonPropertyName("customArgumentToggleStates")]
    public Dictionary<string, bool> CustomArgumentToggleStates { get; set; } = new();

    [JsonPropertyName("parallelSlots")]
    public int? ParallelSlots { get; set; }

    [JsonPropertyName("contextPerSlot")]
    public int? ContextPerSlot { get; set; }

    [JsonPropertyName("contBatching")]
    public bool? ContBatching { get; set; }

    [JsonPropertyName("timeout")]
    public int? Timeout { get; set; }

    [JsonPropertyName("cachePrompt")]
    public bool? CachePrompt { get; set; }

    [JsonPropertyName("mlock")]
    public bool? Mlock { get; set; }

    [JsonPropertyName("mmap")]
    public bool? Mmap { get; set; }

    [JsonPropertyName("reasoning")]
    public bool? Reasoning { get; set; }

    [JsonPropertyName("reasoningBudget")]
    public int? ReasoningBudget { get; set; }

    [JsonPropertyName("reasoningEffort")]
    public string ReasoningEffort { get; set; } = string.Empty;

    [JsonPropertyName("reasoningPreserve")]
    public bool? ReasoningPreserve { get; set; }

    [JsonPropertyName("jinja")]
    public bool? Jinja { get; set; }

    [JsonPropertyName("seed")]
    public int? Seed { get; set; }

    [JsonPropertyName("presencePenalty")]
    public double? PresencePenalty { get; set; }

    [JsonPropertyName("frequencyPenalty")]
    public double? FrequencyPenalty { get; set; }

    [JsonPropertyName("contextShift")]
    public bool? ContextShift { get; set; }

    [JsonPropertyName("specType")]
    public string SpecType { get; set; } = string.Empty;

    [JsonPropertyName("specDraftModel")]
    public string SpecDraftModel { get; set; } = string.Empty;

    [JsonPropertyName("specDraftGpuLayers")]
    public string SpecDraftGpuLayers { get; set; } = string.Empty;

    [JsonPropertyName("specDraftNMax")]
    public int? SpecDraftNMax { get; set; }

    [JsonPropertyName("specDraftNMin")]
    public int? SpecDraftNMin { get; set; }

    [JsonPropertyName("specDraftPSplit")]
    public double? SpecDraftPSplit { get; set; }

    [JsonPropertyName("specDraftPMin")]
    public double? SpecDraftPMin { get; set; }

    [JsonPropertyName("hfRepo")]
    public string HfRepo { get; set; } = string.Empty;

    [JsonPropertyName("hfFile")]
    public string HfFile { get; set; } = string.Empty;

    [JsonPropertyName("offline")]
    public bool Offline { get; set; }

    [JsonPropertyName("hfRepoDraft")]
    public string HfRepoDraft { get; set; } = string.Empty;

    [JsonPropertyName("runInDocker")]
    public bool RunInDocker { get; set; }

    [JsonPropertyName("dockerImage")]
    public string DockerImage { get; set; } = "ghcr.io/ggml-org/llama.cpp:server";

    [JsonPropertyName("dockerGpuAll")]
    public bool DockerGpuAll { get; set; }

    [JsonPropertyName("dockerRm")]
    public bool DockerRm { get; set; } = true;

    [JsonPropertyName("dockerContainerName")]
    public string DockerContainerName { get; set; } = string.Empty;

    [JsonPropertyName("mcpEnabled")]
    public bool McpEnabled { get; set; }

    [JsonPropertyName("mcpServers")]
    public List<McpServerEntry> McpServers { get; set; } = new();

    [JsonIgnore]
    public string McpConfigPath { get; set; } = string.Empty;

    public ServerConfiguration Clone()
    {
        return new ServerConfiguration
        {
            ExecutablePath = ExecutablePath,
            ModelPath = ModelPath,
            ModelsDir = ModelsDir,
            Host = Host,
            Port = Port,
            ContextSize = ContextSize,
            Threads = Threads,
            GpuLayers = GpuLayers,
            CpuMoe = CpuMoe,
            MoeCacheMib = MoeCacheMib,
            MoeCacheFit = MoeCacheFit,
            MoeCacheCpuShare = MoeCacheCpuShare,
            CacheDisk = CacheDisk,
            CacheDiskMaxSize = CacheDiskMaxSize,
            CacheDiskMinTokens = CacheDiskMinTokens,
            CacheRam = CacheRam,
            CpuFfn = CpuFfn,
            Temperature = Temperature,
            MaxTokens = MaxTokens,
            BatchSize = BatchSize,
            UBatchSize = UBatchSize,
            MinP = MinP,
            MmprojPath = MmprojPath,
            MmprojOffload = MmprojOffload,
            CacheTypeK = CacheTypeK,
            CacheTypeV = CacheTypeV,
            TopK = TopK,
            TopP = TopP,
            RepeatPenalty = RepeatPenalty,
            FlashAttention = FlashAttention,
            EnableWebUI = EnableWebUI,
            EmbeddingMode = EmbeddingMode,
            EnableSlots = EnableSlots,
            EnableMetrics = EnableMetrics,
            ApiKey = ApiKey,
            LogFilePath = LogFilePath,
            VerboseLogging = VerboseLogging,
            Alias = Alias,
            CustomArguments = CustomArguments,
            CustomArgumentToggleStates = new Dictionary<string, bool>(CustomArgumentToggleStates),
            ParallelSlots = ParallelSlots,
            ContextPerSlot = ContextPerSlot,
            ContBatching = ContBatching,
            Timeout = Timeout,
            CachePrompt = CachePrompt,
            Mlock = Mlock,
            Mmap = Mmap,
            Reasoning = Reasoning,
            ReasoningBudget = ReasoningBudget,
            ReasoningEffort = ReasoningEffort,
            ReasoningPreserve = ReasoningPreserve,
            Jinja = Jinja,
            Seed = Seed,
            PresencePenalty = PresencePenalty,
            FrequencyPenalty = FrequencyPenalty,
            ContextShift = ContextShift,
            SpecType = SpecType,
            SpecDraftModel = SpecDraftModel,
            SpecDraftGpuLayers = SpecDraftGpuLayers,
            SpecDraftNMax = SpecDraftNMax,
            SpecDraftNMin = SpecDraftNMin,
            SpecDraftPSplit = SpecDraftPSplit,
            SpecDraftPMin = SpecDraftPMin,
            HfRepo = HfRepo,
            HfFile = HfFile,
            Offline = Offline,
            HfRepoDraft = HfRepoDraft,
            RunInDocker = RunInDocker,
            DockerImage = DockerImage,
            DockerGpuAll = DockerGpuAll,
            DockerRm = DockerRm,
            DockerContainerName = DockerContainerName,
            McpEnabled = McpEnabled,
            McpServers = CloneMcpServers(),
            McpConfigPath = McpConfigPath
        };
    }

    private List<McpServerEntry> CloneMcpServers()
    {
        var copy = new List<McpServerEntry>();
        if (McpServers == null)
            return copy;

        foreach (var entry in McpServers)
        {
            if (entry != null)
                copy.Add(entry.Clone());
        }

        return copy;
    }

    public static readonly Dictionary<string, ArgumentMapping> KnownArguments = new(StringComparer.OrdinalIgnoreCase)
    {
        ["-m"] = new("ModelPath", ArgType.String),
        ["--model"] = new("ModelPath", ArgType.String),
        ["--models-dir"] = new("ModelsDir", ArgType.String),
        ["--host"] = new("Host", ArgType.String),
        ["--port"] = new("Port", ArgType.Int),
        ["-c"] = new("ContextSize", ArgType.Int),
        ["--ctx-size"] = new("ContextSize", ArgType.Int),
        ["-t"] = new("Threads", ArgType.Int),
        ["--threads"] = new("Threads", ArgType.Int),
        ["-ngl"] = new("GpuLayers", ArgType.Int),
        ["--gpu-layers"] = new("GpuLayers", ArgType.Int),
        ["--n-gpu-layers"] = new("GpuLayers", ArgType.Int),
        ["-ncmoe"] = new("CpuMoe", ArgType.Int),
        ["--n-cpu-moe"] = new("CpuMoe", ArgType.Int),
        ["--moe-cache-mib"] = new("MoeCacheMib", ArgType.Int),
        ["--moe-cache-fit"] = new("MoeCacheFit", ArgType.BoolSimple),
        ["--moe-cache-cpu-share"] = new("MoeCacheCpuShare", ArgType.Double),
        ["--cache-disk"] = new("CacheDisk", ArgType.String),
        ["-cdisk"] = new("CacheDisk", ArgType.String),
        ["--cache-disk-max-size"] = new("CacheDiskMaxSize", ArgType.Int),
        ["--cache-disk-min-tokens"] = new("CacheDiskMinTokens", ArgType.Int),
        ["--cache-ram"] = new("CacheRam", ArgType.Int),
        ["-cram"] = new("CacheRam", ArgType.Int),
        ["-ncffn"] = new("CpuFfn", ArgType.Int),
        ["--n-cpu-ffn"] = new("CpuFfn", ArgType.Int),
        ["--temp"] = new("Temperature", ArgType.Double),
        ["--temperature"] = new("Temperature", ArgType.Double),
        ["-n"] = new("MaxTokens", ArgType.Int),
        ["--predict"] = new("MaxTokens", ArgType.Int),
        ["--n-predict"] = new("MaxTokens", ArgType.Int),
        ["-b"] = new("BatchSize", ArgType.Int),
        ["--batch-size"] = new("BatchSize", ArgType.Int),
        ["-ub"] = new("UBatchSize", ArgType.Int),
        ["--ubatch-size"] = new("UBatchSize", ArgType.Int),
        ["--min-p"] = new("MinP", ArgType.Double),
        ["-mm"] = new("MmprojPath", ArgType.String),
        ["--mmproj"] = new("MmprojPath", ArgType.String),
        ["--mmproj-offload"] = new("MmprojOffload", ArgType.BoolFlag),
        ["--no-mmproj-offload"] = new("MmprojOffload", ArgType.BoolFlagInverted),
        ["-ctk"] = new("CacheTypeK", ArgType.String),
        ["--cache-type-k"] = new("CacheTypeK", ArgType.String),
        ["-ctv"] = new("CacheTypeV", ArgType.String),
        ["--cache-type-v"] = new("CacheTypeV", ArgType.String),
        ["--top-k"] = new("TopK", ArgType.Int),
        ["--top-p"] = new("TopP", ArgType.Double),
        ["--repeat-penalty"] = new("RepeatPenalty", ArgType.Double),
        ["-fa"] = new("FlashAttention", ArgType.BoolOnOff),
        ["--flash-attn"] = new("FlashAttention", ArgType.BoolOnOff),
        ["--webui"] = new("EnableWebUI", ArgType.BoolFlag),
        ["--no-webui"] = new("EnableWebUI", ArgType.BoolFlagInverted),
        ["--embedding"] = new("EmbeddingMode", ArgType.BoolFlag),
        ["--embeddings"] = new("EmbeddingMode", ArgType.BoolFlag),
        ["--slots"] = new("EnableSlots", ArgType.BoolFlag),
        ["--no-slots"] = new("EnableSlots", ArgType.BoolFlagInverted),
        ["--metrics"] = new("EnableMetrics", ArgType.BoolFlag),
        ["--api-key"] = new("ApiKey", ArgType.String),
        ["--log-file"] = new("LogFilePath", ArgType.String),
        ["-v"] = new("VerboseLogging", ArgType.BoolSimple),
        ["--verbose"] = new("VerboseLogging", ArgType.BoolSimple),
        ["-a"] = new("Alias", ArgType.String),
        ["--alias"] = new("Alias", ArgType.String),

        ["-np"] = new("ParallelSlots", ArgType.Int),
        ["--parallel"] = new("ParallelSlots", ArgType.Int),
        ["--kv-unified-per-slot"] = new("ContextPerSlot", ArgType.Int),

        ["-cb"] = new("ContBatching", ArgType.BoolFlag),
        ["--cont-batching"] = new("ContBatching", ArgType.BoolFlag),
        ["-nocb"] = new("ContBatching", ArgType.BoolFlagInverted),
        ["--no-cont-batching"] = new("ContBatching", ArgType.BoolFlagInverted),

        ["-to"] = new("Timeout", ArgType.Int),
        ["--timeout"] = new("Timeout", ArgType.Int),

        ["--cache-prompt"] = new("CachePrompt", ArgType.BoolFlag),
        ["--no-cache-prompt"] = new("CachePrompt", ArgType.BoolFlagInverted),

        ["--mlock"] = new("Mlock", ArgType.BoolSimple),

        ["--mmap"] = new("Mmap", ArgType.BoolFlag),
        ["--no-mmap"] = new("Mmap", ArgType.BoolFlagInverted),

        ["-rea"] = new("Reasoning", ArgType.BoolOnOff),
        ["--reasoning"] = new("Reasoning", ArgType.BoolOnOff),

        ["--reasoning-budget"] = new("ReasoningBudget", ArgType.Int),
        ["--reasoning-effort"] = new("ReasoningEffort", ArgType.String),
        ["--reasoning-preserve"] = new("ReasoningPreserve", ArgType.BoolFlag),
        ["--no-reasoning-preserve"] = new("ReasoningPreserve", ArgType.BoolFlagInverted),
        ["--jinja"] = new("Jinja", ArgType.BoolFlag),
        ["--no-jinja"] = new("Jinja", ArgType.BoolFlagInverted),

        ["-s"] = new("Seed", ArgType.Int),
        ["--seed"] = new("Seed", ArgType.Int),

        ["--presence-penalty"] = new("PresencePenalty", ArgType.Double),

        ["--frequency-penalty"] = new("FrequencyPenalty", ArgType.Double),

        ["--context-shift"] = new("ContextShift", ArgType.BoolFlag),
        ["--no-context-shift"] = new("ContextShift", ArgType.BoolFlagInverted),

        ["--spec-type"] = new("SpecType", ArgType.String),

        ["-md"] = new("SpecDraftModel", ArgType.String),
        ["--spec-draft-model"] = new("SpecDraftModel", ArgType.String),
        ["--model-draft"] = new("SpecDraftModel", ArgType.String),

        ["-ngld"] = new("SpecDraftGpuLayers", ArgType.String),
        ["--spec-draft-ngl"] = new("SpecDraftGpuLayers", ArgType.String),
        ["--gpu-layers-draft"] = new("SpecDraftGpuLayers", ArgType.String),
        ["--n-gpu-layers-draft"] = new("SpecDraftGpuLayers", ArgType.String),

        ["--spec-draft-n-max"] = new("SpecDraftNMax", ArgType.Int),
        ["--spec-draft-n-min"] = new("SpecDraftNMin", ArgType.Int),

        ["--spec-draft-p-split"] = new("SpecDraftPSplit", ArgType.Double),
        ["--draft-p-split"] = new("SpecDraftPSplit", ArgType.Double),

        ["--spec-draft-p-min"] = new("SpecDraftPMin", ArgType.Double),
        ["--draft-p-min"] = new("SpecDraftPMin", ArgType.Double),

        ["-hf"] = new("HfRepo", ArgType.String),
        ["-hfr"] = new("HfRepo", ArgType.String),
        ["--hf-repo"] = new("HfRepo", ArgType.String),
        ["-hff"] = new("HfFile", ArgType.String),
        ["--hf-file"] = new("HfFile", ArgType.String),
        ["--offline"] = new("Offline", ArgType.BoolSimple),
        ["-hfd"] = new("HfRepoDraft", ArgType.String),
        ["-hfrd"] = new("HfRepoDraft", ArgType.String),
        ["--hf-repo-draft"] = new("HfRepoDraft", ArgType.String),

        ["--mcp-servers-config"] = new("McpConfigPath", ArgType.String),
    };

    public static ArgType? GetArgType(string propertyName)
    {
        foreach (var mapping in KnownArguments.Values)
        {
            if (string.Equals(mapping.PropertyName, propertyName, StringComparison.Ordinal))
                return mapping.Type;
        }
        return null;
    } 

    public static List<string> GetFlagsForProperty(string propertyName)
    {
        var flags = new List<string>();
        foreach (var kv in KnownArguments)
        {
            if (string.Equals(kv.Value.PropertyName, propertyName, StringComparison.Ordinal))
                flags.Add(kv.Key);
        }
        return flags;
    }

    public static readonly Dictionary<string, string[]> MutuallyExclusiveGroups = new()
    {
        ["-fa"] = new[] { "-fa", "--flash-attn" },
        ["--flash-attn"] = new[] { "-fa", "--flash-attn" },
        ["--webui"] = new[] { "--webui", "--no-webui" },
        ["--no-webui"] = new[] { "--webui", "--no-webui" },
        ["--embedding"] = new[] { "--embedding", "--embeddings" },
        ["--embeddings"] = new[] { "--embedding", "--embeddings" },
        ["--slots"] = new[] { "--slots", "--no-slots" },
        ["--no-slots"] = new[] { "--slots", "--no-slots" },
        ["-cb"] = new[] { "-cb", "--cont-batching", "-nocb", "--no-cont-batching" },
        ["--cont-batching"] = new[] { "-cb", "--cont-batching", "-nocb", "--no-cont-batching" },
        ["-nocb"] = new[] { "-cb", "--cont-batching", "-nocb", "--no-cont-batching" },
        ["--no-cont-batching"] = new[] { "-cb", "--cont-batching", "-nocb", "--no-cont-batching" },
        ["--cache-prompt"] = new[] { "--cache-prompt", "--no-cache-prompt" },
        ["--no-cache-prompt"] = new[] { "--cache-prompt", "--no-cache-prompt" },
        ["--mmap"] = new[] { "--mmap", "--no-mmap" },
        ["--no-mmap"] = new[] { "--mmap", "--no-mmap" },
        ["--context-shift"] = new[] { "--context-shift", "--no-context-shift" },
        ["--no-context-shift"] = new[] { "--context-shift", "--no-context-shift" },

        ["-md"] = new[] { "-md", "--spec-draft-model", "--model-draft" },
        ["--spec-draft-model"] = new[] { "-md", "--spec-draft-model", "--model-draft" },
        ["--model-draft"] = new[] { "-md", "--spec-draft-model", "--model-draft" },

        ["-ngld"] = new[] { "-ngld", "--spec-draft-ngl", "--gpu-layers-draft", "--n-gpu-layers-draft" },
        ["--spec-draft-ngl"] = new[] { "-ngld", "--spec-draft-ngl", "--gpu-layers-draft", "--n-gpu-layers-draft" },
        ["--gpu-layers-draft"] = new[] { "-ngld", "--spec-draft-ngl", "--gpu-layers-draft", "--n-gpu-layers-draft" },
        ["--n-gpu-layers-draft"] = new[] { "-ngld", "--spec-draft-ngl", "--gpu-layers-draft", "--n-gpu-layers-draft" },

        ["--spec-draft-p-split"] = new[] { "--spec-draft-p-split", "--draft-p-split" },
        ["--draft-p-split"] = new[] { "--spec-draft-p-split", "--draft-p-split" },

        ["--spec-draft-p-min"] = new[] { "--spec-draft-p-min", "--draft-p-min" },
        ["--draft-p-min"] = new[] { "--spec-draft-p-min", "--draft-p-min" },
    };
}

public class ArgumentMapping
{
    public string PropertyName { get; }
    public ArgType Type { get; }

    public ArgumentMapping(string propertyName, ArgType type)
    {
        PropertyName = propertyName;
        Type = type;
    }
}

public enum ArgType
{
    String,
    Int,
    Double,
    BoolOnOff,
    BoolFlag,
    BoolFlagInverted,
    BoolSimple
}

public static class ServerConfigurationExtensions
{
    public static ServerConfiguration? ParseFromCommandLine(string args)
    {
        if (string.IsNullOrWhiteSpace(args))
            return null;

        var parsedArgs = CommandLineParser.ParseArguments(args);
        return ParseFromTokens(parsedArgs);
    }

    public static ServerConfiguration? ParseFromTokens(List<string> parsedArgs)
    {
        if (parsedArgs == null || parsedArgs.Count == 0)
            return null;

        var config = new ServerConfiguration();
        var argValues = CommandLineParser.GetArgumentValues(parsedArgs);
        var argFlags = CommandLineParser.GetArgumentFlags(parsedArgs);

        foreach (var kvp in argValues)
        {
            var arg = kvp.Key;
            var value = kvp.Value;

            if (!ServerConfiguration.KnownArguments.TryGetValue(arg, out var mapping))
                continue;

            switch (mapping.Type)
            {
                case ArgType.String:
                    var stringValue = value ?? "";
                    if (CommandLineBuilder.IsPathProperty(mapping.PropertyName))
                    {
                        stringValue = CommandLineBuilder.UnescapePath(stringValue);
                    }
                    SetProperty(config, mapping.PropertyName, stringValue);
                    break;
                case ArgType.Int:
                    if (int.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var intVal))
                        SetProperty(config, mapping.PropertyName, intVal);
                    break;
                case ArgType.Double:
                    if (double.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var doubleVal))
                        SetProperty(config, mapping.PropertyName, doubleVal);
                    break;
                case ArgType.BoolOnOff:
                    if (value != null)
                        SetProperty(config, mapping.PropertyName, value.Equals("on", StringComparison.OrdinalIgnoreCase));
                    break;
            }
        }

        foreach (var flag in argFlags)
        {
            if (!ServerConfiguration.KnownArguments.TryGetValue(flag, out var mapping))
                continue;

            switch (mapping.Type)
            {
                case ArgType.BoolFlag:
                    SetProperty(config, mapping.PropertyName, true);
                    break;
                case ArgType.BoolFlagInverted:
                    SetProperty(config, mapping.PropertyName, false);
                    break;
                case ArgType.BoolSimple:
                    SetProperty(config, mapping.PropertyName, true);
                    break;
            }
        }

        var unknownArgs = new List<string>();
        for (int i = 0; i < parsedArgs.Count; i++)
        {
            var arg = parsedArgs[i];
            if (!CommandLineParser.IsFlag(arg))
                continue;

            if (ServerConfiguration.KnownArguments.ContainsKey(arg))
                continue;

            unknownArgs.Add(arg);

            if (i + 1 < parsedArgs.Count && !CommandLineParser.IsFlag(parsedArgs[i + 1]))
            {
                var val = parsedArgs[++i];
                if (val.Contains(' ') || val.Contains('\t') || val.Contains('"') || val.Contains('\''))
                {
                    unknownArgs.Add(CommandLineBuilder.QuoteValue(val));
                }
                else
                {
                    unknownArgs.Add(val);
                }
            }
        }

        if (unknownArgs.Count > 0)
        {
            config.CustomArguments = string.Join(" ", unknownArgs);
        }

        return config;
    }

    public static bool DisablesJinja(this ServerConfiguration config)
    {
        if (config == null) return false;

        var normalized = CommandLineParser.NormalizeSpecialCharacters(config.CustomArguments);
        if (!string.IsNullOrWhiteSpace(normalized))
        {
            var values = CommandLineParser.GetArgumentValues(CommandLineParser.ParseArguments(normalized));

            bool Enabled(string flag) =>
                values.ContainsKey(flag)
                && (config.CustomArgumentToggleStates == null
                    || !config.CustomArgumentToggleStates.TryGetValue(flag, out var on)
                    || on);

            if (Enabled("--no-jinja")) return true;
            if (Enabled("--jinja")) return false;
        }

        return config.Jinja == false;
    }

    private static void SetProperty(ServerConfiguration config, string propertyName, object value)
    {
        var prop = typeof(ServerConfiguration).GetProperty(propertyName);
        if (prop != null && prop.CanWrite)
        {
            prop.SetValue(config, value);
        }
    }
}