using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using LlamaServerLauncher.Models;
using LlamaServerLauncher.Models.Optimization;

namespace LlamaServerLauncher.Services.Optimization;

public static class ServerArgvBuilder
{
    public const string DefaultHost = "127.0.0.1";

    internal static string? ResolveNoMmapFlag(HashSet<string>? supportedFlags) =>
        CommandLineBuilder.ResolveLoadModeFlag(supportedFlags)
        ?? (supportedFlags?.Contains("--no-mmap") == true ? "--no-mmap" : null);

    public static List<string> Build(BenchArgs args, int port, string host = DefaultHost,
        bool noMmap = false, HashSet<string>? supportedFlags = null, bool benchmark = true)
    {
        var a = new List<string>
        {
            "--model", args.ModelPath,
        };
        if (benchmark)
            a.AddRange(["--host", host, "--port", port.ToString()]);

        if (noMmap && ResolveNoMmapFlag(supportedFlags) is string flag)
        {
            a.Add(flag);
            if (flag != "--no-mmap")
                a.Add("none");
        }
        else if (args.LoadMode is { } mode)
        {
            if (CommandLineBuilder.ResolveLoadModeFlag(supportedFlags) is string loadFlag)
            {
                a.Add(loadFlag);
                a.Add(mode);
            }
            else if (mode == "none" && supportedFlags?.Contains("--no-mmap") == true)
                a.Add("--no-mmap");
        }
        if (args.ContextPerSlot is int perSlot && supportedFlags?.Contains("--kv-unified-per-slot") == true)
        {
            a.Add("--kv-unified-per-slot");
            a.Add(perSlot.ToString());
        }
        if (args.MmprojOffload == false && supportedFlags?.Contains("--no-mmproj-offload") == true)
            a.Add("--no-mmproj-offload");
        if (args.UseFit && supportedFlags != null)
        {
            var target = supportedFlags.Contains("--fit-target") ? "--fit-target"
                : supportedFlags.Contains("-fitt") ? "-fitt" : null;
            if (target != null)
            {
                a.Add(target);
                a.Add(args.FitMarginMiB.ToString());
            }
        }

        if (benchmark && supportedFlags?.Contains("-lv") == true) { a.Add("-lv"); a.Add("4"); }
        if (args.ParallelSlots is int slots) { a.Add("-np"); a.Add(slots.ToString()); }
        foreach (var shard in args.Shards)
        {
            a.Add(supportedFlags?.Contains("--shard") == true ? "--shard" : "--ple");
            a.Add(shard);
        }
        if (args.CpuFfn is int ffn) { a.Add("--n-cpu-ffn"); a.Add(ffn.ToString()); }
        if (args.MoeCacheFit) a.Add("--moe-cache-fit");
        if (args.MoeCacheMib is int mib) { a.Add("--moe-cache-mib"); a.Add(mib.ToString()); }
        if (args.MoeCacheCpuShare is double share)
        {
            a.Add("--moe-cache-cpu-share");
            a.Add(share.ToString(CultureInfo.InvariantCulture));
        }

        if (args.CtxSize is { } c) { a.Add("-c"); a.Add(c.ToString()); }
        if (args.Threads is { } t) { a.Add("-t"); a.Add(t.ToString()); }
        if (args.BatchSize is { } b) { a.Add("-b"); a.Add(b.ToString()); }
        if (args.UBatchSize is { } ub) { a.Add("-ub"); a.Add(ub.ToString()); }
        if (!args.UseFit && args.GpuLayers is { } ngl) { a.Add("-ngl"); a.Add(ngl.ToString()); }
        if (args.NCpuMoe is { } ncmoe) { a.Add("--n-cpu-moe"); a.Add(ncmoe.ToString()); }

        if (!string.IsNullOrWhiteSpace(args.CacheTypeK)) { a.Add("-ctk"); a.Add(args.CacheTypeK!); }
        if (!string.IsNullOrWhiteSpace(args.CacheTypeV)) { a.Add("-ctv"); a.Add(args.CacheTypeV!); }
        if (!string.IsNullOrWhiteSpace(args.MmprojPath)) { a.Add("--mmproj"); a.Add(args.MmprojPath!); }

        bool quantizedKv = IsQuantizedCache(args.CacheTypeK) || IsQuantizedCache(args.CacheTypeV);
        bool? flashEff = args.FlashAttn;
        if (quantizedKv && flashEff != true) flashEff = true;
        if (flashEff is { } fa) { a.Add("--flash-attn"); a.Add(fa ? "on" : "off"); }

        if (!string.IsNullOrEmpty(args.OverridePattern)) { a.Add("--override-tensor"); a.Add(args.OverridePattern!); }

        return a;
    }

    public static string BaseUrl(int port, string host = DefaultHost) => $"http://{host}:{port}";

    public static int FindFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try { return ((IPEndPoint)listener.LocalEndpoint).Port; }
        finally { listener.Stop(); }
    }

    private static bool IsQuantizedCache(string? type) =>
        !string.IsNullOrWhiteSpace(type)
        && !type.Equals("f16", StringComparison.OrdinalIgnoreCase)
        && !type.Equals("f32", StringComparison.OrdinalIgnoreCase);
}
