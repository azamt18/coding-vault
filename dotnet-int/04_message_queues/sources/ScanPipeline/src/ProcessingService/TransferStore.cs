using System.Text.Json;
using Contracts;

namespace ProcessingService;

// Restart state for one transfer. Saved after each chunk write, before the offset commit.
public sealed class TransferManifest
{
    public Guid TransferId { get; init; }
    public string FileName { get; init; } = "";
    public long FileSize { get; init; }
    public int ChunkSize { get; init; }
    public int ChunkCount { get; init; }
    public string Sha256 { get; init; } = "";
    public List<int> Received { get; init; } = [];
}

// Owns the on-disk layout: work/temp (in progress), work/output (verified), work/failed (dead-lettered).
public sealed class TransferStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public string TempDir { get; }
    public string OutputDir { get; }
    public string FailedDir { get; }

    public TransferStore(string workDir)
    {
        TempDir = Path.Combine(workDir, "temp");
        OutputDir = Path.Combine(workDir, "output");
        FailedDir = Path.Combine(workDir, "failed");
        Directory.CreateDirectory(TempDir);
        Directory.CreateDirectory(OutputDir);
        Directory.CreateDirectory(FailedDir);
    }

    public string PartPath(Guid transferId) => Path.Combine(TempDir, $"{transferId}.part");
    public string ManifestPath(Guid transferId) => Path.Combine(TempDir, $"{transferId}.manifest.json");

    public TransferManifest? Load(Guid transferId)
    {
        var path = ManifestPath(transferId);
        return File.Exists(path)
            ? JsonSerializer.Deserialize<TransferManifest>(File.ReadAllText(path), JsonOptions)
            : null;
    }

    // Creates the temp file at full size, so chunks can be written at any offset.
    public TransferManifest Create(FileChunkMessage first)
    {
        var manifest = new TransferManifest
        {
            TransferId = first.TransferId,
            // Kafka messages are untrusted input: keep only the file name, never a path.
            FileName = Path.GetFileName(first.FileName),
            FileSize = first.FileSize,
            ChunkSize = first.ChunkSize,
            ChunkCount = first.ChunkCount,
            Sha256 = first.Sha256,
        };
        using (var part = File.Create(PartPath(first.TransferId)))
        {
            part.SetLength(first.FileSize);
        }
        Save(manifest);
        return manifest;
    }

    // Write to a temp name, then move: a crash never leaves a half-written manifest.
    public void Save(TransferManifest manifest)
    {
        var path = ManifestPath(manifest.TransferId);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(manifest, JsonOptions));
        File.Move(tmp, path, overwrite: true);
    }

    public IEnumerable<TransferManifest> LoadAll()
    {
        foreach (var path in Directory.EnumerateFiles(TempDir, "*.manifest.json"))
        {
            var manifest = JsonSerializer.Deserialize<TransferManifest>(File.ReadAllText(path), JsonOptions);
            if (manifest is not null) yield return manifest;
        }
    }

    // Output names include the TransferId, so two files with the same name never collide.
    public string OutputPath(Guid transferId, string fileName) =>
        Path.Combine(OutputDir, $"{transferId}_{Path.GetFileName(fileName)}");

    // A transfer is finished when its file reached output/ or failed/. Late duplicates must not restart it.
    public bool IsFinished(FileChunkMessage message)
    {
        return File.Exists(OutputPath(message.TransferId, message.FileName))
            || File.Exists(Path.Combine(FailedDir, $"{message.TransferId}.manifest.json"));
    }

    // Removes transfers whose manifest has not changed for maxAge (a capture that stopped midway).
    // The manifest is rewritten after every chunk, so its write time shows the last activity.
    public int DeleteStale(TimeSpan maxAge, Action<string> log)
    {
        var cutoff = DateTime.UtcNow - maxAge;
        var removed = 0;
        foreach (var manifestPath in Directory.EnumerateFiles(TempDir, "*.manifest.json").ToList())
        {
            var lastActivity = File.GetLastWriteTimeUtc(manifestPath);
            if (lastActivity >= cutoff) continue;

            var transferId = Guid.Parse(Path.GetFileName(manifestPath).Replace(".manifest.json", ""));
            File.Delete(PartPath(transferId));
            File.Delete(manifestPath);
            log($"stale transfer {transferId} removed (no activity since {lastActivity:u})");
            removed++;
        }
        return removed;
    }
}
