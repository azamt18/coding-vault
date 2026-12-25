namespace ProcessingService;

// Only one processing instance may use a work folder. Transfer state lives on local disk, so a
// second instance would take over partitions without their manifests and leave transfers stuck.
// The OS releases the lock when the process exits, including after a crash.
public static class SingleInstanceLock
{
    public static FileStream Acquire(string workDir)
    {
        Directory.CreateDirectory(workDir);
        var path = Path.Combine(workDir, "processing.lock");
        try
        {
            return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            throw new InvalidOperationException($"Another ProcessingService already uses {workDir}. Only one instance is supported.");
        }
    }
}
