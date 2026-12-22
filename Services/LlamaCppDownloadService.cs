using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using LlamaServerLauncher.Models;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace LlamaServerLauncher.Services;

public class ReleaseInfo
{
    public string Tag { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTime PublishedAt { get; set; }
    public string Body { get; set; } = "";
    public List<ReleaseAsset> Assets { get; set; } = new();

    public override string ToString() => $"{Tag} — {PublishedAt:yyyy-MM-dd HH:mm}";
}

public class ReleaseAsset
{
    public string Name { get; set; } = "";
    public long Size { get; set; }
    public string DownloadUrl { get; set; } = "";

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Digest { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public double SizeMB => Size / (1024.0 * 1024.0);
}

public class LlamaBuildBackupInfo
{
    public string Directory { get; set; } = "";
    public string Tag { get; set; } = "";
    public DateTime SavedAt { get; set; }
    public long SizeBytes { get; set; }

    public double SizeMB => SizeBytes / (1024.0 * 1024.0);
}

public sealed class InstallStaging
{
    public string TargetDirectory { get; }
    public string? StagedPath { get; }

    public string? PromoteTo { get; }

    public bool StagedAsBackup => PromoteTo != null;

    internal InstallStaging(string targetDirectory, string? stagedPath, string? promoteTo)
    {
        TargetDirectory = targetDirectory;
        StagedPath = stagedPath;
        PromoteTo = promoteTo;
    }

    public void Commit()
    {
        if (StagedPath == null || !Directory.Exists(StagedPath)) return;

        if (PromoteTo == null)
        {
            LlamaCppDownloadService.TryDeleteDirectory(StagedPath);
            return;
        }

        LlamaCppDownloadService.TryDeleteDirectory(PromoteTo);
        try { Directory.Move(StagedPath, PromoteTo); }
        catch { LlamaCppDownloadService.TryDeleteDirectory(StagedPath); }
    }

    public bool Rollback()
    {
        if (StagedPath == null || !Directory.Exists(StagedPath)) return true;

        LlamaCppDownloadService.TryDeleteDirectory(TargetDirectory);
        try
        {
            Directory.Move(StagedPath, TargetDirectory);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

public class LlamaCppDownloadService
{
    private static readonly HttpClient _http = new()
    {
        Timeout = TimeSpan.FromMinutes(30)
    };
    internal static readonly SemaphoreSlim SharedHttpLock = new(1, 1);

    private const string RepoOwner = "ggml-org";
    private const string RepoName = "llama.cpp";
    private const string BuildMarkerFileName = ".llama-build.json";
    private readonly string _installDir;
    private readonly string _backupDir;

    public GitHubReleaseResult? LastReleaseFetch { get; private set; }

    static LlamaCppDownloadService()
    {
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"LlamaServerLauncher/{Models.AppInfo.Version}");
    }

    public LlamaCppDownloadService(string? appDataPath = null)
    {
        var basePath = appDataPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "LlamaServerLauncherAvalonia"
        );
        _installDir = Path.GetFullPath(Path.Combine(basePath, "llama.cpp"));
        _backupDir = _installDir + ".prev";
    }

    public string InstallDirectory => _installDir;

    public string BackupDirectory => _backupDir;

    public bool KeepPreviousBuild { get; set; } = true;

    private static readonly TimeSpan ReleaseCacheLifetime = TimeSpan.FromMinutes(30);

    public async Task<List<ReleaseInfo>> GetLatestReleasesAsync(int count = 10)
    {
        var result = await GitHubReleaseSource.GetReleasesAsync(
            RepoOwner, RepoName, count, freshFor: ReleaseCacheLifetime);
        LastReleaseFetch = result;

        if (!result.HasData && result.Error != null)
            throw new InvalidOperationException(result.Error);

        return result.Releases;
    }

    public async Task<ReleaseInfo?> GetReleaseByTagAsync(string tag, TimeSpan? freshFor = null)
    {
        var result = await GitHubReleaseSource.GetReleaseByTagAsync(
            RepoOwner, RepoName, tag, freshFor: freshFor ?? ReleaseCacheLifetime);
        LastReleaseFetch = result;
        return result.Releases.FirstOrDefault();
    }

    public async Task<ReleaseInfo?> ResolveNightlyAsync(ReleaseInfo release)
    {
        if (!release.Tag.StartsWith('v') || ContainsPlatformBuild(release.Assets)) return null;
        var marker = release.Assets.FirstOrDefault(a => a.Name == "nightly-tag.txt");
        if (marker == null || marker.Size > 128) return null;
        var url = $"https://github.com/{RepoOwner}/{RepoName}/releases/download/{Uri.EscapeDataString(release.Tag)}/nightly-tag.txt";
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var tag = (await _http.GetStringAsync(url, cts.Token)).Trim();
        return BuildNumber(tag) > 0 ? await GetReleaseByTagAsync(tag) : null;
    }

    public static bool ContainsPlatformBuild(IEnumerable<ReleaseAsset>? assets)
    {
        if (assets == null) return false;

        foreach (var asset in assets)
        {
            var name = asset.Name.ToLowerInvariant();
            if (name.StartsWith("cudart-")) continue;

            if (name.Contains("-win-") || name.Contains("-ubuntu-") || name.Contains("-macos-"))
                return true;
        }

        return false;
    }

    public List<ReleaseAsset> FilterAssetsForCurrentOS(List<ReleaseAsset> assets)
    {
        return assets.Where(a =>
        {
            var name = a.Name.ToLowerInvariant();
            if (name.StartsWith("cudart-")) return false;
            if (!BackendAssetSelector.MatchesArchitecture(name, RuntimeInformation.OSArchitecture == Architecture.Arm64))
                return false;

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                return name.Contains("-win-") && name.EndsWith(".zip");
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                return name.Contains("-ubuntu-") && name.EndsWith(".tar.gz");
            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                return name.Contains("-macos-") && name.EndsWith(".tar.gz");
            return false;
        }).ToList();
    }

    public ReleaseInfo? LatestBuild(IEnumerable<ReleaseInfo> releases, string? installed = null)
    {
        var current = BuildNumber(installed);
        return releases.Where(r => BuildNumber(r.Tag) > current && FilterAssetsForCurrentOS(r.Assets).Count > 0)
            .MaxBy(r => BuildNumber(r.Tag));
    }

    private static long BuildNumber(string? tag) =>
        tag is { Length: > 1 } && tag[0] == 'b' && long.TryParse(tag.AsSpan(1), out var number) ? number : 0;

    public ReleaseAsset? FindMatchingCudaDllAsset(ReleaseAsset selectedAsset, List<ReleaseAsset>? allAssets)
    {
        if (allAssets == null)
            return null;

        var selName = selectedAsset.Name.ToLowerInvariant();
        if (selName.Contains("-ubuntu-cuda-") && selName.EndsWith(".tar.gz"))
            return allAssets.FirstOrDefault(a => a.Name.Equals("cudart-" + selName, StringComparison.OrdinalIgnoreCase));
        if (!selName.Contains("-win-")) return null;

        var cudaMarker = selName.IndexOf("-cuda-");
        if (cudaMarker < 0)
            return null;

        var cudaSuffix = StripArchiveExtension(selName[(cudaMarker + "-cuda-".Length)..]);
        if (cudaSuffix.Length == 0)
            return null;

        return allAssets.FirstOrDefault(a =>
        {
            var aName = a.Name.ToLowerInvariant();
            return aName.StartsWith("cudart-")
                && aName.Contains("-win-")
                && aName.EndsWith(".zip")
                && StripArchiveExtension(aName).EndsWith(cudaSuffix);
        });
    }

    private static string StripArchiveExtension(string name)
    {
        foreach (var ext in new[] { ".tar.gz", ".tar.xz", ".zip", ".7z" })
        {
            if (name.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                return name[..^ext.Length];
        }
        return name;
    }

    public async Task DownloadAndExtractAsync(ReleaseAsset asset, IProgress<double>? progress, CancellationToken ct, ReleaseAsset? cudaDllAsset = null, string? releaseTag = null)
    {
        await DownloadAndExtractAsync(asset, _installDir, progress, ct, cudaDllAsset, releaseTag);
    }

    public async Task DownloadAndExtractAsync(ReleaseAsset asset, string targetDirectory, IProgress<double>? progress, CancellationToken ct, ReleaseAsset? cudaDllAsset = null, string? releaseTag = null)
    {
        var tempFile = Path.GetTempFileName();
        string? tempDllFile = null;

        try
        {
            var mainProgressMax = cudaDllAsset != null ? 45.0 : 100.0;
            await DownloadFileAsync(asset, tempFile, 0, mainProgressMax, progress, ct);

            if (cudaDllAsset != null)
            {
                tempDllFile = Path.GetTempFileName();
                await DownloadFileAsync(cudaDllAsset, tempDllFile, 45.0, 90.0, progress, ct);
            }

            progress?.Report(-1);

            var keepAsBackup = KeepPreviousBuild && IsSameDirectory(targetDirectory, _installDir);
            var previousTag = keepAsBackup ? await ReadInstalledTagAsync(targetDirectory) : null;

            var staging = StageForReplace(targetDirectory, previousTag, keepAsBackup);
            Directory.CreateDirectory(targetDirectory);

            try
            {
                if (asset.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    ExtractZipWithFlatten(tempFile, targetDirectory);
                }
                else if (asset.Name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase))
                {
                    ExtractTarGzWithFlatten(tempFile, targetDirectory);
                }

                if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                {
                    try
                    {
                        var exePath = GetLlamaServerPath(targetDirectory);
                        if (exePath != null && File.Exists(exePath))
                        {
                            var mode = File.GetUnixFileMode(exePath);
                            File.SetUnixFileMode(exePath, mode | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
                        }
                    }
                    catch { }
                }

                if (tempDllFile != null && File.Exists(tempDllFile))
                {
                    if (cudaDllAsset!.Name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase))
                        ExtractTarGzWithFlatten(tempDllFile, targetDirectory, runtimeOnly: true);
                    else
                        ExtractDllsFromZip(tempDllFile, targetDirectory);
                }

                if (GetLlamaServerPath(targetDirectory) == null)
                    throw new InvalidDataException($"{ServerExecutableName} missing in {asset.Name}");

                if (!string.IsNullOrEmpty(releaseTag))
                    RecordBuildTag(targetDirectory, releaseTag!);

                staging.Commit();
            }
            catch (Exception ex)
            {
                if (staging.Rollback())
                    throw;

                throw new IOException(
                    $"The update failed and the previous build could not be put back. It is kept in '{staging.StagedPath}'.",
                    ex);
            }
        }
        finally
        {
            try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
            try { if (tempDllFile != null && File.Exists(tempDllFile)) File.Delete(tempDllFile); } catch { }
        }
    }

    private async Task DownloadFileAsync(ReleaseAsset asset, string destPath, double progressStart, double progressEnd, IProgress<double>? progress, CancellationToken ct)
    {
        await SharedHttpLock.WaitAsync(ct);
        try
        {
            using var response = await _http.GetAsync(asset.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            var totalBytes = response.Content.Headers.ContentLength ?? asset.Size;
            using var hash = string.IsNullOrEmpty(asset.Digest) ? null : IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[81920];
            long bytesRead = 0;

            using (var contentStream = await response.Content.ReadAsStreamAsync(ct))
            using (var fileStream = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, buffer.Length, true))
            {
                int read;
                while ((read = await contentStream.ReadAsync(buffer, ct)) > 0)
                {
                    await fileStream.WriteAsync(buffer, 0, read, ct);
                    hash?.AppendData(buffer, 0, read);
                    bytesRead += read;
                    if (totalBytes > 0)
                        progress?.Report(progressStart + (double)bytesRead / totalBytes * (progressEnd - progressStart));
                }
            }

            if (hash != null && !Convert.ToHexString(hash.GetHashAndReset()).Equals(asset.Digest, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"SHA-256 mismatch for {asset.Name}");
        }
        finally
        {
            SharedHttpLock.Release();
        }
    }

    public string? GetDefaultLlamaServerPath()
    {
        return GetLlamaServerPath(_installDir);
    }

    public string? GetLlamaServerPath(string directory)
    {
        if (!Directory.Exists(directory)) return null;

        var path = Path.Combine(directory, ServerExecutableName);
        return File.Exists(path) ? path : null;
    }

    public static string ServerExecutableName =>
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "llama-server.exe" : "llama-server";

    public LlamaBuildBackupInfo? GetBackupInfo()
    {
        try
        {
            if (GetLlamaServerPath(_backupDir) == null) return null;

            var marker = ReadBuildMarker(_backupDir);
            return new LlamaBuildBackupInfo
            {
                Directory = _backupDir,
                Tag = marker?.Tag ?? "",
                SavedAt = marker?.SavedAt ?? Directory.GetLastWriteTime(_backupDir),
                SizeBytes = GetDirectorySize(_backupDir)
            };
        }
        catch
        {
            return null;
        }
    }

    public bool DeleteBackup()
    {
        try
        {
            var marker = Path.Combine(_backupDir, BuildMarkerFileName);
            if (File.Exists(marker)) File.Delete(marker);

            var exePath = GetLlamaServerPath(_backupDir);
            if (exePath != null) File.Delete(exePath);
        }
        catch { }

        return TryDeleteDirectory(_backupDir);
    }

    public async Task<string> RestorePreviousBuildAsync()
    {
        var info = GetBackupInfo();
        if (info == null)
            throw new InvalidOperationException("There is no saved llama.cpp build to restore.");

        var currentTag = await ReadInstalledTagAsync(_installDir);

        var swapDir = _installDir + ".swap";
        TryDeleteDirectory(swapDir);

        var hasCurrent = HasContent(_installDir);
        if (hasCurrent)
        {
            WriteBuildMarker(_installDir, currentTag);
            Directory.Move(_installDir, swapDir);
        }
        else
        {
            TryDeleteDirectory(_installDir);
        }

        try
        {
            Directory.Move(_backupDir, _installDir);
        }
        catch
        {
            if (hasCurrent && Directory.Exists(swapDir))
            {
                TryDeleteDirectory(_installDir);
                Directory.Move(swapDir, _installDir);
            }
            throw;
        }

        if (hasCurrent)
        {
            try { Directory.Move(swapDir, _backupDir); }
            catch { TryDeleteDirectory(swapDir); }
        }

        return info.Tag;
    }

    public InstallStaging StageForReplace(string targetDirectory, string? previousTag, bool keepAsBackup)
    {
        targetDirectory = Path.GetFullPath(targetDirectory);

        if (File.Exists(targetDirectory))
        {
            File.Delete(targetDirectory);
            return new InstallStaging(targetDirectory, null, null);
        }

        if (!HasContent(targetDirectory))
        {
            TryDeleteDirectory(targetDirectory);
            return new InstallStaging(targetDirectory, null, null);
        }

        var asBackup = keepAsBackup && IsSameDirectory(targetDirectory, _installDir);
        if (asBackup)
            WriteBuildMarker(targetDirectory, previousTag);

        var stagedPath = targetDirectory + ".replaced";
        TryDeleteDirectory(stagedPath);

        Directory.Move(targetDirectory, stagedPath);

        return new InstallStaging(targetDirectory, stagedPath, asBackup ? _backupDir : null);
    }

    public bool IsInsideManagedInstall(string path) => GetManagedRoot(path) != null;

    public string? GetManagedRoot(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        string full;
        try { full = Path.GetFullPath(path); }
        catch { return null; }

        if (IsSameOrUnder(full, _installDir)) return _installDir;
        if (IsSameOrUnder(full, _backupDir)) return _backupDir;
        return null;
    }

    private async Task<string?> ReadInstalledTagAsync(string directory)
    {
        var recorded = ReadBuildMarker(directory)?.Tag;
        if (!string.IsNullOrEmpty(recorded)) return recorded;

        var exePath = GetLlamaServerPath(directory);
        return exePath == null ? null : await GetLocalVersionTagAsync(exePath);
    }

    public static void RecordBuildTag(string directory, string tag) => WriteBuildMarker(directory, tag);

    public async Task<string?> IdentifyBackupBuildAsync()
    {
        var exePath = GetLlamaServerPath(_backupDir);
        if (exePath == null) return null;

        var before = ReadBuildMarker(_backupDir);

        var tag = await GetLocalVersionTagAsync(exePath);
        if (string.IsNullOrEmpty(tag)) return null;

        var after = ReadBuildMarker(_backupDir);
        if (after?.SavedAt != before?.SavedAt || !string.IsNullOrEmpty(after?.Tag)) return null;

        WriteBuildMarker(_backupDir, tag, before?.SavedAt);
        return tag;
    }

    private static void WriteBuildMarker(string directory, string? tag, DateTime? savedAt = null)
    {
        try
        {
            var marker = new BuildMarker { Tag = tag ?? "", SavedAt = savedAt ?? DateTime.Now };
            File.WriteAllText(
                Path.Combine(directory, BuildMarkerFileName),
                JsonSerializer.Serialize(marker));
        }
        catch { }
    }

    private static BuildMarker? ReadBuildMarker(string directory)
    {
        try
        {
            var path = Path.Combine(directory, BuildMarkerFileName);
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<BuildMarker>(File.ReadAllText(path));
        }
        catch
        {
            return null;
        }
    }

    private static bool HasContent(string directory)
    {
        try
        {
            return Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any();
        }
        catch
        {
            return false;
        }
    }

    private static long GetDirectorySize(string directory)
    {
        long total = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            {
                try { total += new FileInfo(file).Length; } catch { }
            }
        }
        catch { }
        return total;
    }

    internal static bool TryDeleteDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsSameDirectory(string left, string right) =>
        string.Equals(Normalize(left), Normalize(right), PathComparison);

    private static bool IsSameOrUnder(string path, string root)
    {
        var normalizedPath = Normalize(path);
        var normalizedRoot = Normalize(root);

        if (string.Equals(normalizedPath, normalizedRoot, PathComparison)) return true;
        return normalizedPath.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, PathComparison);
    }

    private static string Normalize(string path)
    {
        try { path = Path.GetFullPath(path); }
        catch { }
        return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private static StringComparison PathComparison => RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    private class BuildMarker
    {
        public string Tag { get; set; } = "";
        public DateTime SavedAt { get; set; }
    }

    public static string GetUniqueSubfolderPath(string baseDirectory, string name)
    {
        var sanitized = SanitizeFolderName(name);
        var target = Path.Combine(baseDirectory, sanitized);
        if (!Directory.Exists(target) && !File.Exists(target))
            return target;

        int index = 1;
        while (true)
        {
            var candidate = Path.Combine(baseDirectory, $"{sanitized}({index})");
            if (!Directory.Exists(candidate) && !File.Exists(candidate))
                return candidate;
            index++;
        }
    }

    private static string SanitizeFolderName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new System.Text.StringBuilder(name.Length);
        foreach (var c in name)
        {
            if (Array.IndexOf(invalid, c) >= 0 || c == '.' || c == ' ')
                sb.Append('_');
            else
                sb.Append(c);
        }
        var result = sb.ToString();
        if (string.IsNullOrEmpty(result))
            result = "llama.cpp";
        return result;
    }

    public bool IsLlamaCppInstalled()
    {
        return Directory.Exists(_installDir) &&
               Directory.EnumerateFileSystemEntries(_installDir).Any();
    }

    public async Task<string?> GetLatestReleaseTagAsync()
    {
        try
        {
            return LatestBuild(await GetLatestReleasesAsync())?.Tag;
        }
        catch
        {
            return null;
        }
    }

    public async Task<string?> GetLocalVersionTagAsync(string exePath)
    {
        try
        {
            if (!File.Exists(exePath)) return null;

            var psi = new ProcessStartInfo(exePath, "--version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(psi);
            if (process == null) return null;

            var stdout = await process.StandardOutput.ReadToEndAsync();
            var stderr = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();

            return ParseVersionTag(stdout + "\n" + stderr);
        }
        catch
        {
            return null;
        }
    }

    public static string? ParseVersionTag(string output)
    {
        var build = Regex.Match(output, @"\bbuild\s+(\d+)", RegexOptions.IgnoreCase);
        if (build.Success && long.TryParse(build.Groups[1].Value, out var buildNumber) && buildNumber > 0)
            return $"b{buildNumber}";

        var version = Regex.Match(output, @"version\s*:\s*(\d+)", RegexOptions.IgnoreCase);
        if (version.Success && long.TryParse(version.Groups[1].Value, out var number) && number > 0)
        {
            return $"b{number}";
        }

        return null;
    }

    public bool IsInPath(string directory)
    {
        var userPath = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) ?? "";
        var separator = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? ';' : ':';
        var entries = userPath.Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var normalizedDir = directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var comparison = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        foreach (var entry in entries)
        {
            var normalizedEntry = entry.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(normalizedEntry, normalizedDir, comparison))
                return true;
        }
        return false;
    }

    public async Task AddToPathIfNeededAsync(string directory)
    {
        var userPath = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) ?? "";
        var separator = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? ';' : ':';
        var entries = userPath.Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var normalizedDir = directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var comparison = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        foreach (var entry in entries)
        {
            var normalizedEntry = entry.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(normalizedEntry, normalizedDir, comparison))
                return;
        }

        var newPath = string.IsNullOrEmpty(userPath) ? normalizedDir : $"{userPath}{separator}{normalizedDir}";
        Environment.SetEnvironmentVariable("PATH", newPath, EnvironmentVariableTarget.User);

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            try
            {
                BroadcastSettingChange();
            }
            catch { }
        }
    }

    private void BroadcastSettingChange()
    {
        var result = NativeMethods.SendMessageTimeout(
            NativeMethods.HWND_BROADCAST,
            NativeMethods.WM_SETTINGCHANGE,
            IntPtr.Zero,
            "Environment",
            NativeMethods.SMTO_ABORTIFHUNG,
            5000,
            out _);
    }

    private static void ExtractDllsFromZip(string archivePath, string destDir)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue;
            if (!entry.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) continue;
            entry.ExtractToFile(Path.Combine(destDir, entry.Name), overwrite: true);
        }
    }

    private static void ExtractZipWithFlatten(string archivePath, string destDir)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        var entries = archive.Entries.ToList();

        var serverEntry = entries.FirstOrDefault(e =>
            e.Name.Equals("llama-server.exe", StringComparison.OrdinalIgnoreCase) ||
            e.Name.Equals("llama-server", StringComparison.OrdinalIgnoreCase));

        if (serverEntry == null)
        {
            archive.ExtractToDirectory(destDir, overwriteFiles: true);
            return;
        }

        var serverFullDir = Path.GetDirectoryName(serverEntry.FullName);
        if (string.IsNullOrEmpty(serverFullDir))
        {
            archive.ExtractToDirectory(destDir, overwriteFiles: true);
            return;
        }

        string prefix = serverFullDir.Replace('/', Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

        foreach (var entry in entries)
        {
            if (string.IsNullOrEmpty(entry.Name) && entry.FullName.EndsWith("/"))
                continue;

            var relativePath = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
            if (relativePath.StartsWith(prefix))
                relativePath = relativePath[prefix.Length..];
            else
                continue;

            var destPath = Path.GetFullPath(Path.Combine(destDir, relativePath));
            if (!destPath.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(destDir)) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new InvalidDataException($"Invalid archive path {entry.FullName}");
            var destEntryDir = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(destEntryDir))
                Directory.CreateDirectory(destEntryDir);

            entry.ExtractToFile(destPath, overwrite: true);
        }
    }

    internal static void ExtractTarGzWithFlatten(string archivePath, string destDir, bool runtimeOnly = false)
    {
        using var file = File.OpenRead(archivePath);
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        var temp = Directory.CreateTempSubdirectory("llama_cpp_extract_");
        try
        {
            System.Formats.Tar.TarFile.ExtractToDirectory(gzip, temp.FullName, overwriteFiles: false);
            var marker = runtimeOnly ? "libcudart.so*" : "llama-server";
            var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
            var root = temp.EnumerateFiles(marker, options).FirstOrDefault()?.Directory
                ?? throw new InvalidDataException($"Missing {marker} in archive");

            foreach (var directory in root.EnumerateDirectories("*", options).Prepend(root))
            foreach (var source in directory.EnumerateFiles())
            {
                if (runtimeOnly && !source.Name.Contains(".so", StringComparison.Ordinal)) continue;
                var target = Path.Combine(destDir, Path.GetRelativePath(root.FullName, source.FullName));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (source.LinkTarget is string link)
                {
                    if (link != Path.GetFileName(link) || link is "." or "..")
                        throw new InvalidDataException($"Invalid library link {source.Name}");
                    File.CreateSymbolicLink(target, link);
                }
                else
                    source.CopyTo(target, overwrite: true);
            }
        }
        finally
        {
            try { temp.Delete(true); } catch { }
        }
    }

    private static class NativeMethods
    {
        public static readonly IntPtr HWND_BROADCAST = new(0xFFFF);
        public const int WM_SETTINGCHANGE = 0x001A;
        public const uint SMTO_ABORTIFHUNG = 0x0002;

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessageTimeout(
            IntPtr hWnd, uint Msg, IntPtr wParam, string lParam,
            uint fuFlags, uint uTimeout, out IntPtr lpdwResult);
    }
}
