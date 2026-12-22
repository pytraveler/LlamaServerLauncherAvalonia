using System;
using System.Collections.Generic;
using LlamaServerLauncher.Services;

public static class VramEstimatorTests
{
    private const long MB = 1024 * 1024;
    private const long GB = 1024 * MB;

    private static GgufModelInfo Model(
        int blocks = 4,
        long blockBytes = GB,
        long expertBytes = 768 * MB,
        long nonRepeating = 512 * MB,
        bool kvEverywhere = true,
        IReadOnlyList<int>? headsPerLayer = null,
        IReadOnlyList<bool>? slidingPattern = null,
        int? slidingWindow = null,
        int? keyLengthSwa = null,
        int? maxContext = null,
        bool scalarHeads = true,
        long denseFfnBytes = 0)
    {
        var blockList = new long[blocks];
        var expertList = new long[blocks];
        var ffnList = new long[blocks];
        var kvList = new long[blocks];
        for (int i = 0; i < blocks; i++)
        {
            blockList[i] = blockBytes;
            expertList[i] = expertBytes;
            ffnList[i] = denseFfnBytes;
            kvList[i] = kvEverywhere ? 1 : 0;
        }

        return new GgufModelInfo
        {
            Architecture = "test",
            BlockCount = blocks,
            MaxContext = maxContext,
            HeadCount = scalarHeads ? 8 : null,
            HeadCountKv = scalarHeads ? 8 : null,
            KeyLength = 128,
            ValueLength = 128,
            KeyLengthSwa = keyLengthSwa,
            ValueLengthSwa = keyLengthSwa,
            EmbeddingLength = 1024,
            VocabSize = 32000,
            SlidingWindow = slidingWindow,
            SlidingWindowPattern = slidingPattern,
            HeadCountKvPerLayer = headsPerLayer,
            Tensors = new GgufTensorSummary
            {
                TensorCount = blocks * 3,
                TotalBytes = blocks * blockBytes + nonRepeating,
                RepeatingBytes = blocks * blockBytes,
                ExpertBytes = blocks * expertBytes,
                DenseFfnBytes = blocks * denseFfnBytes,
                EmbeddingBytes = nonRepeating / 2,
                OutputBytes = nonRepeating / 2,
                BlockBytes = blockList,
                BlockExpertBytes = expertList,
                BlockDenseFfnBytes = ffnList,
                BlockKvBytes = kvList,
            }
        };
    }

    private static GgufModelInfo Tied()
    {
        var model = Model();
        var t = model.Tensors!;
        return model with
        {
            Tensors = new GgufTensorSummary
            {
                TensorCount = t.TensorCount,
                TotalBytes = t.TotalBytes,
                RepeatingBytes = t.RepeatingBytes,
                ExpertBytes = t.ExpertBytes,
                EmbeddingBytes = 512 * MB,
                OutputBytes = 0,
                BlockBytes = t.BlockBytes,
                BlockExpertBytes = t.BlockExpertBytes,
                BlockKvBytes = t.BlockKvBytes,
            }
        };
    }

    private const long KvPerTokenPerLayer = 8L * 128 * 2 * 2;

    public static void Run(Harness h)
    {
        RunWeights(h);
        RunKvCache(h);
        RunVerdict(h);
        RunSuggestions(h);
        RunHybrid(h);
    }

    private static GgufModelInfo Hybrid(int? interval)
    {
        const int blocks = 40;
        var blockList = new long[blocks];
        var expertList = new long[blocks];
        var kvList = new long[blocks];
        for (int i = 0; i < blocks; i++)
        {
            blockList[i] = 447 * MB;
            expertList[i] = 408 * MB;
            kvList[i] = 1;
        }

        return new GgufModelInfo
        {
            Architecture = "qwen35moe",
            BlockCount = blocks,
            MaxContext = 262144,
            HeadCount = 16,
            HeadCountKv = 2,
            KeyLength = 256,
            ValueLength = 256,
            EmbeddingLength = 2048,
            VocabSize = 248320,
            FullAttentionInterval = interval,
            SsmConvKernel = 4,
            SsmStateSize = 128,
            SsmGroupCount = 16,
            SsmInnerSize = 4096,
            Tensors = new GgufTensorSummary
            {
                TensorCount = blocks * 3,
                TotalBytes = blocks * 447 * MB + GB,
                RepeatingBytes = blocks * 447 * MB,
                ExpertBytes = blocks * 408 * MB,
                EmbeddingBytes = GB / 2,
                OutputBytes = GB / 2,
                BlockBytes = blockList,
                BlockExpertBytes = expertList,
                BlockKvBytes = kvList,
            }
        };
    }

    private static void RunHybrid(Harness h)
    {
        h.Section("VramEstimator: a hybrid model caches only where it attends");

        var request = new VramRequest
        {
            ContextSize = 110080,
            GpuLayers = -1,
            CacheTypeK = "q8_0",
            CacheTypeV = "q8_0",
            Parallel = 3,
            FlashAttention = true,
        };

        const long measuredKv = 1203240960;
        const long measuredRecurrent = 197591040;

        var hybrid = VramEstimator.Estimate(Hybrid(4), request);
        h.Check("the cache is the one llama.cpp really took",
            hybrid?.KvBytes == measuredKv + measuredRecurrent,
            hybrid?.KvBytes.ToString() ?? "null");

        var flat = VramEstimator.Estimate(Hybrid(null), request);
        h.Check("without the interval every block looks like an attention block",
            flat?.KvBytes == measuredKv * 4, flat?.KvBytes.ToString() ?? "null");

        long perBlock = VramEstimator.RecurrentBytesPerBlock(Hybrid(4), request);
        h.Check("the recurrent state is counted per slot",
            perBlock * 30 == measuredRecurrent, (perBlock * 30).ToString());
        h.Check("and three slots cost three times one",
            VramEstimator.RecurrentBytesPerBlock(Hybrid(4), request with { Parallel = 1 }) * 3 == perBlock,
            "scaled");

        var half = VramEstimator.Estimate(Hybrid(4), request with { GpuLayers = 20 });
        h.Check("what stays on the CPU keeps its state there",
            half?.HostKvBytes > 0 && half?.KvBytes < hybrid?.KvBytes,
            (half?.KvBytes).ToString() + "/" + (half?.HostKvBytes).ToString());
        h.Check("and the two halves still add up to the whole",
            half?.KvBytes + half?.HostKvBytes == hybrid?.KvBytes,
            ((half?.KvBytes ?? 0) + (half?.HostKvBytes ?? 0)).ToString());


        var withProjector = VramEstimator.Estimate(Hybrid(4), request with { MmprojBytes = GB });
        h.Check("a projector on the card is part of what the card must hold",
            withProjector?.ProjectorBytes == GB
                && withProjector?.TotalBytes == hybrid?.TotalBytes + GB,
            withProjector?.TotalBytes.ToString() ?? "null");
        h.Check("and it does not touch the cache",
            withProjector?.KvBytes == hybrid?.KvBytes, "untouched");

        var noSsm = Hybrid(4) with { SsmInnerSize = null, SsmStateSize = null };
        h.Check("a model without recurrent parameters is read as it always was",
            VramEstimator.Estimate(noSsm, request)?.KvBytes == measuredKv * 4,
            VramEstimator.Estimate(noSsm, request)?.KvBytes.ToString() ?? "null");
    }

    private static void RunWeights(Harness h)
    {
        h.Section("VramEstimator: weights");

        var model = Model();
        var full = VramEstimator.Estimate(model, new VramRequest { ContextSize = 1024 });
        h.Check("offloading everything puts all of the file on the card but the token lookup",
            full?.WeightBytes == 4 * GB + 256 * MB, full?.WeightBytes.ToString() ?? "null");
        h.Check("which llama.cpp reads on the host and leaves there",
            full?.HostBytes == 256 * MB, full?.HostBytes.ToString() ?? "null");
        h.Check("a model whose output is its own embedding table keeps it on the card",
            VramEstimator.Estimate(Tied(), new VramRequest { ContextSize = 1024 })?.WeightBytes
                == 4 * GB + 512 * MB, "tied");
        h.Check("the output head counts as offloaded too",
            full?.FullyOffloaded == true, (full?.FullyOffloaded)?.ToString() ?? "null");

        var half = VramEstimator.Estimate(model, new VramRequest { ContextSize = 1024, GpuLayers = 2 });
        h.Check("half the layers means half the blocks",
            half?.WeightBytes == 2 * GB, half?.WeightBytes.ToString() ?? "null");
        h.Check("embeddings and output stay in system memory until every layer is offloaded",
            half?.HostWeightBytes == 2 * GB + 512 * MB, half?.HostWeightBytes.ToString() ?? "null");
        h.Check("the blocks that moved are counted",
            half?.OffloadedBlocks == 2, half?.OffloadedBlocks.ToString() ?? "null");

        var none = VramEstimator.Estimate(model, new VramRequest { ContextSize = 1024, GpuLayers = 0 });
        h.Check("without offload the card holds nothing",
            none?.WeightBytes == 0 && none?.KvBytes == 0, none?.WeightBytes.ToString() ?? "null");
        h.Check("and no buffers are needed there either",
            none?.ComputeBytes == 0, none?.ComputeBytes.ToString() ?? "null");

        var moe = VramEstimator.Estimate(model, new VramRequest { ContextSize = 1024, CpuMoeBlocks = 2 });
        h.Check("experts sent to the host leave the card",
            moe?.WeightBytes == 4 * GB + 256 * MB - 2 * 768 * MB, moe?.WeightBytes.ToString() ?? "null");
        h.Check("and land in system memory, next to the token lookup",
            moe?.HostWeightBytes == 2 * 768 * MB + 256 * MB, moe?.HostWeightBytes.ToString() ?? "null");
        h.Check("asking for more expert blocks than the model has is not an error",
            VramEstimator.Estimate(model, new VramRequest { CpuMoeBlocks = 99 })?.WeightBytes
                == 4 * GB + 256 * MB - 4 * 768 * MB, "clamped");

        var cached = VramEstimator.Estimate(model,
            new VramRequest { ContextSize = 1024, CpuMoeBlocks = 2, MoeCacheBytes = 512 * MB });
        h.Check("the moe cache takes its budget on the card",
            cached?.MoeCacheBytes == 512 * MB && cached?.TotalBytes == moe?.TotalBytes + 512 * MB,
            cached?.MoeCacheBytes.ToString() ?? "null");
        h.Check("and leaves the weights where they were",
            cached?.WeightBytes == moe?.WeightBytes && cached?.HostWeightBytes == moe?.HostWeightBytes,
            cached?.WeightBytes.ToString() ?? "null");
        h.Check("a budget beyond the experts on the host is cut to their size",
            VramEstimator.Estimate(model, new VramRequest { CpuMoeBlocks = 2, MoeCacheBytes = 100 * GB })
                ?.MoeCacheBytes == 2 * 768 * MB, "capped");
        h.Check("with every expert on the card there is nothing to cache",
            VramEstimator.Estimate(model, new VramRequest { MoeCacheBytes = GB })?.MoeCacheBytes == 0, "0");
        h.Check("experts of layers left on the cpu are not cached",
            VramEstimator.Estimate(model, new VramRequest { GpuLayers = 2, CpuMoeBlocks = 2, MoeCacheBytes = GB })
                ?.MoeCacheBytes == 0, "0");
        h.Check("a dense model gets no moe cache",
            VramEstimator.Estimate(Model(expertBytes: 0), new VramRequest { CpuMoeBlocks = 4, MoeCacheBytes = GB })
                ?.MoeCacheBytes == 0, "0");

        var dense = Model(expertBytes: 0, denseFfnBytes: 640 * MB);
        var ffn = VramEstimator.Estimate(dense, new VramRequest { ContextSize = 1024, CpuFfnBlocks = 3 });
        h.Check("dense ffn sent to the host leaves the card",
            ffn?.WeightBytes == 4 * GB + 256 * MB - 3 * 640 * MB, ffn?.WeightBytes.ToString() ?? "null");
        h.Check("and lands in system memory",
            ffn?.HostWeightBytes == 3 * 640 * MB + 256 * MB, ffn?.HostWeightBytes.ToString() ?? "null");
        h.Check("the layers still count as offloaded",
            ffn?.OffloadedBlocks == 4, ffn?.OffloadedBlocks.ToString() ?? "null");
        h.Check("ffn of a layer already on the cpu is not counted twice",
            VramEstimator.Estimate(dense, new VramRequest { GpuLayers = 2, CpuFfnBlocks = 3 })?.HostWeightBytes
                == 2 * GB + 640 * MB + 512 * MB, "once");

        h.Check("a model without a tensor table cannot be measured",
            VramEstimator.Estimate(new GgufModelInfo { BlockCount = 4 }, new VramRequest()) == null, "null");
        h.Check("nothing at all cannot be measured either",
            VramEstimator.Estimate(null, new VramRequest()) == null, "null");
    }

    private static void RunKvCache(Harness h)
    {
        h.Section("VramEstimator: kv cache");

        var model = Model();
        var at1k = VramEstimator.Estimate(model, new VramRequest { ContextSize = 1024 });
        h.Check("the cache covers every layer of the model",
            at1k?.KvBytes == 4 * 1024 * KvPerTokenPerLayer, at1k?.KvBytes.ToString() ?? "null");
        h.Check("all four layers are cached on the card",
            at1k?.KvBlocksOnGpu == 4, at1k?.KvBlocksOnGpu.ToString() ?? "null");

        var at2k = VramEstimator.Estimate(model, new VramRequest { ContextSize = 2048 });
        h.Check("twice the context is twice the cache",
            at2k?.KvBytes == 2 * at1k!.KvBytes, at2k?.KvBytes.ToString() ?? "null");

        var partial = VramEstimator.Estimate(model, new VramRequest { ContextSize = 1024, GpuLayers = 1 });
        h.Check("layers left on the host keep their cache there",
            partial?.KvBytes == 1024 * KvPerTokenPerLayer
            && partial?.HostKvBytes == 3 * 1024 * KvPerTokenPerLayer,
            $"{partial?.KvBytes}/{partial?.HostKvBytes}");

        var quantized = VramEstimator.Estimate(model,
            new VramRequest { ContextSize = 1024, CacheTypeK = "q8_0", CacheTypeV = "q8_0" });
        h.Check("a quantized cache is smaller by the block size of the type",
            quantized?.KvBytes == at1k!.KvBytes * 34 / 64, quantized?.KvBytes.ToString() ?? "null");

        var fp8 = VramEstimator.Estimate(model,
            new VramRequest { ContextSize = 1024, CacheTypeK = "f8_e4m3", CacheTypeV = "f8_e4m3" });
        h.Check("FP8 cache uses half the bytes of F16", fp8?.KvBytes == at1k!.KvBytes / 2, fp8?.KvBytes.ToString() ?? "null");

        var f32 = VramEstimator.Estimate(model,
            new VramRequest { ContextSize = 1024, CacheTypeK = "f32", CacheTypeV = "f32" });
        h.Check("a wider cache type is larger",
            f32?.KvBytes == at1k!.KvBytes * 2, f32?.KvBytes.ToString() ?? "null");

        var recurrent = Model(kvEverywhere: false);
        var noKv = VramEstimator.Estimate(recurrent, new VramRequest { ContextSize = 32768 });
        h.Check("blocks that keep state instead of a cache cost nothing per token",
            noKv?.KvBytes == 0, noKv?.KvBytes.ToString() ?? "null");
        h.Check("their weights are still measured",
            noKv?.WeightBytes == 4 * GB + 256 * MB, noKv?.WeightBytes.ToString() ?? "null");

        var noHeadsAnywhere = Model(headsPerLayer: new[] { 0, 0, 0, 0 }, scalarHeads: false);
        h.Check("a file that lists nothing but zero kv heads cannot be measured",
            VramEstimator.Estimate(noHeadsAnywhere, new VramRequest { ContextSize = 32768 }) == null, "null");

        var partialHeads = Model(headsPerLayer: new[] { 0, 8, 8, 8 }, scalarHeads: false);
        var partial2 = VramEstimator.Estimate(partialHeads, new VramRequest { ContextSize = 1024 });
        h.Check("a layer nobody can size is left out of the cache total",
            partial2?.KvBytes == 3 * 1024 * KvPerTokenPerLayer, partial2?.KvBytes.ToString() ?? "null");
        h.Check("and out of the count of cached layers",
            partial2?.KvBlocksOnGpu == 3, partial2?.KvBlocksOnGpu.ToString() ?? "null");
        h.Check("and the estimate says so",
            partial2?.Approximate == true, (partial2?.Approximate)?.ToString() ?? "null");

        var perLayer = Model(headsPerLayer: new[] { 4, 8, 8, 8 });
        var mixed = VramEstimator.Estimate(perLayer, new VramRequest { ContextSize = 1024 });
        h.Check("a layer with fewer kv heads caches less",
            mixed?.KvBytes == at1k!.KvBytes - 1024 * KvPerTokenPerLayer / 2,
            mixed?.KvBytes.ToString() ?? "null");

        var sliding = Model(
            slidingPattern: new[] { true, false, true, false },
            slidingWindow: 256,
            keyLengthSwa: 128);
        var swa = VramEstimator.Estimate(sliding, new VramRequest { ContextSize = 8192, UBatchSize = 512 });
        long fullLayers = 2 * 8192 * KvPerTokenPerLayer;
        long windowed = 2 * 768 * KvPerTokenPerLayer;   
        h.Check("a sliding window layer caches its window, not the whole context",
            swa?.KvBytes == fullLayers + windowed, swa?.KvBytes.ToString() ?? "null");
        h.Check("a declared layout is not a guess",
            swa?.Approximate == false, (swa?.Approximate)?.ToString() ?? "null");

        var guessed = Model(slidingWindow: 256) with { Architecture = "gemma3" };
        var byArch = VramEstimator.Estimate(guessed, new VramRequest { ContextSize = 8192 });
        h.Check("a known family gets its sliding layout from the launcher",
            byArch?.KvBytes < at1k!.KvBytes * 8 && byArch?.Approximate == true,
            byArch?.KvBytes.ToString() ?? "null");

        var unknown = Model(slidingWindow: 256) with { Architecture = "something-new" };
        var conservative = VramEstimator.Estimate(unknown, new VramRequest { ContextSize = 8192 });
        h.Check("an unknown family is measured as if every layer cached everything",
            conservative?.KvBytes == 4 * 8192 * KvPerTokenPerLayer && conservative?.Approximate == true,
            conservative?.KvBytes.ToString() ?? "null");
    }

    private static void RunVerdict(Harness h)
    {
        h.Section("VramEstimator: verdict");

        long card = 10 * GB;
        long margin = VramEstimator.SafetyBytes(card);
        h.Check("the margin is five percent of a big card",
            margin == card / 100 * 5, margin.ToString());
        h.Check("but never less than a quarter of a gigabyte",
            VramEstimator.SafetyBytes(1 * GB) == 256 * MB, VramEstimator.SafetyBytes(GB).ToString());

        h.Check("room to spare is a fit",
            VramEstimator.Judge(card - margin, card) == VramFit.Fits, "fits");
        h.Check("eating into the margin is tight",
            VramEstimator.Judge(card - margin + 1, card) == VramFit.Tight, "tight");
        h.Check("filling the card exactly is still tight",
            VramEstimator.Judge(card, card) == VramFit.Tight, "tight");
        h.Check("one byte over does not fit",
            VramEstimator.Judge(card + 1, card) == VramFit.DoesNotFit, "no");
        h.Check("without knowing the card there is no verdict",
            VramEstimator.Judge(GB, 0) == VramFit.Unknown, "unknown");
    }

    private static void RunSuggestions(Harness h)
    {
        h.Section("VramEstimator: suggestions");

        var model = Model();
        var request = new VramRequest { ContextSize = 1024 };

        h.Check("a card that swallows the model is offered all of it",
            VramEstimator.MaxGpuLayers(model, request, 32 * GB) == -1, "all");

        int layers = VramEstimator.MaxGpuLayers(model, request, 3 * GB);
        h.Check("a smaller card gets as many layers as its space allows",
            layers is > 0 and < 4, layers.ToString());
        var atLimit = VramEstimator.Estimate(model, request with { GpuLayers = layers });
        h.Check("the offer itself fits",
            VramEstimator.Judge(atLimit!.TotalBytes, 3 * GB) == VramFit.Fits, "fits");
        var oneMore = VramEstimator.Estimate(model, request with { GpuLayers = layers + 1 });
        h.Check("one layer more would not",
            VramEstimator.Judge(oneMore!.TotalBytes, 3 * GB) != VramFit.Fits, "does not");

        h.Check("a card that cannot hold a single layer is offered nothing",
            VramEstimator.MaxGpuLayers(model, request, 512 * MB) == 0, "none");

        var capped = Model(maxContext: 262144);
        h.Check("a model whose own limit fits is offered exactly that limit",
            VramEstimator.MaxContext(capped, request, 200 * GB) == 262144,
            VramEstimator.MaxContext(capped, request, 200 * GB)?.ToString() ?? "null");

        int? searched = VramEstimator.MaxContext(capped, request, 8 * GB);
        h.Check("a tighter card cuts the context below the model's limit",
            searched is > 256 and < 262144, searched?.ToString() ?? "null");
        h.Check("a searched offer is a whole number of cache pages",
            searched % 256 == 0, searched?.ToString() ?? "null");
        var atContext = VramEstimator.Estimate(capped, request with { ContextSize = searched ?? 0 });
        h.Check("the context offer fits",
            VramEstimator.Judge(atContext!.TotalBytes, 8 * GB) == VramFit.Fits, "fits");
        var onePageMore = VramEstimator.Estimate(capped, request with { ContextSize = (searched ?? 0) + 256 });
        h.Check("one cache page more would not",
            VramEstimator.Judge(onePageMore!.TotalBytes, 8 * GB) != VramFit.Fits, "does not");
        h.Check("a bigger card allows a longer context",
            VramEstimator.MaxContext(capped, request, 16 * GB) > searched,
            VramEstimator.MaxContext(capped, request, 16 * GB)?.ToString() ?? "null");

        h.Check("a model that declares an odd limit is not rounded down to please the search",
            VramEstimator.MaxContext(Model(maxContext: 200000), request, 200 * GB) == 200000,
            VramEstimator.MaxContext(Model(maxContext: 200000), request, 200 * GB)?.ToString() ?? "null");

        h.Check("a context beyond every reasonable file cannot break the search",
            VramEstimator.MaxContext(Model(maxContext: int.MaxValue), request, 40 * GB) > 256,
            VramEstimator.MaxContext(Model(maxContext: int.MaxValue), request, 40 * GB)?.ToString() ?? "null");

        h.Check("a card too small for the weights gets no context offer",
            VramEstimator.MaxContext(model, request, 2 * GB) == null, "null");

        int? experts = VramEstimator.SuggestedCpuMoeBlocks(model, request, 3 * GB);
        h.Check("moving experts to the host is offered by the block",
            experts is > 0 and <= 4, experts?.ToString() ?? "null");
        var withExperts = VramEstimator.Estimate(model, request with { CpuMoeBlocks = experts ?? 0 });
        h.Check("the offered number is the one that fits",
            VramEstimator.Judge(withExperts!.TotalBytes, 3 * GB) == VramFit.Fits, "fits");
        var oneBlockFewer = VramEstimator.Estimate(model, request with { CpuMoeBlocks = (experts ?? 1) - 1 });
        h.Check("keeping one more block of experts on the card would not fit",
            VramEstimator.Judge(oneBlockFewer!.TotalBytes, 3 * GB) != VramFit.Fits, "does not");
        h.Check("a card that fits the model needs no experts on the host",
            VramEstimator.SuggestedCpuMoeBlocks(model, request, 32 * GB) == 0, "none");
        h.Check("a model without experts has nothing to offer",
            VramEstimator.SuggestedCpuMoeBlocks(Model(expertBytes: 0), request, 3 * GB) == null, "null");

        var dense = Model(expertBytes: 0, denseFfnBytes: 640 * MB);
        int? ffn = VramEstimator.SuggestedCpuFfnBlocks(dense, request, 3 * GB);
        h.Check("moving dense ffn to the host is offered by the layer",
            ffn is > 0 and <= 4, ffn?.ToString() ?? "null");
        var withFfn = VramEstimator.Estimate(dense, request with { CpuFfnBlocks = ffn ?? 0 });
        h.Check("the offered ffn count is the one that fits",
            VramEstimator.Judge(withFfn!.TotalBytes, 3 * GB) == VramFit.Fits, "fits");
        var oneFfnFewer = VramEstimator.Estimate(dense, request with { CpuFfnBlocks = (ffn ?? 1) - 1 });
        h.Check("keeping one more ffn layer on the card would not fit",
            VramEstimator.Judge(oneFfnFewer!.TotalBytes, 3 * GB) != VramFit.Fits, "does not");
        h.Check("a card that fits the dense model needs no ffn on the host",
            VramEstimator.SuggestedCpuFfnBlocks(dense, request, 32 * GB) == 0, "none");
        h.Check("a moe model is pointed at its experts instead",
            VramEstimator.SuggestedCpuFfnBlocks(Model(denseFfnBytes: 64 * MB), request, 3 * GB) == null, "null");
        h.Check("a model without a dense ffn table has nothing to offer",
            VramEstimator.SuggestedCpuFfnBlocks(Model(expertBytes: 0), request, 3 * GB) == null, "null");
    }
}
