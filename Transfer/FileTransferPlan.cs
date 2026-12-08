using System.Security.Cryptography;

namespace MouseBridge.Transfer;

public sealed record PlannedTransferEntry(
    TransferEntry Entry,
    string SourcePath);

public sealed class FileTransferPlan
{
    private FileTransferPlan(
        string transferId,
        List<PlannedTransferEntry> entries,
        long totalBytes)
    {
        TransferId = transferId;
        Entries = entries;
        TotalBytes = totalBytes;
    }

    public string TransferId { get; }

    public IReadOnlyList<PlannedTransferEntry> Entries { get; }

    public long TotalBytes { get; }

    public TransferEntry[] ToWireEntries() =>
        Entries.Select(entry => entry.Entry).ToArray();

    public static bool TryCreate(
        IReadOnlyList<string> paths,
        out FileTransferPlan? plan,
        out string error)
    {
        plan = null;
        error = "";

        if (paths.Count == 0)
        {
            error = "没有可发送的文件";
            return false;
        }

        var entries = new List<PlannedTransferEntry>();
        var usedRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenSources = new HashSet<string>(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        long totalBytes = 0;
        var skippedLinks = 0;

        try
        {
            foreach (var rawPath in paths)
            {
                if (string.IsNullOrWhiteSpace(rawPath))
                {
                    continue;
                }

                string fullPath;
                try
                {
                    fullPath = Path.GetFullPath(rawPath);
                }
                catch (Exception ex)
                {
                    Log.Warn($"跳过无效路径 {rawPath}: {ex.Message}");
                    continue;
                }

                if (!seenSources.Add(fullPath))
                {
                    continue;
                }

                var trimmed = fullPath.TrimEnd(
                    Path.DirectorySeparatorChar,
                    Path.AltDirectorySeparatorChar);
                var root = Path.GetPathRoot(fullPath)?.TrimEnd(
                    Path.DirectorySeparatorChar,
                    Path.AltDirectorySeparatorChar);
                if (trimmed.Length == 0 || string.Equals(trimmed, root, StringComparison.OrdinalIgnoreCase))
                {
                    Log.Warn($"跳过磁盘根目录: {fullPath}");
                    continue;
                }

                var isDirectory = Directory.Exists(fullPath);
                var isFile = File.Exists(fullPath);
                if (!isDirectory && !isFile)
                {
                    Log.Warn($"跳过不存在或无法访问的路径: {fullPath}");
                    continue;
                }

                var attributes = File.GetAttributes(fullPath);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    skippedLinks++;
                    Log.Warn($"跳过符号链接/联接点: {fullPath}");
                    continue;
                }

                var sourceName = Path.GetFileName(trimmed);
                var rootName = PortableNames.MakeUnique(
                    PortableNames.SanitizeComponent(sourceName),
                    usedRoots);

                if (isDirectory)
                {
                    var directoryInfo = new DirectoryInfo(fullPath);
                    AddEntry(
                        entries,
                        new TransferEntry(
                            rootName,
                            TransferEntryKind.Directory,
                            0,
                            directoryInfo.LastWriteTimeUtc.Ticks),
                        fullPath);
                    WalkDirectory(
                        fullPath,
                        rootName,
                        depth: 0,
                        entries,
                        ref totalBytes,
                        ref skippedLinks);
                }
                else
                {
                    var fileInfo = new FileInfo(fullPath);
                    totalBytes = checked(totalBytes + fileInfo.Length);
                    AddEntry(
                        entries,
                        new TransferEntry(
                            rootName,
                            TransferEntryKind.File,
                            fileInfo.Length,
                            fileInfo.LastWriteTimeUtc.Ticks),
                        fullPath);
                }
            }
        }
        catch (OverflowException)
        {
            error = "文件总大小超出支持范围";
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }

        if (entries.Count == 0)
        {
            error = "没有可发送的文件（符号链接会被跳过）";
            return false;
        }

        if (skippedLinks > 0)
        {
            Log.Warn($"有 {skippedLinks} 个符号链接/联接点未包含在传输中。");
        }

        var transferId = Convert.ToHexString(RandomNumberGenerator.GetBytes(8))
            .ToLowerInvariant();
        plan = new FileTransferPlan(transferId, entries, totalBytes);
        return true;
    }

    private static void WalkDirectory(
        string directoryPath,
        string relativeRoot,
        int depth,
        List<PlannedTransferEntry> entries,
        ref long totalBytes,
        ref int skippedLinks)
    {
        if (depth >= 64)
        {
            Log.Warn($"目录层级过深，已跳过: {directoryPath}");
            return;
        }

        string[] children;
        try
        {
            children = Directory.GetFileSystemEntries(directoryPath);
        }
        catch (Exception ex)
        {
            Log.Warn($"无法读取目录 {directoryPath}: {ex.Message}");
            return;
        }

        Array.Sort(children, StringComparer.OrdinalIgnoreCase);
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var childPath in children)
        {
            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(childPath);
            }
            catch (Exception ex)
            {
                Log.Debug($"跳过无法访问的条目 {childPath}: {ex.Message}");
                continue;
            }

            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                skippedLinks++;
                continue;
            }

            var name = PortableNames.MakeUnique(
                PortableNames.SanitizeComponent(Path.GetFileName(childPath)),
                usedNames);
            var relativePath = $"{relativeRoot}/{name}";

            if ((attributes & FileAttributes.Directory) != 0)
            {
                var info = new DirectoryInfo(childPath);
                AddEntry(
                    entries,
                    new TransferEntry(
                        relativePath,
                        TransferEntryKind.Directory,
                        0,
                        info.LastWriteTimeUtc.Ticks),
                    childPath);
                WalkDirectory(
                    childPath,
                    relativePath,
                    depth + 1,
                    entries,
                    ref totalBytes,
                    ref skippedLinks);
            }
            else
            {
                var info = new FileInfo(childPath);
                totalBytes = checked(totalBytes + info.Length);
                AddEntry(
                    entries,
                    new TransferEntry(
                        relativePath,
                        TransferEntryKind.File,
                        info.Length,
                        info.LastWriteTimeUtc.Ticks),
                    childPath);
            }
        }
    }

    private static void AddEntry(
        List<PlannedTransferEntry> entries,
        TransferEntry entry,
        string sourcePath)
    {
        if (entries.Count >= Wire.MaxTransferEntries)
        {
            throw new InvalidOperationException(
                $"文件数量超过单次传输上限 {Wire.MaxTransferEntries}");
        }
        if (entry.RelativePath.Length > Wire.MaxTransferPathLength)
        {
            throw new InvalidOperationException($"文件路径过长: {entry.RelativePath}");
        }

        entries.Add(new PlannedTransferEntry(entry, sourcePath));
    }
}
