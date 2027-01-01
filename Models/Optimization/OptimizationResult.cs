namespace LlamaServerLauncher.Models.Optimization;

public sealed class OptimizationResult
{
    public BenchMetric Metric { get; init; }

    public BenchmarkResult? Baseline { get; init; }
    public BenchmarkResult? Measured { get; init; }
    public BenchArgs? Selected { get; init; }
    public bool ComparedProfile { get; init; }
    public bool NoMmap { get; init; }
    public bool Http { get; init; }
    public bool HasCustomOverrides { get; init; }
    public bool TuneMoeCache { get; init; }
    public bool TuneCpuFfn { get; init; }

    public int Threads { get; init; }
    public int BatchSize { get; init; }
    public int UBatchSize { get; init; }

    public int? GpuLayers { get; init; }

    public int? NCpuMoe { get; init; }

    public bool? FlashAttn { get; init; }
    public string? OverrideKey { get; init; }
    public string? OverridePattern { get; init; }

    public double BestValue { get; init; }

    public int? RecommendedCtxSize { get; init; }

    public string OptimizedServerCmd { get; init; } = "";
    public string OptimizedBenchCmd { get; init; } = "";
    public string DefaultBenchCmd { get; init; } = "";

    public double? OptimizedBenchValue { get; init; }
    public double? DefaultBenchValue { get; init; }
    public double? ImprovementPct { get; init; }

    public bool ImprovedOverBaseline { get; init; } = true;
}
