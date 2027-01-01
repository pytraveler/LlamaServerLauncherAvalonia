using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using LlamaServerLauncher.Models;
using LlamaServerLauncher.Resources;
using LlamaServerLauncher.Services;

namespace LlamaServerLauncher.ViewModels;

public partial class MainViewModel
{
    public System.Windows.Input.ICommand BrowseCacheCommand { get; }
    public System.Windows.Input.ICommand ClearCacheCommand { get; }
    public System.Windows.Input.ICommand RefreshCacheCommand { get; }

    public bool SupportsCacheDisk => IsPropertySupported("--cache-disk", "-cdisk");
    public bool SupportsCacheRam => IsPropertySupported("--cache-ram", "-cram");
    public bool SupportsCacheDiskMinTokens => IsPropertySupported("--cache-disk-min-tokens");
    public bool SupportsCacheDiskMaxSize => IsPropertySupported("--cache-disk-max-size");
    public bool SupportsMoeCacheFit => IsPropertySupported("--moe-cache-fit");
    public bool SupportsMoeCacheCpuShare => IsPropertySupported("--moe-cache-cpu-share");

    private ServerMemoryReport? _observedMemory;
    private string _observedProfile = "";
    public bool IsAutoMoePlan { get; private set; }
    public bool HasMemoryComparison => _observedMemory != null;
    public string MemoryComparison
    {
        get
        {
            if (_observedMemory is not { } report || _vramEstimate is not { } plan) return "";
            static string Mib(long bytes) => (bytes / 1048576d).ToString("F0", CultureInfo.InvariantCulture);
            var text = string.Format(Localized.MemoryCompare, _observedProfile,
                Mib(plan.TotalBytes), report.HasAny ? Mib(report.TotalBytes) : "?",
                Mib(plan.KvBytes), report.CacheBytes > 0 ? Mib(report.CacheBytes) : "?",
                _vramContext, report.ContextSize > 0 ? report.ContextSize : "?",
                plan.OffloadedBlocks + (plan.FullyOffloaded ? 1 : 0),
                report.HasLayers ? report.OffloadedLayers : "?");
            return report.MoeSettings is { Length: > 0 } flags ? text + "\nMoE: " + flags : text;
        }
    }

    private int _cacheScan;
    public string CacheUsage { get; private set; } = "";

    public bool MoeCacheFit { get; set => SetCache(ref field, value); }
    public string MoeCacheCpuShare { get; set => SetCache(ref field, value); } = "";
    public string CacheRam { get; set => SetCache(ref field, value); } = "";
    public string CacheDiskMinTokens { get; set => SetCache(ref field, value); } = "";
    public string CacheDiskMaxSize { get; set => SetCache(ref field, value); } = "";
    public string CacheDisk
    {
        get;
        set
        {
            if (field == value) return;
            SetCache(ref field, value);
            _ = RefreshCacheAsync(true);
        }
    } = "";

    private static double? ParseShare(string text) =>
        double.TryParse(text?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
            && double.IsFinite(v) ? v : null;

    private void SetCache<T>(ref T target, T value, [CallerMemberName] string? name = null)
    {
        target = value;
        OnPropertyChanged(name);
        OnPropertyChanged(nameof(HasUnsavedChanges));
        UpdateCurrentCommand();
    }

    private string? CacheInputError(ServerConfiguration config)
    {
        if (!string.IsNullOrWhiteSpace(MoeCacheCpuShare) && config.MoeCacheCpuShare == null
            || !string.IsNullOrWhiteSpace(CacheDiskMaxSize) && config.CacheDiskMaxSize == null
            || !string.IsNullOrWhiteSpace(CacheDiskMinTokens) && config.CacheDiskMinTokens == null
            || !string.IsNullOrWhiteSpace(CacheRam) && config.CacheRam == null)
            return Localized.DiskLimits;
        return PromptCache.Validate(config) is string key ? LocalizedStrings.GetString(key) : null;
    }

    public string CacheWarning { get; private set; } = "";
    public bool HasCacheWarning => CacheWarning.Length > 0;

    private async Task BrowseCacheAsync()
    {
        if (BrowseFolderFunc != null && await BrowseFolderFunc(Localized.CacheDisk) is string folder)
            CacheDisk = folder;
    }

    private async Task RefreshCacheAsync(bool delay)
    {
        int request = ++_cacheScan;
        string folder = CacheDisk;
        CacheUsage = "";
        OnPropertyChanged(nameof(CacheUsage));
        if (string.IsNullOrWhiteSpace(folder)) return;
        if (delay) await Task.Delay(350);
        if (request != _cacheScan) return;
        string result;
        try
        {
            result = await Task.Run(() =>
            {
                var files = PromptCache.Scan(folder);
                return string.Format(Localized.DiskUsage, files.Count, files.Sum(f => f.Length) / 1048576d);
            });
        }
        catch (Exception) { result = Localized.DiskMissing; }
        if (request != _cacheScan) return;
        CacheUsage = result;
        OnPropertyChanged(nameof(CacheUsage));
    }

    private async Task ClearCacheAsync()
    {
        if (ConfirmActionFunc == null || string.IsNullOrWhiteSpace(CacheDisk)) return;
        string folder = CacheDisk;
        try
        {
            string path = Path.GetFullPath(folder);
            var files = await Task.Run(() => PromptCache.Scan(path));
            if (files.Count > 0 && CacheDisk == folder
                && await ConfirmActionFunc(Localized.ConfirmTitle, string.Format(Localized.DiskConfirm, files.Count, path))
                && CacheDisk == folder)
                await Task.Run(() => PromptCache.Clear(path, files));
        }
        catch (Exception ex) { Toasts.ShowError(Localized.DiskMissing + " " + ex.Message); }
        await RefreshCacheAsync(false);
    }
}
