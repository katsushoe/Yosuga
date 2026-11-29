using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace Yosuga.Tray;

internal sealed class ReleasePackage(string root)
{
    private const long MaximumBytes = 1024L * 1024 * 1024;
    private static readonly string[] Required = ["Yosuga.exe", "Yosuga.Tray.exe", "Yosuga.dll",
        "Yosuga.Tray.dll", "webui/index.html"];

    internal async Task StageAsync(string expectedVersion, string zipPath, string digestPath, CancellationToken cancellation)
    {
        using var zip = File.OpenRead(zipPath);
        var digest = (await File.ReadAllTextAsync(digestPath, cancellation)).TrimEnd('\r', '\n');
        if (zip.Length > MaximumBytes || !IsHash(digest) ||
            Convert.ToHexStringLower(await SHA256.HashDataAsync(zip, cancellation)) != digest)
            throw new InvalidDataException("RELEASE_ZIP_HASH_INVALID");
        zip.Position = 0;
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read);
        if (archive.Entries.Count > 4000) throw new InvalidDataException("RELEASE_ENTRY_LIMIT");

        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var entry in archive.Entries)
        {
            ValidatePath(entry.FullName);
            var kind = (entry.ExternalAttributes >> 16) & 0xF000;
            if (kind is not (0 or 0x8000) || (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0 ||
                !entries.TryAdd(entry.FullName, entry))
                throw new InvalidDataException("RELEASE_ENTRY_INVALID");
            total += entry.Length;
            if (entry.Length < 0 || total < 0 || total > MaximumBytes)
                throw new InvalidDataException("RELEASE_SIZE_LIMIT");
        }
        var manifest = await ReadMetadataAsync(entries, "release.json", cancellation);
        var signature = await ReadMetadataAsync(entries, "release.sig", cancellation);
        using var verifier = RSA.Create();
        verifier.ImportFromPem(await File.ReadAllTextAsync(Path.Combine(root, "config", "release-public-key.pem"), cancellation));
        if (!verifier.VerifyData(manifest, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
            throw new InvalidDataException("RELEASE_SIGNATURE_INVALID");

        using var document = JsonDocument.Parse(manifest);
        var data = document.RootElement;
        var version = data.GetProperty("version").GetString();
        if (version != expectedVersion || !Version.TryParse(version, out var parsed) || parsed.ToString() != version ||
            data.GetProperty("architecture").GetString() != "x64" ||
            data.GetProperty("schema_after").GetInt32() < 1 ||
            data.GetProperty("old_reader_min").GetInt32() < 1 ||
            data.GetProperty("old_reader_max").GetInt32() < data.GetProperty("old_reader_min").GetInt32())
            throw new InvalidDataException("RELEASE_MANIFEST_INVALID");
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in data.GetProperty("files").EnumerateObject())
        {
            ValidatePath(entry.Name);
            if (entry.Name.Equals("release.json", StringComparison.OrdinalIgnoreCase) ||
                entry.Name.Equals("release.sig", StringComparison.OrdinalIgnoreCase) ||
                entry.Value.GetString() is not { } hash || !IsHash(hash) || !files.TryAdd(entry.Name, hash))
                throw new InvalidDataException("RELEASE_MANIFEST_INVALID");
        }
        if (Required.Any(path => !files.ContainsKey(path)) || files.Count + 2 != entries.Count)
            throw new InvalidDataException("RELEASE_FILES_MISSING");
        if (new DriveInfo(Path.GetPathRoot(root)!).AvailableFreeSpace < total)
            throw new IOException("RELEASE_DISK_SPACE");

        var staging = Path.Combine(root, "updates", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            foreach (var (path, hash) in files)
            {
                if (!entries.TryGetValue(path, out var entry)) throw new InvalidDataException("RELEASE_FILES_MISSING");
                var destination = Path.Combine(staging, path);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                await using var source = entry.Open();
                await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
                    81920, FileOptions.Asynchronous);
                await CopyEntryAsync(source, output, entry.Length, cancellation);
                output.Position = 0;
                if (Convert.ToHexStringLower(await SHA256.HashDataAsync(output, cancellation)) != hash)
                    throw new InvalidDataException("RELEASE_FILE_HASH_INVALID");
                output.Flush(flushToDisk: true);
            }
            VerifyExecutableVersion(staging, "Yosuga.exe", parsed);
            VerifyExecutableVersion(staging, "Yosuga.Tray.exe", parsed);
            await File.WriteAllBytesAsync(Path.Combine(staging, "release.json"), manifest, cancellation);
            var destinationPath = Path.Combine(root, "app", version);
            Directory.Move(staging, destinationPath);
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
    }

    private static async Task CopyEntryAsync(Stream source, Stream target, long length, CancellationToken cancellation)
    {
        var buffer = new byte[81920];
        long total = 0;
        int count;
        while ((count = await source.ReadAsync(buffer, cancellation)) != 0)
        {
            total += count;
            if (total > length) throw new InvalidDataException("RELEASE_SIZE_INVALID");
            await target.WriteAsync(buffer.AsMemory(0, count), cancellation);
        }
        if (total != length) throw new InvalidDataException("RELEASE_SIZE_INVALID");
    }

    private static async Task<byte[]> ReadMetadataAsync(Dictionary<string, ZipArchiveEntry> entries,
        string path, CancellationToken cancellation)
    {
        if (!entries.TryGetValue(path, out var entry) || entry.Length > 1_000_000)
            throw new InvalidDataException("RELEASE_METADATA_INVALID");
        await using var source = entry.Open();
        using var bytes = new MemoryStream();
        await CopyEntryAsync(source, bytes, entry.Length, cancellation);
        return bytes.ToArray();
    }

    private static bool IsHash(string text) => text.Length == 64 &&
        text.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static void VerifyExecutableVersion(string folder, string name, Version expected)
    {
        var actual = FileVersionInfo.GetVersionInfo(Path.Combine(folder, name));
        if (actual.FileMajorPart != expected.Major || actual.FileMinorPart != expected.Minor ||
            actual.FileBuildPart != Math.Max(0, expected.Build) || actual.FilePrivatePart != Math.Max(0, expected.Revision))
            throw new InvalidDataException("RELEASE_EXECUTABLE_VERSION_INVALID");
    }

    private static void ValidatePath(string path)
    {
        foreach (var part in path.Split('/'))
        {
            var stem = part.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
            if (part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') ||
                part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                part.Contains('\\') || part.Contains(':') ||
                stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
                stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) ||
                    stem.StartsWith("LPT", StringComparison.Ordinal)) && "0123456789¹²³".Contains(stem[3]))
                throw new InvalidDataException("RELEASE_PATH_INVALID");
        }
    }
}
