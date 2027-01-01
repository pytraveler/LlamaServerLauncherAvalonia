using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using LlamaServerLauncher.Models;
using LlamaServerLauncher.Models.Optimization;
using LlamaServerLauncher.Services;
using LlamaServerLauncher.Services.Optimization;

public static class MemoryTuningTests
{
    public static void Run(Harness h)
    {
        h.Section("Memory tuning and disk prompt cache");
        var profile = new ServerConfiguration
        {
            ModelPath = "x.gguf", MoeCacheFit = true, MoeCacheCpuShare = .25, MoeCacheMib = 1024,
            CacheRam = 512, CacheDisk = @"C:\Cache folder\prompts", CacheDiskMaxSize = -1,
            CacheDiskMinTokens = 0,
        };
        var command = CommandLineBuilder.Build(profile);
        h.Check("cache arguments are culture independent", command.Contains("--moe-cache-cpu-share 0.25")
            && command.Contains("--moe-cache-fit") && command.Contains("--cache-ram 512"), command);
        var parsed = ServerConfigurationExtensions.ParseFromCommandLine(command)!;
        h.Check("cache command roundtrip", parsed.CacheDisk == profile.CacheDisk && parsed.CacheDiskMaxSize == -1
            && parsed.CacheDiskMinTokens == 0 && parsed.MoeCacheFit && parsed.MoeCacheCpuShare == .25, command);
        var clone = JsonSerializer.Deserialize<ServerConfiguration>(JsonSerializer.Serialize(profile.Clone()))!;
        h.Check("cache clone and JSON", CommandLineBuilder.Build(clone) == command, command);
        h.Check("old profile leaves new flags unset", !CommandLineBuilder.Build(
            JsonSerializer.Deserialize<ServerConfiguration>("{}")!).Contains("cache-"), "old profile");
        var legacy = CommandLineBuilder.Build(profile, new() { "-m", "-cram" });
        h.Check("old build filters cache flags", !legacy.Contains("cache-") && legacy.Contains("-cram 512"), legacy);
        var dense = CommandLineBuilder.ForModel(profile, new GgufModelInfo { Architecture = "llama" });
        h.Check("dense suppresses cache fit and share without editing profile", !CommandLineBuilder.Build(dense).Contains("--moe-cache")
            && profile.MoeCacheFit && profile.MoeCacheCpuShare == .25, "dense");
        var existing = new ServerConfiguration { CustomArguments = "--moe-cache-fit --moe-cache-cpu-share 0.1 --moe-cache-mib 512 --other 1" };
        var withoutCache = CommandLineBuilder.Build(CommandLineBuilder.ForModel(existing, new GgufModelInfo { Architecture = "llama" }));
        h.Check("dense suppresses existing custom cache flags only", !withoutCache.Contains("--moe-cache") && withoutCache.Contains("--other 1")
            && CommandLineBuilder.Build(existing).Contains("--moe-cache-fit"), withoutCache);
        var aliases = ServerConfigurationExtensions.ParseFromCommandLine("-cdisk \"/home/a b\" -cram 0")!;
        h.Check("disk alias and disabled RAM", aliases.CacheDisk == "/home/a b" && PromptCache.Validate(aliases) == "DiskDisabled", aliases.CacheDisk);
        aliases.CacheRam = -1;
        aliases.CacheDiskMaxSize = 0;
        h.Check("zero disk quota rejected", PromptCache.Validate(aliases) == "DiskLimits", "0");
        aliases.CacheDiskMaxSize = 5;
        aliases.CacheDiskMinTokens = -1;
        h.Check("negative token limit rejected", PromptCache.Validate(aliases) == "DiskLimits", "-1");
        aliases.CacheDiskMinTokens = 0;
        aliases.MoeCacheCpuShare = 1.01;
        h.Check("invalid CPU share rejected", PromptCache.Validate(aliases) == "DiskLimits", "1.01");
        aliases.MoeCacheCpuShare = 1;
        h.Check("valid endpoints allowed", PromptCache.Validate(aliases) == null, "1 / 0");
        profile.CustomArguments = "-cram 17 --moe-cache-cpu-share 0.5";
        var custom = CommandLineBuilder.Build(profile);
        h.Check("custom alias overrides form", custom.Contains("--cache-ram 17") && custom.Contains("--moe-cache-cpu-share 0.5")
            && !custom.Contains("0.25") && !custom.Contains("512"), custom);

        var root = Directory.CreateTempSubdirectory("corrallama-cache-");
        try
        {
            aliases.CacheDisk = Path.Combine(root.FullName, "missing");
            h.Check("missing disk folder rejected", PromptCache.Validate(aliases, true) == "DiskMissing", "missing");
            aliases.CacheDisk = root.FullName;
            h.Check("writable directory probed without residue", PromptCache.Validate(aliases, true) == null && !root.EnumerateFiles().Any(), "empty");
            var docker = CommandLineBuilder.BuildDockerCommand(aliases);
            h.Check("Docker rewrites and mounts cache folder", docker.Contains(root.FullName + ":/prompt-cache")
                && docker.Contains("--cache-disk \"/prompt-cache\""), docker);
            string Entry(char c) => Path.Combine(root.FullName, new string(c, 16) + "-" + new string(c, 32) + ".cache");
            string unrelated = Path.Combine(root.FullName, "other.cache");
            File.WriteAllText(Entry('a'), "abc");
            File.WriteAllText(Entry('b'), "def");
            File.WriteAllText(unrelated, "user");
            var snapshot = PromptCache.Scan(root.FullName);
            h.Check("only llama.cpp filenames counted", snapshot.Count == 2 && snapshot.Sum(f => f.Length) == 6, "2");
            File.WriteAllText(Entry('c'), "new");
            File.AppendAllText(Entry('b'), "changed");
            PromptCache.Clear(root.FullName, snapshot);
            h.Check("only confirmed unchanged files removed", !File.Exists(Entry('a')) && File.Exists(Entry('b'))
                && File.Exists(Entry('c')) && File.Exists(unrelated), "safe clear");
        }
        finally { root.Delete(true); }

        var memory = new ServerMemoryAccumulator();
        memory.Add("common_moe_cache_fit: same as: --moe-cache-mib 512 --moe-cache-cpu-share 0.25");
        memory.Add("load_tensors: offloaded 10/32 layers to GPU");
        memory.Add("load_tensors: CUDA0 model buffer size = 1024.00 MiB");
        memory.Add("llama_kv_cache: CUDA0 KV buffer size = 128.00 MiB");
        memory.Add("srv load_model: initializing, n_slots = 2, n_ctx_slot = 2048, kv_unified = 'false'");
        var result = new BenchmarkResult { TgTs = 10, PpTs = 40, Memory = memory.Snapshot() };
        h.Check("MoE fit output retained", result.Memory.MoeSettings?.Contains("0.25") == true, "same as");
        h.Check("balanced harmonic mean", result.MetricValue(BenchMetric.Balanced) == 16, "16");
        h.Check("measured context", result.MetricValue(BenchMetric.Context) == 4096, "4096");
        h.Check("measured GPU buffers", result.VramMiB == 1152, "1152");
        memory.Reset();
        h.Check("new server clears MoE output", memory.Snapshot().MoeSettings == null, "reset");
        var missing = new BenchmarkResult();
        var smaller = new BenchmarkResult { Memory = new ServerMemoryReport { Source = ServerMemorySource.Buffers, WeightBytes = 1048576 } };
        h.Check("prefer lower VRAM and reject missing data", smaller.MetricValue(BenchMetric.MinVram) > result.MetricValue(BenchMetric.MinVram)
            && missing.MetricValue(BenchMetric.MinVram) == 0, "VRAM score");
        var args = new BenchArgs { ModelPath = "model", MoeCacheMib = 500, MoeCacheCpuShare = .5, NCpuMoe = 7, ParallelSlots = 1 };
        string argv = string.Join(' ', ServerArgvBuilder.Build(args, 8080));
        h.Check("HTTP MoE parameters", argv.Contains("--moe-cache-mib 500") && argv.Contains("--moe-cache-cpu-share 0.5")
            && argv.Contains("--n-cpu-moe 7") && argv.Contains("-np 1"), argv);
        var launch = ServerArgvBuilder.Build(args, 0, supportedFlags: new() { "-lv" }, benchmark: false);
        h.Check("launch preview omits probe flags", !launch.Contains("--port") && !launch.Contains("-lv"), string.Join(" ", launch));
        var ffn = new BenchArgs { ModelPath = "model", CpuFfn = 0 };
        h.Check("HTTP can compare FFN off", ServerArgvBuilder.Build(ffn, 1234).Contains("--n-cpu-ffn"), "off");
    }
}
