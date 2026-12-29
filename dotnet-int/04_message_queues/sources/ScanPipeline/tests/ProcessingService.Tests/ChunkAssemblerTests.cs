using Contracts;
using Xunit;

namespace ProcessingService.Tests;

// These tests need ChunkAssembler.WriteChunk to be implemented. Until then they fail with NotImplementedException.
public class ChunkAssemblerTests
{
    private const int ChunkSize = 1024;

    private static List<FileChunkMessage> SplitFile(string path, Guid id) =>
        FileChunker.Split(path, id, ChunkSize).ToList();

    [Fact]
    public async Task ChunksInReverseOrder_ReassembleTheOriginalFile()
    {
        using var dir = new TempDir();
        var store = new TransferStore(dir.Root);
        var assembler = new ChunkAssembler(store);
        var source = Path.Combine(dir.Root, "scan.pdf");
        var content = new byte[ChunkSize + ChunkSize / 2]; // 1.5 chunks
        Random.Shared.NextBytes(content);
        File.WriteAllBytes(source, content);
        var id = Guid.NewGuid();

        TransferManifest? manifest = null;
        foreach (var chunk in SplitFile(source, id).AsEnumerable().Reverse())
        {
            manifest = assembler.Apply(chunk);
        }

        Assert.NotNull(manifest);
        Assert.Equal(manifest!.ChunkCount, manifest.Received.Count);
        Assert.Equal(content, File.ReadAllBytes(store.PartPath(id)));
    }

    [Fact]
    public void DuplicateChunk_IsCountedOnce()
    {
        using var dir = new TempDir();
        var store = new TransferStore(dir.Root);
        var assembler = new ChunkAssembler(store);
        var source = Path.Combine(dir.Root, "scan.pdf");
        File.WriteAllBytes(source, new byte[ChunkSize * 2]);
        var first = SplitFile(source, Guid.NewGuid())[0];

        assembler.Apply(first);
        var manifest = assembler.Apply(first);

        Assert.Equal([0], manifest.Received);
    }

    [Fact]
    public void AfterRestart_ResumesFromSavedManifest()
    {
        using var dir = new TempDir();
        var source = Path.Combine(dir.Root, "scan.pdf");
        var content = new byte[ChunkSize * 2];
        Random.Shared.NextBytes(content);
        File.WriteAllBytes(source, content);
        var chunks = SplitFile(source, Guid.NewGuid());

        // First process applies chunk 0, then "crashes".
        new ChunkAssembler(new TransferStore(dir.Root)).Apply(chunks[0]);

        // Second process (new store and assembler, same folder) applies chunk 1.
        var manifest = new ChunkAssembler(new TransferStore(dir.Root)).Apply(chunks[1]);

        Assert.Equal([0, 1], manifest.Received.Order());
        Assert.Equal(content, File.ReadAllBytes(new TransferStore(dir.Root).PartPath(chunks[0].TransferId)));
    }
}
