using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using LlamaServerLauncher.Models;
using LlamaServerLauncher.Models.Optimization;
using LlamaServerLauncher.Resources;
using LlamaServerLauncher.Services;
using LlamaServerLauncher.Services.Optimization;

namespace LlamaServerLauncher.ViewModels;

public class OptimizationViewModel : INotifyPropertyChanged
{
    public LocalizedStrings Localized { get; } = LocalizedStrings.Instance;

    private readonly Func<OptimizationResult, bool>? _applyToConfig;
    private readonly Func<ServerConfiguration>? _getProfile;
    private readonly LogService? _log;
    private CancellationTokenSource? _cts;

    public event Action? RequestClose;

    public OptimizationViewModel(
        string? modelPath = null,
        string? serverExePath = null,
        Func<OptimizationResult, bool>? applyToConfig = null,
        LogService? log = null,
        string? contextSize = null,
        string? cacheTypeK = null,
        string? cacheTypeV = null,
        string? mmprojPath = null, Func<ServerConfiguration>? getProfile = null)
    {
        _getProfile = getProfile;
        _applyToConfig = applyToConfig;
        _log = log;
        _modelPath = modelPath ?? "";
        _serverExePath = serverExePath ?? "";
        _contextSize = contextSize ?? "";
        _cacheTypeK = cacheTypeK ?? "";
        _cacheTypeV = cacheTypeV ?? "";
        _mmprojPath = mmprojPath ?? "";

        var def = SearchSpace.Default();
        _batchLow = def.Batch.Low.ToString(); _batchHigh = def.Batch.High.ToString();
        _ubatchLow = def.UBatch.Low.ToString(); _ubatchHigh = def.UBatch.High.ToString();
        _threadsLow = def.Threads.Low.ToString(); _threadsHigh = def.Threads.High.ToString();
        _gpuLayersLow = def.GpuLayers.Low.ToString(); _gpuLayersHigh = def.GpuLayers.High.ToString();
        _ncpuMoeLow = "0"; _ncpuMoeHigh = OptimizationConstants.DefaultMaxNCpuMoe.ToString();

        _runCommand = new AsyncRelayCommand(_ => RunAsync(), _ => !IsRunning);
        _stopCommand = new RelayCommand(_ => _cts?.Cancel(), _ => IsRunning);
        _applyCommand = new RelayCommand(_ => ApplyBest(), _ => Result is { ImprovedOverBaseline: true, ComparedProfile: true } && !IsRunning);
        _closeCommand = new RelayCommand(_ => RequestClose?.Invoke());

        RunCommand = new CommandAdapter(_runCommand);
        StopCommand = new CommandAdapter(_stopCommand);
        ApplyBestToConfigCommand = new CommandAdapter(_applyCommand);
        CloseCommand = new CommandAdapter(_closeCommand);
    }

    private string _modelPath;
    public string ModelPath
    {
        get => _modelPath;
        set
        {
            if (Set(ref _modelPath, value))
            {
                Result = null;
                _ = RefreshNoMmapSupportAsync();
            }
        }
    }

    private string _serverExePath;
    public string ServerExePath
    {
        get => _serverExePath;
        set
        {
            if (!Set(ref _serverExePath, value)) return;
            NoMmap = false;
            _ = RefreshNoMmapSupportAsync();
        }
    }

    private string _llamaBenchPath = "";
    public string LlamaBenchPath { get => _llamaBenchPath; set => Set(ref _llamaBenchPath, value); }

    private int _metricIndex = 2;
    public int MetricIndex
    {
        get => _metricIndex;
        set
        {
            if (!Set(ref _metricIndex, value)) return;
            if (value is 4 or 5) UseHttpBenchmark = true;
            if (!IsRunning) { Trials.Clear(); BestTrial = null; Result = null; }
            OnPropertyChanged(nameof(ScoreUnit));
        }
    }

    public string ScoreUnit => MetricIndex switch
    {
        4 => Localized.OptContextLabel,
        5 => "MiB",
        _ => Localized.OptColTokensPerSec,
    };

    public bool CanTuneFfn { get; private set => Set(ref field, value); }
    public bool CanTuneCache { get; private set => Set(ref field, value); }
    public bool CanTuneKv { get; private set => Set(ref field, value); }
    public bool TuneCpuFfn { get; set => Set(ref field, value); }
    public bool TuneMoeCache { get; set => Set(ref field, value); }
    public bool TuneKv { get; set => Set(ref field, value); }
    public string MaxCacheMiB { get; set => Set(ref field, value); } = "4096";

    private string _contextSize;
    public string ContextSize { get => _contextSize; set => Set(ref _contextSize, value); }

    private string _cacheTypeK;
    public string CacheTypeK { get => _cacheTypeK; set => Set(ref _cacheTypeK, value); }

    private string _cacheTypeV;
    public string CacheTypeV { get => _cacheTypeV; set => Set(ref _cacheTypeV, value); }

    private string _mmprojPath;
    public string MmprojPath { get => _mmprojPath; set => Set(ref _mmprojPath, value); }

    private int _overrideModeIndex;
    public int OverrideModeIndex { get => _overrideModeIndex; set => Set(ref _overrideModeIndex, value); }

    private string _nTrials = OptimizationConstants.DefaultNTrials.ToString();
    public string NTrials { get => _nTrials; set => Set(ref _nTrials, value); }

    private string _repeat = OptimizationConstants.DefaultRepeat.ToString();
    public string Repeat { get => _repeat; set => Set(ref _repeat, value); }

    private string _nTokens = OptimizationConstants.DefaultNTokens.ToString();
    public string NTokens { get => _nTokens; set => Set(ref _nTokens, value); }

    private string _nWarmupRuns = OptimizationConstants.DefaultWarmupRuns.ToString();
    public string NWarmupRuns { get => _nWarmupRuns; set => Set(ref _nWarmupRuns, value); }

    private bool _noWarmup;
    public bool NoWarmup { get => _noWarmup; set => Set(ref _noWarmup, value); }

    private string _nglMax = "";
    public string NglMax { get => _nglMax; set => Set(ref _nglMax, value); }

    private bool _useFit = true;
    public bool UseFit
    {
        get => _useFit;
        set { if (Set(ref _useFit, value)) OnPropertyChanged(nameof(CanTuneNgl)); }
    }

    public bool CanTuneNgl => !_useFit;

    private string _fitMargin = OptimizationConstants.DefaultFitMarginMiB.ToString();
    public string FitMargin { get => _fitMargin; set => Set(ref _fitMargin, value); }

    private bool _useHttpBenchmark;
    public bool UseHttpBenchmark
    {
        get => _useHttpBenchmark;
        set
        {
            if (!Set(ref _useHttpBenchmark, value)) return;
            if (!value && MetricIndex is 4 or 5) MetricIndex = 3;
            _ = RefreshNoMmapSupportAsync();
        }
    }

    private int _serverProbe;
    private bool _canDisableMmap;
    public bool CanDisableMmap { get => _canDisableMmap; private set => Set(ref _canDisableMmap, value); }

    internal async Task RefreshNoMmapSupportAsync()
    {
        int request = ++_serverProbe;
        CanTuneFfn = CanTuneCache = CanTuneKv = false;
        CanDisableMmap = false;
        if (!UseHttpBenchmark) return;

        try
        {
            var path = OptimizationService.ResolveServerPath(ServerExePath);
            var modelPath = ModelPath;
            var help = path == null ? null : await LlamaHelpParserService.GetSupportedFlagsWithHelpAsync(path);
            if (request != _serverProbe) return;
            var flags = help?.Flags;
            var info = await Task.Run(() => GgufMetadataService.TryRead(modelPath));
            if (request != _serverProbe) return;
            CanTuneFfn = flags?.Contains("--n-cpu-ffn") == true && CommandLineBuilder.LacksExperts(info) && info?.BlockCount > 0;
            CanTuneCache = info?.ExpertCount > 0 && flags?.Contains("--moe-cache-mib") == true
                && flags.Contains("--moe-cache-cpu-share") && flags.Contains("--n-cpu-moe");
            CanTuneKv = flags?.Contains("-ctk") == true && flags.Contains("-ctv");
            CanDisableMmap = ServerArgvBuilder.ResolveNoMmapFlag(flags) != null;
        }
        catch (Exception ex)
        {
            if (request != _serverProbe) return;
            _log?.Warning($"Could not check mmap support: {ex.Message}");
        }

        if (!CanDisableMmap) NoMmap = false;
    }

    private bool _pruneBatchLtUbatch;
    public bool PruneBatchLtUbatch { get => _pruneBatchLtUbatch; set => Set(ref _pruneBatchLtUbatch, value); }

    private bool _estimateContext;
    public bool EstimateContext { get => _estimateContext; set => Set(ref _estimateContext, value); }

    private string _batchLow = "", _batchHigh = "", _ubatchLow = "", _ubatchHigh = "";
    private string _threadsLow = "", _threadsHigh = "", _gpuLayersLow = "", _gpuLayersHigh = "";
    public string BatchLow { get => _batchLow; set => Set(ref _batchLow, value); }
    public string BatchHigh { get => _batchHigh; set => Set(ref _batchHigh, value); }
    public string UBatchLow { get => _ubatchLow; set => Set(ref _ubatchLow, value); }
    public string UBatchHigh { get => _ubatchHigh; set => Set(ref _ubatchHigh, value); }
    public string ThreadsLow { get => _threadsLow; set => Set(ref _threadsLow, value); }
    public string ThreadsHigh { get => _threadsHigh; set => Set(ref _threadsHigh, value); }
    public string GpuLayersLow { get => _gpuLayersLow; set => Set(ref _gpuLayersLow, value); }
    public string GpuLayersHigh { get => _gpuLayersHigh; set => Set(ref _gpuLayersHigh, value); }

    private bool _tuneNCpuMoe;
    public bool TuneNCpuMoe { get => _tuneNCpuMoe; set => Set(ref _tuneNCpuMoe, value); }

    private string _ncpuMoeLow = "", _ncpuMoeHigh = "";
    public string NCpuMoeLow { get => _ncpuMoeLow; set => Set(ref _ncpuMoeLow, value); }
    public string NCpuMoeHigh { get => _ncpuMoeHigh; set => Set(ref _ncpuMoeHigh, value); }

    private bool _noMmap;
    public bool NoMmap { get => _noMmap; set => Set(ref _noMmap, value); }

    public ObservableCollection<TrialResult> Trials { get; } = new();

    private TrialResult? _bestTrial;
    public TrialResult? BestTrial { get => _bestTrial; private set => Set(ref _bestTrial, value); }
    private double _bestValue = double.NegativeInfinity;

    private bool _isRunning;
    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (Set(ref _isRunning, value))
            {
                OnPropertyChanged(nameof(CanEditSettings));
                _runCommand.RaiseCanExecuteChanged();
                _stopCommand.RaiseCanExecuteChanged();
                _applyCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool CanEditSettings => !IsRunning;

    private string _progressText = "";
    public string ProgressText { get => _progressText; private set => Set(ref _progressText, value); }

    private string _statusMessage = "";
    public string StatusMessage { get => _statusMessage; private set => Set(ref _statusMessage, value); }

    private OptimizationResult? _result;
    public OptimizationResult? Result
    {
        get => _result;
        private set
        {
            if (Set(ref _result, value))
            {
                OnPropertyChanged(nameof(HasResult));
                OnPropertyChanged(nameof(OptimizedServerCmd));
                OnPropertyChanged(nameof(OptimizedBenchCmd));
                OnPropertyChanged(nameof(DefaultBenchCmd));
                OnPropertyChanged(nameof(ComparisonText));
                OnPropertyChanged(nameof(ImprovementText));
                OnPropertyChanged(nameof(RecommendedCtxText));
                _applyCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool HasResult => Result != null;
    public string OptimizedServerCmd => Result?.OptimizedServerCmd ?? "";
    public string OptimizedBenchCmd => Result?.OptimizedBenchCmd ?? "";
    public string DefaultBenchCmd => Result?.DefaultBenchCmd ?? "";

    public string ComparisonText
    {
        get
        {
            if (Result is not { } r) return "";
            if (r.Baseline is not { } before || r.Measured is not { } after)
                return Localized.OptMissingResult;
            static string Rate(double mean, double sd) => $"{mean:F2} +/- {sd:F2}";
            static string Size(double? n) => n?.ToString("F0") ?? "?";
            static string Context(BenchmarkResult result) => result.Memory?.ContextSize is > 0
                ? result.Memory.ContextSize.ToString() : "?";
            string text = (r.ComparedProfile ? Localized.OptSummaryProfile : Localized.OptSummaryDefault)
                + $"\n{Localized.OptPromptRate} (tok/s)  {Rate(before.PpTs, before.PpStddev)} -> {Rate(after.PpTs, after.PpStddev)}"
                + $"\n{Localized.OptGenRate} (tok/s)  {Rate(before.TgTs, before.TgStddev)} -> {Rate(after.TgTs, after.TgStddev)}";
            if (r.Http)
                text += $"\nVRAM (MiB)  {Size(before.VramMiB)} -> {Size(after.VramMiB)}"
                    + $"    {Localized.OptContextLabel}  {Context(before)} -> {Context(after)}";
            if (r.HasCustomOverrides) text += "\n" + Localized.OptTuningWarning;
            if (!r.ImprovedOverBaseline) text += "\n" + Localized.OptNoImprovementApply;
            return text;
        }
    }

    public string ImprovementText
    {
        get
        {
            if (Result is not { } r) return "";
            string opt = r.OptimizedBenchValue?.ToString("F2", CultureInfo.InvariantCulture) ?? "?";
            string def = r.DefaultBenchValue?.ToString("F2", CultureInfo.InvariantCulture) ?? "?";
            string pct = r.ImprovementPct is { } p ? $"{p:+0.0;-0.0}%" : "n/a";
            return r.Metric is BenchMetric.Context or BenchMetric.MinVram ? pct : $"{opt} vs {def} tok/s  ({pct})";
        }
    }

    public string RecommendedCtxText =>
        Result?.RecommendedCtxSize is { } c ? c.ToString(CultureInfo.InvariantCulture) : "";

    private readonly AsyncRelayCommand _runCommand;
    private readonly RelayCommand _stopCommand;
    private readonly RelayCommand _applyCommand;
    private readonly RelayCommand _closeCommand;

    public System.Windows.Input.ICommand RunCommand { get; }
    public System.Windows.Input.ICommand StopCommand { get; }
    public System.Windows.Input.ICommand ApplyBestToConfigCommand { get; }
    public System.Windows.Input.ICommand CloseCommand { get; }

    public void Cancel() => _cts?.Cancel();

    private async Task RunAsync()
    {
        if (string.IsNullOrWhiteSpace(ModelPath))
        {
            StatusMessage = Localized.OptErrorNoModel;
            return;
        }

        Trials.Clear();
        Result = null;
        BestTrial = null;
        _bestValue = double.NegativeInfinity;
        StatusMessage = "";
        ProgressText = "";

        IsRunning = true;
        _cts = new CancellationTokenSource();
        var progress = new Progress<OptimizationProgress>(OnProgress);

        try
        {
            var opts = BuildOptions();
            var service = new OptimizationService(_log);
            var result = await service.RunAsync(opts, progress, _cts.Token);
            var winningRow = System.Linq.Enumerable.FirstOrDefault(Trials,
                t => result.OptimizedBenchCmd.EndsWith(t.Command, StringComparison.Ordinal) && t.Value == result.BestValue);
            if (winningRow != null)
            {
                if (BestTrial != null) BestTrial.IsBest = false;
                winningRow.IsBest = true;
                BestTrial = winningRow;
            }
            Result = result;
            ProgressText = Localized.OptDone;
            StatusMessage = Localized.OptDone;
        }
        catch (OperationCanceledException)
        {
            StatusMessage = Localized.OptStopped;
            ProgressText = Localized.OptStopped;
        }
        catch (Exception ex)
        {
            if (NoMmap && UseHttpBenchmark)
                _ = RefreshNoMmapSupportAsync();
            _log?.Error($"Optimization failed: {ex}");
            StatusMessage = $"{Localized.OptError}: {ex.Message}";
            ProgressText = Localized.OptError;
        }
        finally
        {
            IsRunning = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void OnProgress(OptimizationProgress p)
    {
        switch (p.Phase)
        {
            case OptimizationPhase.Stage1:
            case OptimizationPhase.Stage2:
            case OptimizationPhase.Stage3:
                if (p.Stage is { } stage && p.TrialNumber is { } num)
                {
                    var row = new TrialResult
                    {
                        Stage = stage,
                        Number = num,
                        Value = p.Value ?? 0,
                        DisplayMiB = MetricIndex == 5,
                        PpValue = p.PpValue ?? 0,
                        Command = p.Command ?? "",
                    };
                    Trials.Add(row);

                    if (row.Value > _bestValue)
                    {
                        _bestValue = row.Value;
                        if (BestTrial != null) BestTrial.IsBest = false;
                        row.IsBest = true;
                        BestTrial = row;
                    }

                    ProgressText = string.Format(
                        CultureInfo.InvariantCulture,
                        Localized.OptStageProgressFormat,
                        stage, 3, p.TrialNumber, p.TrialsInStage ?? 0);
                }
                break;

            default:
                ProgressText = p.Message;
                break;
        }

        if (!string.IsNullOrEmpty(p.Message))
            StatusMessage = p.Message;
    }

    private OptimizationOptions BuildOptions()
    {
        var ss = new SearchSpace
        {
            Batch = (ParseInt(BatchLow, 8), ParseInt(BatchHigh, 16384)),
            UBatch = (ParseInt(UBatchLow, 4), ParseInt(UBatchHigh, 8192)),
            Threads = (ParseInt(ThreadsLow, 1), ParseInt(ThreadsHigh, Math.Max(1, Environment.ProcessorCount))),
            GpuLayers = (ParseInt(GpuLayersLow, 0), ParseInt(GpuLayersHigh, OptimizationConstants.DefaultMaxGpuLayers)),
            NCpuMoe = (ParseInt(NCpuMoeLow, 0), ParseInt(NCpuMoeHigh, OptimizationConstants.DefaultMaxNCpuMoe)),
        };

        return new OptimizationOptions
        {
            ModelPath = ModelPath,
            LlamaBenchPath = string.IsNullOrWhiteSpace(LlamaBenchPath) ? null : LlamaBenchPath,
            LlamaServerExecutablePath = string.IsNullOrWhiteSpace(ServerExePath) ? null : ServerExePath,
            Metric = MetricIndex switch
            {
                1 => BenchMetric.Pp, 2 => BenchMetric.Mean, 3 => BenchMetric.Balanced,
                4 => BenchMetric.Context, 5 => BenchMetric.MinVram, _ => BenchMetric.Tg,
            },
            Profile = _getProfile?.Invoke(),
            TuneCpuFfn = CanTuneFfn && TuneCpuFfn,
            TuneMoeCache = CanTuneCache && TuneMoeCache,
            MaxCacheMiB = ParseInt(MaxCacheMiB, 0),
            TuneKv = CanTuneKv && TuneKv,
            OverrideMode = OverrideModeIndex == 1 ? OverrideMode.Scan : OverrideMode.None,
            ContextSize = string.IsNullOrWhiteSpace(ContextSize) ? null : ParseInt(ContextSize, 0) is var cv && cv > 0 ? cv : null,
            CacheTypeK = string.IsNullOrWhiteSpace(CacheTypeK) ? null : CacheTypeK.Trim(),
            CacheTypeV = string.IsNullOrWhiteSpace(CacheTypeV) ? null : CacheTypeV.Trim(),
            MmprojPath = string.IsNullOrWhiteSpace(MmprojPath) ? null : MmprojPath.Trim(),
            NTrials = ParseInt(NTrials, OptimizationConstants.DefaultNTrials),
            Repeat = ParseInt(Repeat, OptimizationConstants.DefaultRepeat),
            NTokens = ParseInt(NTokens, OptimizationConstants.DefaultNTokens),
            NWarmupRuns = ParseInt(NWarmupRuns, OptimizationConstants.DefaultWarmupRuns),
            NoWarmup = NoWarmup,
            NglMax = string.IsNullOrWhiteSpace(NglMax) ? null : ParseInt(NglMax, OptimizationConstants.DefaultMaxGpuLayers),
            UseFit = UseFit,
            FitMarginMiB = ParseInt(FitMargin, OptimizationConstants.DefaultFitMarginMiB),
            SearchSpace = ss,
            UseHttpBenchmark = UseHttpBenchmark,
            TuneNCpuMoe = TuneNCpuMoe,
            NoMmap = CanDisableMmap && NoMmap,
            PruneBatchLtUbatch = PruneBatchLtUbatch,
            EstimateContext = EstimateContext,
        };
    }

    private void ApplyBest()
    {
        if (Result is { } r)
        {
            bool applied = _applyToConfig?.Invoke(r) ?? false;
            StatusMessage = applied ? Localized.OptApplied
                : r.ImprovedOverBaseline ? Localized.OptChanged : Localized.OptNoImprovementApply;
        }
    }

    private static int ParseInt(string s, int fallback) =>
        int.TryParse(s?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }
}
