using Contracts;

namespace ProcessingService;

public sealed class ChunkAssembler(TransferStore store)
{
    // Applies one chunk. The caller commits the Kafka offset only after this returns.
    public TransferManifest Apply(FileChunkMessage message)
    {
        var manifest = store.Load(message.TransferId) ?? store.Create(message);

        if (WriteChunk(manifest, message))
        {
            manifest.Received.Add(message.ChunkIndex);
            store.Save(manifest);
        }

        return manifest;
    }

    // Returns true if the chunk was new, false if it was a duplicate.
    private bool WriteChunk(TransferManifest manifest, FileChunkMessage message)
    {
        // Kafka messages are untrusted: an index outside the file would grow the temp file.
        if (message.ChunkIndex < 0 || message.ChunkIndex >= manifest.ChunkCount)
            throw new ArgumentOutOfRangeException(nameof(message), $"chunk index {message.ChunkIndex} is outside 0..{manifest.ChunkCount - 1}");

        if (manifest.Received.Contains(message.ChunkIndex))
            return false;

        // FileMode.Open does not truncate the pre-sized temp file.
        using var part = new FileStream(store.PartPath(message.TransferId), FileMode.Open, FileAccess.Write, FileShare.None);
        part.Seek((long)message.ChunkIndex * message.ChunkSize, SeekOrigin.Begin);
        part.Write(message.Data);
        // Flush to disk before the manifest records the chunk, so a crash cannot leave the manifest ahead of the data.
        part.Flush(flushToDisk: true);
        return true;
    }
}
