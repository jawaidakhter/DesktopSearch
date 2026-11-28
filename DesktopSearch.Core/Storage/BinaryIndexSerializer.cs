using System.IO.Compression;
using DesktopSearch.Core.Models;

namespace DesktopSearch.Core.Storage;

/// <summary>
/// Persists and loads the in-memory file index using a versioned, Brotli-compressed binary format
/// with parent-relative path reconstruction and CRC32 integrity verification.
/// </summary>
public static class BinaryIndexSerializer
{
    private const uint MagicHeader = 0x58495344; // "DSIX"
    private const int FormatVersion = 1;

    private static readonly uint[] CrcTable = CreateCrc32Table();

    public sealed record LoadedIndex(
        List<IndexedEntry> Entries,
        DateTime LastSavedUtc,
        uint SettingsHash);

    public static async Task SaveAsync(
        string filePath,
        IReadOnlyList<IndexedEntry> entries,
        uint settingsHash,
        CancellationToken cancellationToken = default)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tempPath = filePath + ".tmp";

        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var payloadStream = new MemoryStream(capacity: Math.Max(4096, entries.Count * 48));
            using (var brotli = new BrotliStream(payloadStream, CompressionLevel.Fastest, leaveOpen: true))
            using (var writer = new BinaryWriter(brotli))
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    if ((i & 4095) == 0)
                        cancellationToken.ThrowIfCancellationRequested();

                    var e = entries[i];
                    writer.Write(e.Id);
                    writer.Write(e.ParentId);
                    writer.Write(e.Name);
                    // Only store FullPath for root entries (ParentId < 0) to avoid path duplication.
                    if (e.ParentId < 0)
                        writer.Write(e.FullPath);
                    writer.Write(e.SizeBytes);
                    writer.Write(e.CreatedUtc.Ticks);
                    writer.Write(e.ModifiedUtc.Ticks);
                    writer.Write((int)e.Attributes);
                    writer.Write(e.IsDirectory);
                }
            }

            var compressed = payloadStream.ToArray();
            var crc = ComputeCrc32(compressed);

            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536))
            using (var headerWriter = new BinaryWriter(fs))
            {
                headerWriter.Write(MagicHeader);
                headerWriter.Write(FormatVersion);
                headerWriter.Write(DateTime.UtcNow.Ticks);
                headerWriter.Write(settingsHash);
                headerWriter.Write(entries.Count);
                headerWriter.Write(compressed.Length);
                headerWriter.Write(compressed);
                headerWriter.Write(crc);
                fs.Flush(flushToDisk: true);
            }

            File.Move(tempPath, filePath, overwrite: true);
        }, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<LoadedIndex?> LoadAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(filePath))
            return null;

        return await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
            using var reader = new BinaryReader(fs);

            if (fs.Length < 32)
                return null;

            uint magic = reader.ReadUInt32();
            int version = reader.ReadInt32();
            if (magic != MagicHeader || version != FormatVersion)
                return null;

            var lastSavedUtc = new DateTime(reader.ReadInt64(), DateTimeKind.Utc);
            uint settingsHash = reader.ReadUInt32();
            int count = reader.ReadInt32();
            int compressedLength = reader.ReadInt32();

            if (count < 0 || compressedLength < 0 || fs.Position + compressedLength + 4 > fs.Length)
                return null;

            var compressed = reader.ReadBytes(compressedLength);
            uint expectedCrc = reader.ReadUInt32();
            if (ComputeCrc32(compressed) != expectedCrc)
                return null;

            var rawRecords = new RawRecord[count];
            var pathById = new Dictionary<int, string>(count);

            using var payloadStream = new MemoryStream(compressed, writable: false);
            using var brotli = new BrotliStream(payloadStream, CompressionMode.Decompress);
            using var payloadReader = new BinaryReader(brotli);

            for (int i = 0; i < count; i++)
            {
                if ((i & 4095) == 0)
                    cancellationToken.ThrowIfCancellationRequested();

                int id = payloadReader.ReadInt32();
                int parentId = payloadReader.ReadInt32();
                string name = payloadReader.ReadString();
                string? rootFullPath = parentId < 0 ? payloadReader.ReadString() : null;
                long size = payloadReader.ReadInt64();
                long createdTicks = payloadReader.ReadInt64();
                long modifiedTicks = payloadReader.ReadInt64();
                var attrs = (FileAttributes)payloadReader.ReadInt32();
                bool isDir = payloadReader.ReadBoolean();

                rawRecords[i] = new RawRecord(id, parentId, name, rootFullPath, size, createdTicks, modifiedTicks, attrs, isDir);
                if (rootFullPath is not null)
                    pathById[id] = rootFullPath;
            }

            // Reconstruct FullPath via ParentId lookup.
            var indexById = new Dictionary<int, int>(count);
            for (int i = 0; i < count; i++)
                indexById[rawRecords[i].Id] = i;

            string ResolvePath(int id)
            {
                if (pathById.TryGetValue(id, out var cached))
                    return cached;

                var rec = rawRecords[indexById[id]];
                if (rec.ParentId < 0)
                {
                    var p = rec.RootFullPath ?? rec.Name;
                    pathById[id] = p;
                    return p;
                }

                var parentPath = ResolvePath(rec.ParentId);
                var full = Path.Combine(parentPath, rec.Name);
                pathById[id] = full;
                return full;
            }

            var entries = new List<IndexedEntry>(count);
            for (int i = 0; i < count; i++)
            {
                var r = rawRecords[i];
                var fullPath = ResolvePath(r.Id);
                var ext = r.IsDirectory
                    ? string.Empty
                    : Path.GetExtension(r.Name).TrimStart('.').ToLowerInvariant();

                entries.Add(new IndexedEntry(
                    r.Id,
                    r.ParentId,
                    r.Name,
                    fullPath,
                    ext,
                    r.SizeBytes,
                    new DateTime(r.CreatedTicks, DateTimeKind.Utc),
                    new DateTime(r.ModifiedTicks, DateTimeKind.Utc),
                    r.Attributes,
                    r.IsDirectory));
            }

            return new LoadedIndex(entries, lastSavedUtc, settingsHash);
        }, cancellationToken).ConfigureAwait(false);
    }

    private readonly record struct RawRecord(
        int Id,
        int ParentId,
        string Name,
        string? RootFullPath,
        long SizeBytes,
        long CreatedTicks,
        long ModifiedTicks,
        FileAttributes Attributes,
        bool IsDirectory);

    private static uint[] CreateCrc32Table()
    {
        const uint poly = 0xEDB88320u;
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint crc = i;
            for (int j = 0; j < 8; j++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ poly : crc >> 1;
            table[i] = crc;
        }
        return table;
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (byte b in data)
            crc = (crc >> 8) ^ CrcTable[(crc ^ b) & 0xFF];
        return ~crc;
    }
}
