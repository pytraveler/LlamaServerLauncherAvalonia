using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LlamaServerLauncher.Models;
using LlamaServerLauncher.Models.Optimization;
using LlamaServerLauncher.Resources;
using LlamaServerLauncher.Optimization.Samplers;
using LlamaServerLauncher.Optimization.Storage;
using LlamaServerLauncher.Optimization.Study;
using LlamaServerLauncher.Optimization.Trial;

namespace LlamaServerLauncher.Services.Optimization;

public sealed class OptimizationService
{
    private const string PBatch = "batch";
    private const string PUBatch = "ubatch";
    private const string PThreads = "threads";
    private const string PGpuLayers = "gpu_layers";
    private const string PNCpuMoe = "n_cpu_moe";
    private const string PFlashAttn = "flash_attn";
    private const string POverride = "override_tensor";

    private const int CompareNGen = BenchCommandBuilder.CompareNGen;
    private const int CompareNPrompt = BenchCommandBuilder.CompareNPrompt;
    private const int CompareRepeat = BenchCommandBuilder.CompareRepeat;

    private readonly LogService? _log;

    public OptimizationService(LogService? log = null)
    {
        _log = log;
    }

    internal static string? ResolveServerPath(string? path) =>
        LlamaServerService.ResolveExecutablePath(string.IsNullOrWhiteSpace(path) ? "llama-server" : path);

    public async Task<OptimizationResult> RunAsync(
        OptimizationOptions opts,
        IProgress<OptimizationProgress>? progress,
        CancellationToken ct)
    {
        bool http = opts.UseHttpBenchmark;

        var profile = opts.Profile?.ModelPath == opts.ModelPath ? opts.Profile : null;
        bool memoryGoal = opts.Metric is BenchMetric.Context or BenchMetric.MinVram;
        if (!http && (memoryGoal || opts.TuneCpuFfn || opts.TuneMoeCache || opts.TuneKv))
            throw new InvalidOperationException(LocalizedStrings.Instance.OptNeedsHttp);
        if (opts.NTrials < 1 || opts.Repeat < 1 || opts.NTokens < 1)
            throw new InvalidOperationException(LocalizedStrings.Instance.OptNoSamples);
        var info = await Task.Run(() => GgufMetadataService.TryRead(opts.ModelPath), ct);
        opts.BlockCount = info?.BlockCount ?? 0;
        opts.ContextCeiling = Math.Min(opts.ContextSize ?? 131072, info?.MaxContext ?? int.MaxValue);
        if (opts.Metric == BenchMetric.Context && opts.ContextCeiling < 512)
            throw new InvalidOperationException(LocalizedStrings.Instance.OptContextLimit);
        HashSet<string>? flags = null;
        IConfigBenchmarker bench;
        LlamaBenchService? llamaBench = null;
        LlamaBenchCapabilities caps = LlamaBenchCapabilities.Default;
        string? benchPath = null;

        if (http)
        {
            var serverExe = ResolveServerPath(opts.LlamaServerExecutablePath);
            if (serverExe == null)
                throw new InvalidOperationException(LocalizedStrings.Instance.OptErrServerNotFound);
            var help = await LlamaHelpParserService.GetSupportedFlagsWithHelpAsync(serverExe);
            flags = help?.Flags;
            bool Has(string key) => flags?.Contains(key) == true;
            if (opts.TuneCpuFfn && (!Has("--n-cpu-ffn") || !CommandLineBuilder.LacksExperts(info) || opts.BlockCount <= 0)
                || opts.TuneMoeCache && (!Has("--moe-cache-mib") || !Has("--moe-cache-cpu-share")
                    || !Has("--n-cpu-moe") || info?.ExpertCount is not > 0 || opts.BlockCount <= 0 || opts.MaxCacheMiB < 1)
                || opts.TuneNCpuMoe && (!Has("--n-cpu-moe") || CommandLineBuilder.LacksExperts(info))
                || profile != null && CommandLineBuilder.ExtraShards(profile).Any() && !Has("--shard") && !Has("--ple"))
                throw new InvalidOperationException(LocalizedStrings.Instance.OptUnsupportedMemory);
            if (opts.TuneKv)
            {
                var types = LlamaHelpParserService.ParseCacheTypeValues(help?.HelpText ?? "");
                opts.KvChoices = new[] { "f16", "q8_0", "q4_0" }.Where(types.Contains).ToArray();
                if (opts.KvChoices.Length < 2 || !Has("-ctk") || !Has("-ctv"))
                    throw new InvalidOperationException(LocalizedStrings.Instance.OptUnsupportedMemory);
            }
            if (opts.NoMmap && ServerArgvBuilder.ResolveNoMmapFlag(flags) == null)
                throw new InvalidOperationException(LocalizedStrings.Instance.OptErrNoMmapUnavailable);
            if (opts.UseFit && flags != null && !flags.Contains("--fit-target") && !flags.Contains("-fitt"))
                progress?.Report(new OptimizationProgress { Phase = OptimizationPhase.NglEstimation,
                    Message = LocalizedStrings.Instance.OptWarnNoFitFlag });
            bench = new ServerBenchmarkService(serverExe, log: _log, noMmap: opts.NoMmap, supportedFlags: flags);
            _log?.Info($"OptimizationService: HTTP benchmark via real llama-server at {serverExe} (noMmap={opts.NoMmap})");
        }
        else
        {
            benchPath = LlamaBenchService.ResolveBenchPath(opts.LlamaBenchPath, opts.LlamaServerExecutablePath);
            if (benchPath == null)
                throw new InvalidOperationException(LocalizedStrings.Instance.OptErrBenchNotFound);
            caps = await LlamaBenchCapabilities.DetectAsync(benchPath);
            llamaBench = new LlamaBenchService(benchPath, caps, _log);
            bench = llamaBench;
            _log?.Info($"OptimizationService: using llama-bench at {benchPath} (flashAttn={caps.FlashAttn}, noWarmup={caps.SupportsNoWarmup}, fit={caps.SupportsFit})");
        }

        if (!http && opts.TuneNCpuMoe && !caps.SupportsNCpuMoe)
            throw new InvalidOperationException(LocalizedStrings.Instance.OptUnsupportedMemory);
        bool fitMode = !http && opts.UseFit && caps.SupportsFit && opts.ContextSize is { };
        bool fitOwnsNgl = http ? opts.UseFit : fitMode;

        if (!http)
        {
            if (opts.UseFit && !fitMode)
                progress?.Report(new OptimizationProgress { Phase = OptimizationPhase.NglEstimation,
                    Message = caps.SupportsFit
                        ? LocalizedStrings.Instance.OptWarnFitNoCtx
                        : LocalizedStrings.Instance.OptWarnNoFitFlag });

            if (opts.ContextSize is { } && !caps.SupportsCtxSize && !fitMode)
                progress?.Report(new OptimizationProgress { Phase = OptimizationPhase.NglEstimation,
                    Message = LocalizedStrings.Instance.OptWarnNoCtxFlag });
            if ((!string.IsNullOrWhiteSpace(opts.CacheTypeK) || !string.IsNullOrWhiteSpace(opts.CacheTypeV)) && !caps.SupportsCacheType)
                progress?.Report(new OptimizationProgress { Phase = OptimizationPhase.NglEstimation,
                    Message = LocalizedStrings.Instance.OptWarnNoCacheFlag });
        }

        int threadsHigh = opts.SearchSpace.Threads.High;
        var (nGen, nPrompt) = TokensFor(opts.Metric, opts.NTokens);

        bool customOverrides = false;
        string? loadMode = null;
        string[] shards = [];
        if (profile != null)
        {
            profile = CommandLineBuilder.ForModel(profile, info);
            var custom = CommandLineBuilder.ActiveCustomArguments(profile);
            customOverrides = custom.Keys.Any(key => key is "-ot" or "--override-tensor" or "--fit" or "-fit"
                or "--fit-target" or "-fitt" or "-lm" or "--load-mode"
                || ServerConfiguration.KnownArguments.TryGetValue(key, out var map)
                    && map.PropertyName is "ModelPath" or "CpuFfn" or "CpuMoe" or "GpuLayers" or "Threads"
                        or "BatchSize" or "UBatchSize" or "CacheTypeK" or "CacheTypeV" or "ContextSize"
                        or "MoeCacheMib" or "MoeCacheCpuShare" or "MoeCacheFit" or "FlashAttention");
            if (http)
            {
                shards = CommandLineBuilder.ExtraShards(profile).ToArray();
                loadMode = custom.GetValueOrDefault("--load-mode") ?? custom.GetValueOrDefault("-lm")
                    ?? CommandLineBuilder.LoadModeFor(profile.Mmap, profile.Mlock);
            }
            if (customOverrides)
                profile = ServerConfigurationExtensions.ParseFromCommandLine(CommandLineBuilder.Build(profile, flags)) ?? profile;
        }
        bool Supports(string flag) => flags?.Contains(flag) == true;
        var runtimeBase = new BenchArgs
        {
            ModelPath = opts.ModelPath,
            Shards = shards,
            LoadMode = loadMode,
            ContextPerSlot = http ? profile?.ContextPerSlot : null,
            MmprojOffload = http ? profile?.MmprojOffload : null,
            ParallelSlots = http ? profile?.ParallelSlots : null,
            CpuFfn = Supports("--n-cpu-ffn") ? profile?.CpuFfn : null,
            NCpuMoe = Supports("--n-cpu-moe") || caps.SupportsNCpuMoe ? profile?.CpuMoe : null,
            MoeCacheMib = Supports("--moe-cache-mib") ? profile?.MoeCacheMib : null,
            MoeCacheCpuShare = Supports("--moe-cache-cpu-share") ? profile?.MoeCacheCpuShare : null,
            MoeCacheFit = Supports("--moe-cache-fit") && profile?.MoeCacheFit == true,
            CtxSize = opts.ContextSize,
            CacheTypeK = opts.CacheTypeK,
            CacheTypeV = opts.CacheTypeV,
            MmprojPath = opts.MmprojPath,
            UseFit = http ? opts.UseFit : fitMode,
            FitMarginMiB = opts.FitMarginMiB,
        };

        var baseline = runtimeBase;
        if (profile != null)
        {
            baseline = runtimeBase with
            {
                Threads = profile.Threads, BatchSize = profile.BatchSize, UBatchSize = profile.UBatchSize,
                GpuLayers = profile.GpuLayers, FlashAttn = profile.FlashAttention,
                UseFit = runtimeBase.UseFit && profile.GpuLayers == null,
                CacheTypeK = profile.CacheTypeK, CacheTypeV = profile.CacheTypeV,
                CtxSize = opts.Metric == BenchMetric.Context ? profile.ContextSize : runtimeBase.CtxSize,
            };
        }
        int nglMax;
        if (fitOwnsNgl)
        {
            nglMax = 0;
        }
        else if (opts.NglMax is { } given)
        {
            nglMax = given;
        }
        else if (http)
        {
            nglMax = opts.SearchSpace.GpuLayers.High;
        }
        else
        {
            progress?.Report(new OptimizationProgress { Phase = OptimizationPhase.NglEstimation, Message = LocalizedStrings.Instance.OptProgEstimatingNgl });
            var nglEstimator = new NglEstimator(llamaBench!, _log);
            var nglProbe = runtimeBase with { Threads = threadsHigh, NGen = 1, NPrompt = 1, Repeat = 1 };
            nglMax = await nglEstimator.EstimateMaxAsync(
                nglProbe, opts.SearchSpace.GpuLayers.High, opts.NglTimeoutSeconds,
                new Progress<int>(n => progress?.Report(new OptimizationProgress
                {
                    Phase = OptimizationPhase.NglEstimation,
                    Message = string.Format(LocalizedStrings.Instance.OptProgProbingNgl, n)
                })),
                ct);
        }
        var ss = fitOwnsNgl ? opts.SearchSpace : opts.SearchSpace.WithGpuLayersHigh(nglMax);

        if (!http && !opts.NoWarmup)
        {
            progress?.Report(new OptimizationProgress { Phase = OptimizationPhase.Warmup, Message = LocalizedStrings.Instance.OptProgWarmup });
            var warmup = new WarmupService(llamaBench!, _log);
            await warmup.WarmupAsync(
                runtimeBase, nglMax, threadsHigh, opts.Metric, opts.NWarmupRuns, opts.NWarmupTokens, opts.BenchTimeoutSeconds,
                new Progress<WarmupProgress>(w => progress?.Report(new OptimizationProgress
                {
                    Phase = OptimizationPhase.Warmup,
                    Message = string.Format(LocalizedStrings.Instance.OptProgWarmupResult, w.Run, w.TotalRuns, w.TokensPerSec.ToString("F1", CultureInfo.InvariantCulture))
                })),
                ct);
        }

        var storage = new InMemoryStorage();

        var study1 = Study.Create(storage, new TPESampler(), StudyDirection.Maximize, studyName: "stage1");
        await RunNumericStageAsync(study1, 1, opts.NTrials, ss, opts, bench, runtimeBase, nGen, nPrompt,
            fixedFlash: null, fixedOverridePattern: null, fitOwnsNgl, progress, ct);
        var best1 = RequireBest(study1, "Stage 1");

        var first = (BenchArgs)best1.UserAttrs["args"];

        bool scan = opts.OverrideMode == OverrideMode.Scan;
        bool kvQuantized = IsQuantizedCache(first.CacheTypeK) || IsQuantizedCache(first.CacheTypeV);
        var flashChoices = kvQuantized ? new object[] { true } : new object[] { false, true };
        var overrideKeys = scan ? OverridePatterns.Keys : new[] { "none" };

        var gridSpace = new List<KeyValuePair<string, IReadOnlyList<object>>>
        {
            new(PFlashAttn, flashChoices),
        };
        if (scan)
            gridSpace.Add(new(POverride, overrideKeys.Cast<object>().ToList()));

        var grid = new GridSampler(gridSpace);
        var study2 = Study.Create(storage, grid, StudyDirection.Maximize, studyName: "stage2");
        await RunCategoricalStageAsync(study2, grid.GridSize, scan, opts, bench, first, progress, ct);
        var best2 = RequireBest(study2, "Stage 2");

        bool? best2Flash = GetBool(best2, PFlashAttn);
        string best2OverrideKey = best2.Params.TryGetValue(POverride, out var ovk) ? (string)ovk : "none";
        string best2OverridePattern = OverridePatterns.PatternFor(best2OverrideKey);

        var study3 = Study.Create(storage, new TPESampler(), StudyDirection.Maximize, studyName: "stage3");
        await RunNumericStageAsync(study3, 3, opts.NTrials, ss, opts, bench, runtimeBase, nGen, nPrompt,
            fixedFlash: best2Flash, fixedOverridePattern: best2OverridePattern, fitOwnsNgl, progress, ct);
        var winner = Ranked(study1.Trials.Concat(study2.Trials).Concat(study3.Trials)).First();
        var selected = (BenchArgs)winner.UserAttrs["args"];
        int finalBatch = selected.BatchSize!.Value;
        int finalUBatch = selected.UBatchSize!.Value;
        int finalThreads = selected.Threads!.Value;
        int? finalNgl = selected.GpuLayers;
        int? finalNCpuMoe = selected.NCpuMoe;
        best2Flash = selected.FlashAttn;
        best2OverridePattern = selected.OverridePattern ?? "";
        if (best2OverridePattern.Length == 0) best2OverrideKey = "none";
        double bestValue = winner.Value ?? 0.0;

        progress?.Report(new OptimizationProgress { Phase = OptimizationPhase.Comparison, Message = LocalizedStrings.Instance.OptProgComparison });
        var optimizedArgs = selected with { Repeat = CompareRepeat, NGen = CompareNGen, NPrompt = CompareNPrompt };
        var optResult = await TryComparisonResultAsync(bench, optimizedArgs, opts, ct);
        double? optimizedValue = optResult?.MetricValue(opts.Metric);
        if (fitMode && optResult?.GpuLayers is { } fittedNgl && fittedNgl >= 0)
            finalNgl = fittedNgl;

        var defaultArgs = baseline with
        {
            Repeat = CompareRepeat,
            NGen = CompareNGen,
            NPrompt = CompareNPrompt,
        };
        var defResult = await TryComparisonResultAsync(bench, defaultArgs, opts, ct);
        double? defaultValue = defResult?.MetricValue(opts.Metric);

        double? improvementPct = (optimizedValue is { } o && defaultValue is { } d && d > 0)
            ? (o - d) / d * 100.0
            : null;

        bool improvedOverBaseline = optimizedValue is > 0 && defaultValue is > 0 && optimizedValue > defaultValue;
        if (opts.Metric == BenchMetric.MinVram)
        {
            bool comparable = optResult?.Memory?.ContextSize is > 0
                && optResult.Memory.ContextSize == defResult?.Memory?.ContextSize;
            improvedOverBaseline &= comparable;
            improvementPct = comparable && defResult?.VramMiB is > 0 && optResult?.VramMiB is double measured
                ? (defResult.VramMiB - measured) / defResult.VramMiB * 100 : null;
        }

        int? recommendedCtx = null;
        if (opts.Metric == BenchMetric.Context && optResult?.Memory?.ContextSize is > 0)
            recommendedCtx = selected.CtxSize;
        if (!http && opts.EstimateContext)
        {
            progress?.Report(new OptimizationProgress { Phase = OptimizationPhase.ContextEstimation, Message = LocalizedStrings.Instance.OptProgEstimatingCtx });
            var ctxEstimator = new ContextEstimator(llamaBench!, _log);
            var ctxProbe = selected with
            {
                GpuLayers = finalNgl,
                BatchSize = finalBatch,
                UBatchSize = finalUBatch,
                FlashAttn = best2Flash,
                NGen = 1,
                NPrompt = 1,
                Repeat = 1,
            };
            recommendedCtx = await ctxEstimator.EstimateMaxAsync(
                ctxProbe,
                progress: new Progress<int>(c => progress?.Report(new OptimizationProgress
                {
                    Phase = OptimizationPhase.ContextEstimation,
                    Message = string.Format(LocalizedStrings.Instance.OptProgProbingCtx, c)
                })),
                ct: ct);
        }

        string serverExeForCmd = string.IsNullOrWhiteSpace(opts.LlamaServerExecutablePath)
            ? "llama-server"
            : opts.LlamaServerExecutablePath!;
        string serverCmd = BenchCommandBuilder.BuildServer(serverExeForCmd, opts.ModelPath, finalThreads, finalBatch, finalUBatch, finalNgl,
            best2Flash, best2OverridePattern, recommendedCtx, finalNCpuMoe);

        string optimizedBenchCmd = bench.Describe(optimizedArgs);
        string defaultBenchCmd = bench.Describe(defaultArgs);
        if (bench is ServerBenchmarkService server)
            serverCmd = server.DescribeLaunch(optimizedArgs);
        else if (llamaBench != null)
        {
            optimizedBenchCmd = CommandLineBuilder.QuoteValue(llamaBench.BenchExePath) + " " + optimizedBenchCmd;
            defaultBenchCmd = CommandLineBuilder.QuoteValue(llamaBench.BenchExePath) + " " + defaultBenchCmd;
        }

        progress?.Report(new OptimizationProgress { Phase = OptimizationPhase.Done, Message = LocalizedStrings.Instance.OptDone });

        return new OptimizationResult
        {
            Baseline = defResult, Measured = optResult, Selected = selected,
            ComparedProfile = profile != null, Http = http, NoMmap = opts.NoMmap,
            HasCustomOverrides = customOverrides, TuneCpuFfn = opts.TuneCpuFfn, TuneMoeCache = opts.TuneMoeCache,
            Metric = opts.Metric,
            Threads = finalThreads,
            BatchSize = finalBatch,
            UBatchSize = finalUBatch,
            GpuLayers = finalNgl,
            NCpuMoe = finalNCpuMoe,
            FlashAttn = best2Flash,
            OverrideKey = best2OverrideKey == "none" ? null : best2OverrideKey,
            OverridePattern = string.IsNullOrEmpty(best2OverridePattern) ? null : best2OverridePattern,
            BestValue = bestValue,
            RecommendedCtxSize = recommendedCtx,
            OptimizedServerCmd = serverCmd,
            OptimizedBenchCmd = optimizedBenchCmd,
            DefaultBenchCmd = defaultBenchCmd,
            OptimizedBenchValue = optimizedValue,
            DefaultBenchValue = defaultValue,
            ImprovementPct = improvementPct,
            ImprovedOverBaseline = improvedOverBaseline,
        };
    }


    private async Task RunNumericStageAsync(
        Study study, int stageNum, int nTrials, SearchSpace ss, OptimizationOptions opts,
        IConfigBenchmarker bench, BenchArgs runtime, int nGen, int nPrompt,
        bool? fixedFlash, string? fixedOverridePattern, bool fitOwnsNgl,
        IProgress<OptimizationProgress>? progress, CancellationToken ct)
    {
        var phase = stageNum == 1 ? OptimizationPhase.Stage1 : OptimizationPhase.Stage3;
        double bestSoFar = double.NegativeInfinity;

        await study.OptimizeAsync(async trial =>
        {
            int batch = trial.SuggestInt(PBatch, ss.Batch.Low, ss.Batch.High);
            int ubatch = trial.SuggestInt(PUBatch, ss.UBatch.Low, ss.UBatch.High);
            int threads = trial.SuggestInt(PThreads, ss.Threads.Low, ss.Threads.High);
            int? ngl = fitOwnsNgl ? null : trial.SuggestInt(PGpuLayers, ss.GpuLayers.Low, ss.GpuLayers.High);
            int? ncpuMoe = opts.TuneNCpuMoe ? trial.SuggestInt(PNCpuMoe, ss.NCpuMoe.Low, ss.NCpuMoe.High) : runtime.NCpuMoe;
            if (opts.TuneMoeCache && !opts.TuneNCpuMoe)
                ncpuMoe = trial.SuggestInt(PNCpuMoe, 1, opts.BlockCount);
            if (opts.TuneMoeCache && ncpuMoe is not > 0) throw new TrialPruned();
            var ffn = opts.TuneCpuFfn
                ? (trial.Number % 5 == 0 && stageNum == 1 ? 0 : trial.SuggestInt("cpu_ffn", 1, opts.BlockCount))
                : runtime.CpuFfn;
            var cache = opts.TuneMoeCache ? trial.SuggestInt("cache_mib", 1, opts.MaxCacheMiB) : runtime.MoeCacheMib;
            var share = opts.TuneMoeCache ? trial.SuggestInt("cpu_share", 0, 10) / 10.0 : runtime.MoeCacheCpuShare;
            var k = opts.TuneKv ? trial.SuggestCategorical("kv_k", opts.KvChoices) : runtime.CacheTypeK;
            var v = opts.TuneKv ? trial.SuggestCategorical("kv_v", opts.KvChoices) : runtime.CacheTypeV;
            var context = opts.Metric == BenchMetric.Context
                ? (trial.Number % 4 == 0 ? opts.ContextCeiling : 512 * trial.SuggestInt("ctx", 1, opts.ContextCeiling / 512))
                : runtime.CtxSize;

            if (opts.PruneBatchLtUbatch && batch < ubatch)
                throw new TrialPruned();

            var args = runtime with
            {
                BatchSize = batch,
                UBatchSize = ubatch,
                Threads = threads,
                GpuLayers = ngl,
                NCpuMoe = ncpuMoe,
                CpuFfn = ffn, MoeCacheMib = cache, MoeCacheCpuShare = share,
                MoeCacheFit = !opts.TuneMoeCache && runtime.MoeCacheFit,
                CacheTypeK = k, CacheTypeV = v, CtxSize = context,
                FlashAttn = IsQuantizedCache(k) || IsQuantizedCache(v) ? true : fixedFlash,
                OverridePattern = fixedOverridePattern,
                Repeat = opts.Repeat,
                NGen = nGen,
                NPrompt = nPrompt,
            };

            progress?.Report(new OptimizationProgress { Phase = phase, Message = string.Format(LocalizedStrings.Instance.OptProgBenchmarking, stageNum, trial.Number + 1, nTrials) });
            trial.SetUserAttr("args", args);
            double value = await RunBenchSafeAsync(trial, bench, args, opts, ct);
            bool isBest = value > bestSoFar;
            if (isBest) bestSoFar = value;
            progress?.Report(new OptimizationProgress
            {
                Phase = phase,
                Stage = stageNum,
                TrialNumber = trial.Number + 1,
                TrialsInStage = nTrials,
                Command = bench.Describe(args),
                Value = value,
                IsBest = isBest,
            });
            return value;
        }, nTrials, ct);
    }

    private async Task RunCategoricalStageAsync(
        Study study, int gridSize, bool scan, OptimizationOptions opts,
        IConfigBenchmarker bench, BenchArgs runtime,
        IProgress<OptimizationProgress>? progress, CancellationToken ct)
    {
        double bestSoFar = double.NegativeInfinity;

        await study.OptimizeAsync(async trial =>
        {
            bool flash = trial.SuggestCategorical(PFlashAttn, new[] { false, true });
            string overrideKey = scan
                ? trial.SuggestCategorical(POverride, OverridePatterns.Keys.ToList())
                : "none";
            string overridePattern = OverridePatterns.PatternFor(overrideKey);

            var args = runtime with
            {
                FlashAttn = flash,
                OverridePattern = overridePattern,
            };

            progress?.Report(new OptimizationProgress { Phase = OptimizationPhase.Stage2, Message = string.Format(LocalizedStrings.Instance.OptProgBenchmarking, 2, trial.Number + 1, gridSize) });
            trial.SetUserAttr("args", args);
            double value = await RunBenchSafeAsync(trial, bench, args, opts, ct);
            bool isBest = value > bestSoFar;
            if (isBest) bestSoFar = value;
            progress?.Report(new OptimizationProgress
            {
                Phase = OptimizationPhase.Stage2,
                Stage = 2,
                TrialNumber = trial.Number + 1,
                TrialsInStage = gridSize,
                Command = bench.Describe(args),
                Value = value,
                IsBest = isBest,
            });
            return value;
        }, gridSize, ct);
    }

    private async Task<double> RunBenchSafeAsync(Trial trial, IConfigBenchmarker bench, BenchArgs args, OptimizationOptions opts, CancellationToken ct)
    {
        try
        {
            var result = await bench.RunBenchAsync(args, opts.BenchTimeoutSeconds, ct);
            if (result.TgTs <= 0 && result.PpTs <= 0) throw new TrialPruned();
            trial.SetUserAttr("balanced", result.MetricValue(BenchMetric.Balanced));
            var value = result.MetricValue(opts.Metric);
            return value > 0 && double.IsFinite(value) ? value : throw new TrialPruned();
        }
        catch (TrialPruned) { throw; }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log?.Warning($"Bench run skipped: {ex.Message}");
            throw new TrialPruned();
        }
    }

    private async Task<BenchmarkResult?> TryComparisonResultAsync(IConfigBenchmarker bench, BenchArgs args, OptimizationOptions opts, CancellationToken ct)
    {
        try
        {
            var result = await bench.RunBenchAsync(args, opts.BenchTimeoutSeconds, ct);
            return result.TgTs > 0 && result.PpTs > 0 && result.MetricValue(opts.Metric) > 0 ? result : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log?.Warning($"Comparison bench failed: {ex.Message}");
            return null;
        }
    }

    private static (int nGen, int nPrompt) TokensFor(BenchMetric metric, int nTokens) => metric switch
    {
        BenchMetric.Tg => (nTokens, 0),
        BenchMetric.Pp => (0, 2 * nTokens),
        BenchMetric.Balanced or BenchMetric.Mean => (nTokens, 2 * nTokens),
        BenchMetric.Context or BenchMetric.MinVram => (Math.Min(32, nTokens), 64),
        _ => (nTokens, 0),
    };

    private static IOrderedEnumerable<FrozenTrial> Ranked(IEnumerable<FrozenTrial> trials) =>
        trials.Where(t => t.State == TrialState.Complete && t.Value > 0)
            .OrderByDescending(t => t.Value)
            .ThenByDescending(t => (double)t.UserAttrs["balanced"]);

    private static FrozenTrial RequireBest(Study study, string stageName)
    {
        var best = Ranked(study.Trials).FirstOrDefault();
        if (best == null)
            throw new InvalidOperationException($"{stageName}. {LocalizedStrings.Instance.OptNoSamples}");
        return best;
    }

    private static bool GetBool(FrozenTrial t, string name) => Convert.ToBoolean(t.Params[name]);

    private static bool IsQuantizedCache(string? type) =>
        !string.IsNullOrWhiteSpace(type)
        && !type.Equals("f16", StringComparison.OrdinalIgnoreCase)
        && !type.Equals("f32", StringComparison.OrdinalIgnoreCase);
}
