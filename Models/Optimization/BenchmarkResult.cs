using System;

namespace LlamaServerLauncher.Models.Optimization;

public sealed class BenchmarkResult
{
    public double TgTs { get; init; }

    public double PpTs { get; init; }

    public double TgStddev { get; init; }
    public double PpStddev { get; init; }

    public ServerMemoryReport? Memory { get; init; }

    public double? VramMiB => Memory is { HasAny: true } m && m.WeightBytes > 0
        ? m.TotalBytes / 1048576d
        : Memory is { HasLayers: true, OffloadedLayers: 0, HostWeightBytes: > 0, TotalBytes: 0 } ? 0 : null;

    public int? GpuLayers { get; init; }

    public string RawCsv { get; init; } = "";

    public double MetricValue(BenchMetric metric) => metric switch
    {
        BenchMetric.Tg => TgTs,
        BenchMetric.Pp => PpTs,
        BenchMetric.Balanced => TgTs > 0 && PpTs > 0 ? 2 / (1 / TgTs + 1 / PpTs) : 0,
        BenchMetric.Context => Memory?.ContextSize ?? 0,
        BenchMetric.MinVram => VramMiB is double mib ? 1 / (1 + mib) : 0,
        BenchMetric.Mean => (TgTs + PpTs) / 2.0,
        _ => 0.0,
    };

    public double MetricStddev(BenchMetric metric) => metric switch
    {
        BenchMetric.Tg => TgStddev,
        BenchMetric.Pp => PpStddev,
        BenchMetric.Mean => Math.Sqrt(TgStddev * TgStddev + PpStddev * PpStddev),
        _ => 0.0,
    };
}
