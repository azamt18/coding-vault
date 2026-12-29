namespace ProcessingService.Tests;

// A fresh folder per test, deleted afterwards.
public sealed class TempDir : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "scan-tests-" + Guid.NewGuid());

    public TempDir() => Directory.CreateDirectory(Root);

    public void Dispose()
    {
        if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
    }
}
