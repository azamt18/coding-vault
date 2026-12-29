using ProcessingService;
using Xunit;

namespace ProcessingService.Tests;

public class SingleInstanceLockTests
{
    [Fact]
    public void SecondAcquire_WhileFirstHeld_Throws()
    {
        using var dir = new TempDir();
        using var first = SingleInstanceLock.Acquire(dir.Root);

        Assert.Throws<InvalidOperationException>(() => SingleInstanceLock.Acquire(dir.Root));
    }

    [Fact]
    public void Acquire_AfterRelease_Succeeds()
    {
        using var dir = new TempDir();
        SingleInstanceLock.Acquire(dir.Root).Dispose();

        using var again = SingleInstanceLock.Acquire(dir.Root);

        Assert.NotNull(again);
    }
}
