using System.Security.Cryptography;
using Contracts;

namespace ProcessingService;

// Runs once every chunk of a transfer is present: verify the hash, then publish or dead-letter.
public sealed class TransferCompleter(TransferStore store, IDeadLetterPublisher deadLetters)
{
    public async Task CompleteAsync(TransferManifest manifest)
    {
        var partPath = store.PartPath(manifest.TransferId);
        var outputPath = store.OutputPath(manifest.TransferId, manifest.FileName);

        // Already published by an earlier run (crash between the move and the commit): just clean up.
        if (File.Exists(outputPath))
        {
            File.Delete(partPath);
            File.Delete(store.ManifestPath(manifest.TransferId));
            return;
        }

        string actual;
        await using (var partStream = File.OpenRead(partPath))
        {
            actual = Convert.ToHexString(await SHA256.HashDataAsync(partStream)).ToLowerInvariant();
        }

        if (actual == manifest.Sha256)
        {
            File.Move(partPath, outputPath);
            File.Delete(store.ManifestPath(manifest.TransferId));
            Console.WriteLine($"published {manifest.FileName}");
            return;
        }

        // Hash mismatch: keep the bytes for inspection, log, and dead-letter.
        File.Move(partPath, Path.Combine(store.FailedDir, $"{manifest.TransferId}.part"));
        File.Move(store.ManifestPath(manifest.TransferId), Path.Combine(store.FailedDir, $"{manifest.TransferId}.manifest.json"));
        Console.Error.WriteLine($"FAILED {manifest.FileName}: expected {manifest.Sha256}, got {actual}");

        await deadLetters.PublishAsync(new DeadLetterMessage(manifest.TransferId, manifest.FileName, "sha256 mismatch", manifest.Sha256, actual));
    }
}
