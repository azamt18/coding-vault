using System.Security.Cryptography;
using Contracts;
using Xunit;

namespace ProcessingService.Tests;

public class TransferCompleterTests
{
    private sealed class FakeDeadLetterPublisher : IDeadLetterPublisher
    {
        public List<DeadLetterMessage> Published { get; } = [];

        public Task PublishAsync(DeadLetterMessage message)
        {
            Published.Add(message);
            return Task.CompletedTask;
        }
    }

    private static string Sha256Hex(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    // Writes a complete temp file and its manifest, as the assembler would leave them.
    private static TransferManifest PrepareCompleteTransfer(TransferStore store, byte[] content, string expectedSha256, string fileName = "scan.pdf")
    {
        var id = Guid.NewGuid();
        var manifest = new TransferManifest
        {
            TransferId = id,
            FileName = fileName,
            FileSize = content.Length,
            ChunkSize = content.Length,
            ChunkCount = 1,
            Sha256 = expectedSha256,
            Received = [0],
        };
        File.WriteAllBytes(store.PartPath(id), content);
        store.Save(manifest);
        return manifest;
    }

    [Fact]
    public async Task HashMatches_PublishesFileAndRemovesState()
    {
        using var dir = new TempDir();
        var store = new TransferStore(dir.Root);
        var deadLetters = new FakeDeadLetterPublisher();
        var content = "scanned page"u8.ToArray();
        var manifest = PrepareCompleteTransfer(store, content, Sha256Hex(content));

        await new TransferCompleter(store, deadLetters).CompleteAsync(manifest);

        Assert.Equal(content, File.ReadAllBytes(store.OutputPath(manifest.TransferId, "scan.pdf")));
        Assert.False(File.Exists(store.PartPath(manifest.TransferId)));
        Assert.False(File.Exists(store.ManifestPath(manifest.TransferId)));
        Assert.Empty(deadLetters.Published);
    }

    [Fact]
    public async Task HashMismatch_MovesToFailedAndDeadLetters()
    {
        using var dir = new TempDir();
        var store = new TransferStore(dir.Root);
        var deadLetters = new FakeDeadLetterPublisher();
        var content = "scanned page"u8.ToArray();
        var wrongHash = Sha256Hex("something else"u8.ToArray());
        var manifest = PrepareCompleteTransfer(store, content, wrongHash);

        await new TransferCompleter(store, deadLetters).CompleteAsync(manifest);

        Assert.False(File.Exists(store.OutputPath(manifest.TransferId, "scan.pdf")));
        Assert.True(File.Exists(Path.Combine(store.FailedDir, $"{manifest.TransferId}.part")));
        Assert.True(File.Exists(Path.Combine(store.FailedDir, $"{manifest.TransferId}.manifest.json")));

        var dead = Assert.Single(deadLetters.Published);
        Assert.Equal(manifest.TransferId, dead.TransferId);
        Assert.Equal(wrongHash, dead.ExpectedSha256);
        Assert.Equal(Sha256Hex(content), dead.ActualSha256);
    }

    [Fact]
    public async Task OutputAlreadyExists_CleansUpWithoutPublishingAgain()
    {
        // Crash between the move and the commit: the file is published, but the state is still there.
        using var dir = new TempDir();
        var store = new TransferStore(dir.Root);
        var deadLetters = new FakeDeadLetterPublisher();
        var content = "scanned page"u8.ToArray();
        var manifest = PrepareCompleteTransfer(store, content, Sha256Hex(content));
        File.WriteAllText(store.OutputPath(manifest.TransferId, "scan.pdf"), "already published");

        await new TransferCompleter(store, deadLetters).CompleteAsync(manifest);

        Assert.Equal("already published", File.ReadAllText(store.OutputPath(manifest.TransferId, "scan.pdf")));
        Assert.False(File.Exists(store.PartPath(manifest.TransferId)));
        Assert.False(File.Exists(store.ManifestPath(manifest.TransferId)));
        Assert.Empty(deadLetters.Published);
    }

    [Fact]
    public async Task SameFileNameFromTwoTransfers_BothArePublished()
    {
        // Gap 4: before the fix, the second "scan.pdf" was silently skipped.
        using var dir = new TempDir();
        var store = new TransferStore(dir.Root);
        var deadLetters = new FakeDeadLetterPublisher();
        var first = "first scan"u8.ToArray();
        var second = "second scan"u8.ToArray();
        var firstManifest = PrepareCompleteTransfer(store, first, Sha256Hex(first));
        var secondManifest = PrepareCompleteTransfer(store, second, Sha256Hex(second));

        var completer = new TransferCompleter(store, deadLetters);
        await completer.CompleteAsync(firstManifest);
        await completer.CompleteAsync(secondManifest);

        Assert.Equal(first, File.ReadAllBytes(store.OutputPath(firstManifest.TransferId, "scan.pdf")));
        Assert.Equal(second, File.ReadAllBytes(store.OutputPath(secondManifest.TransferId, "scan.pdf")));
        Assert.Empty(deadLetters.Published);
    }
}
