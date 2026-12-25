using Contracts;
using Xunit;

namespace ProcessingService.Tests;

public class TransferStoreTests
{
    private static FileChunkMessage FirstChunk(Guid id, string fileName = "scan.pdf") =>
        new(id, fileName, FileSize: 100, ChunkSize: 40, ChunkIndex: 0, ChunkCount: 3, Sha256: "abc", Data: [1, 2, 3]);

    [Fact]
    public void Create_PreallocatesPartFileToFullSize()
    {
        using var dir = new TempDir();
        var store = new TransferStore(dir.Root);
        var id = Guid.NewGuid();

        store.Create(FirstChunk(id));

        Assert.Equal(100, new FileInfo(store.PartPath(id)).Length);
    }

    [Fact]
    public void Create_KeepsOnlyTheFileNameFromUntrustedInput()
    {
        using var dir = new TempDir();
        var store = new TransferStore(dir.Root);

        var manifest = store.Create(FirstChunk(Guid.NewGuid(), fileName: "../../etc/evil.pdf"));

        Assert.Equal("evil.pdf", manifest.FileName);
    }

    [Fact]
    public void Save_then_Load_keepsReceivedIndexes()
    {
        using var dir = new TempDir();
        var store = new TransferStore(dir.Root);
        var id = Guid.NewGuid();
        var manifest = store.Create(FirstChunk(id));
        manifest.Received.AddRange([0, 2]);

        store.Save(manifest);
        var loaded = store.Load(id);

        Assert.NotNull(loaded);
        Assert.Equal([0, 2], loaded!.Received);
        Assert.Equal(3, loaded.ChunkCount);
    }

    [Fact]
    public void Load_UnknownTransfer_ReturnsNull()
    {
        using var dir = new TempDir();
        var store = new TransferStore(dir.Root);

        Assert.Null(store.Load(Guid.NewGuid()));
    }

    [Fact]
    public void LoadAll_ReturnsEveryUnfinishedTransfer()
    {
        using var dir = new TempDir();
        var store = new TransferStore(dir.Root);
        store.Create(FirstChunk(Guid.NewGuid()));
        store.Create(FirstChunk(Guid.NewGuid()));

        Assert.Equal(2, store.LoadAll().Count());
    }

    [Fact]
    public void IsFinished_TrueOnlyWhenOutputOrFailedExists()
    {
        using var dir = new TempDir();
        var store = new TransferStore(dir.Root);
        var id = Guid.NewGuid();
        var message = FirstChunk(id);

        Assert.False(store.IsFinished(message));

        File.WriteAllText(store.OutputPath(id, "scan.pdf"), "done");
        Assert.True(store.IsFinished(message));
    }

    [Fact]
    public void DeleteStale_RemovesOnlyTransfersWithoutRecentActivity()
    {
        using var dir = new TempDir();
        var store = new TransferStore(dir.Root);
        var stale = store.Create(FirstChunk(Guid.NewGuid()));
        var fresh = store.Create(FirstChunk(Guid.NewGuid()));
        File.SetLastWriteTimeUtc(store.ManifestPath(stale.TransferId), DateTime.UtcNow.AddDays(-2));
        var logged = new List<string>();

        var removed = store.DeleteStale(TimeSpan.FromHours(24), logged.Add);

        Assert.Equal(1, removed);
        Assert.False(File.Exists(store.PartPath(stale.TransferId)));
        Assert.False(File.Exists(store.ManifestPath(stale.TransferId)));
        Assert.True(File.Exists(store.PartPath(fresh.TransferId)));
        Assert.True(File.Exists(store.ManifestPath(fresh.TransferId)));
        Assert.Single(logged);
    }
}
