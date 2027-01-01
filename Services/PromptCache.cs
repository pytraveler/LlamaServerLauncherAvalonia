using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using LlamaServerLauncher.Models;

namespace LlamaServerLauncher.Services;

public static class PromptCache
{
    private static readonly Regex Entry = new(@"\A[0-9a-f]{16}-[0-9a-f]{32}\.cache\z", RegexOptions.CultureInvariant);

    public static string? Validate(ServerConfiguration config, bool probe = false)
    {
        if (config.MoeCacheCpuShare is double share && (!double.IsFinite(share) || share < 0 || share > 1)
            || config.CacheRam is < -1 || config.CacheDiskMaxSize is 0 or < -1 || config.CacheDiskMinTokens is < 0)
            return "DiskLimits";
        if (string.IsNullOrWhiteSpace(config.CacheDisk)) return null;
        if (config.CacheRam == 0) return "DiskDisabled";
        if (!probe) return null;
        if (config.RunInDocker && !Path.IsPathFullyQualified(config.CacheDisk)) return "DiskMissing";
        try
        {
            if (!Directory.Exists(config.CacheDisk)) return "DiskMissing";
            using var test = new FileStream(Path.Combine(config.CacheDisk, Path.GetRandomFileName()),
                FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return "DiskMissing";
        }
        return null;
    }

    public static List<FileInfo> Scan(string directory)
    {
        var root = new DirectoryInfo(directory);
        if (!root.Exists || root.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException(directory);
        return root.EnumerateFiles().Where(f => Entry.IsMatch(f.Name)
            && !f.Attributes.HasFlag(FileAttributes.ReparsePoint)).ToList();
    }

    public static void Clear(string directory, IReadOnlyList<FileInfo> confirmed)
    {
        var approved = confirmed.ToDictionary(f => f.FullName, StringComparer.Ordinal);
        foreach (var file in Scan(directory))
            if (approved.TryGetValue(file.FullName, out var old)
                && old.Length == file.Length && old.LastWriteTimeUtc == file.LastWriteTimeUtc)
                file.Delete();
    }
}
