using System.Security.Cryptography;
using Contracts;
using Xunit;

namespace ProcessingService.Tests;

public class FileChunkerTests
{
    [Fact]
    public void Split_ShortLastChunk_HasCorrectSizesAndCount()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Root, "scan.pdf");
        var content = new byte[25];
        Random.Shared.NextBytes(content);
        File.WriteAllBytes(path, content);

        var chunks = FileChunker.Split(path, Guid.NewGuid(), chunkSize: 10).ToList();

        Assert.Equal(3, chunks.Count);
        Assert.Equal([10, 10, 5], chunks.Select(c => c.Data.Length));
        Assert.All(chunks, c => Assert.Equal(3, c.ChunkCount));
        Assert.All(chunks, c => Assert.Equal(25, c.FileSize));
        Assert.Equal([0, 1, 2], chunks.Select(c => c.ChunkIndex));
    }

    [Fact]
    public void Split_ExactMultiple_HasNoEmptyTrailingChunk()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Root, "scan.pdf");
        File.WriteAllBytes(path, new byte[20]);

        var chunks = FileChunker.Split(path, Guid.NewGuid(), chunkSize: 10).ToList();

        Assert.Equal(2, chunks.Count);
        Assert.All(chunks, c => Assert.Equal(10, c.Data.Length));
    }

    [Fact]
    public void Split_EveryChunkCarriesTheWholeFileHash()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Root, "scan.pdf");
        var content = new byte[100];
        Random.Shared.NextBytes(content);
        File.WriteAllBytes(path, content);
        var expected = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();

        var chunks = FileChunker.Split(path, Guid.NewGuid(), chunkSize: 30).ToList();

        Assert.All(chunks, c => Assert.Equal(expected, c.Sha256));
    }

    [Fact]
    public void Split_EmptyFile_Throws()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Root, "empty.pdf");
        File.WriteAllBytes(path, []);

        Assert.Throws<ArgumentException>(() => FileChunker.Split(path, Guid.NewGuid(), chunkSize: 10).ToList());
    }
}
