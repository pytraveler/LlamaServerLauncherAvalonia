# Parameter Optimization — Guide

This window automatically searches for llama.cpp runtime settings that make **your** model run faster on **your** hardware, then lets you apply the best one to your profile.

You don't need to understand the internals to use it — pick a model, click **Run**, and apply the result. The notes below are for the curious.

Drag the divider between settings and results to see more of the model path. The window remembers the panel width. Hover over the field to see the full path.

Open **Search ranges** to set the bounds and tune how many MoE layers to keep on the CPU. The llama-bench path and warmup controls are under **Additional Options**. HTTP mode hides these controls and shows **No mmap** next to the mode switch only if the selected server supports disabling mmap.

If the window is minimized or hidden when the main window goes to the tray, click **Optimize...** in the main window again. This brings back the existing optimizer with its current run and results. Closing the optimizer window stops the run; after closing it, the button opens a new optimizer.

---

## What it actually does

Modern llama.cpp has many performance knobs (GPU layers, batch sizes, flash attention, cache types, MoE CPU offload, and so on). The fast combination is hardware- and model-specific, and trying them all by hand is slow.

This tool treats it as a **hyperparameter optimization (HPO)** problem: it repeatedly benchmarks different configurations and learns which directions improve throughput, spending most of its attempts near the promising settings.

The optimization engine is a from-scratch **C# port** adapted from two open-source projects (see the **About** dialog for links):

- **llama-optimus** — the idea and recipe of tuning llama.cpp throughput with an optimizer.
- **Optuna** — the optimization framework whose sampler design is ported here.

---

## How a run is structured

A run is split into **stages** (shown in the *Stage* column of the trials table):

1. Search numeric parameters and selected memory options.
2. Test Flash Attention and optional tensor overrides.
3. Repeat the search with the second stage settings.

The star marks the best search score. Speed breaks ties when context or memory use is equal. The final comparison repeats the same workload on both configurations.


### The sampler

Trials are not random guesses. After a few warm-up samples, a **TPE sampler** (Tree-structured Parzen Estimator, ported from Optuna) models which parameter values tend to produce good vs. bad results and biases new trials toward the good ones. That's why later trials usually beat earlier ones.

---

## Benchmark backends

There are two ways a configuration can be measured, selected by the **Use HTTP benchmark** checkbox:

- **llama-bench** (default) — fast, runs the standard `llama-bench` tool.
- **Real server over HTTP** (variant B) — launches an actual `llama-server` and measures it via HTTP. This is the **only** way to benchmark vision models (`--mmproj`) and full-context scenarios, which `llama-bench` can't load.

---

## Key settings

- **Metric**. Choose generation speed, prompt speed, the arithmetic mean or balanced throughput (harmonic mean). Maximum context and minimum VRAM enable HTTP. The context field sets the search ceiling, defaulting to at most 131072 tokens within the trained context. Results depend on the trial budget. Minimum VRAM compares GPU buffers reported by the server. Moving work to the CPU can slow generation.
- **HTTP memory tuning**. On dense models, compare CPU FFN offload with a run without it. For MoE models, search expert layers on CPU, cache size up to the specified limit and CPU share of misses. Server MoE auto-fit is disabled during these trials. K and V types are chosen independently from supported f16, q8_0 and q4_0. Quantization can affect output quality. This benchmark measures speed and memory.
- **Trials** — how many configurations to try. More trials = better results but longer runs.
- **Repeat** — how many times to re-measure each configuration (reduces noise).
- **Tokens** — workload size used for the benchmark.
- **Warmup runs** / **Skip warmup** — discard the first measurement(s), which are often slower due to caches warming up.
- **Max ngl** — upper bound for the GPU-layers search.
- **Override-tensor** — controls tensor-override (`-ot`) scanning: *none* or *scan*.
- **Tune --n-cpu-moe** — also search how many MoE expert layers to offload to CPU (for Mixture-of-Experts models).
- **Estimate context** — estimate the largest context that fits.
- **Prune batch < ubatch** — skip invalid combinations where batch size is smaller than micro-batch size.
- **No mmap**. The launcher checks `llama-server --help` and uses `--load-mode none`, `-lm none` or `--no-mmap`. If help is unavailable or lists none of these options, the checkbox stays hidden.

---

## Fit mode

When **Auto-fit GPU layers (--fit)** is enabled, llama.cpp's own `--fit` logic decides the GPU layer count (`ngl`) to pack the model optimally, instead of the tuner searching it. **Fit margin** sets how many MiB of VRAM to keep free. In HTTP mode the launcher passes this value via `--fit-target` or `-fitt` when the server supports it.

> For Mixture-of-Experts models, `--fit` already places experts near-optimally, so the tuner rarely beats it. The tuner adds the most value for **non-fitting**, **dense**, or **prompt-processing-bound** scenarios.

---

## Applying the result

For the same model, the baseline uses the open profile's settings supported by the selected backend. The optimizer's runtime conditions apply to both configurations except when searching maximum context. The test server does not inherit arbitrary custom arguments, API keys or MCP tools. Review custom overrides in the command preview.

The final comparison reports prompt processing and generation in tokens per second. The number after +/- is the standard deviation. HTTP also reports context and GPU buffers in MiB. A question mark means the server did not supply the value. Repeat the test if the difference is close to the observed spread.

You can apply a result that improves the chosen metric while the profile remains unchanged. Review the other metrics before clicking **Apply to current config**. Save the profile manually.
