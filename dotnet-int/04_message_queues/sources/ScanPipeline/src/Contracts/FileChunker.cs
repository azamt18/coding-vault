using System.Security.Cryptography;

namespace Contracts;

public static class FileChunker
{
    // Splits a file into chunk messages. The file must not be empty: zero chunks never complete.
    public static IEnumerable<FileChunkMessage> Split(string path, Guid transferId, int chunkSize)
    {
        var fileName = Path.GetFileName(path);
        var fileSize = new FileInfo(path).Length;
        if (fileSize == 0)
            throw new ArgumentException("Empty files cannot be chunked.", nameof(path));

        string sha256;
        using (var hashStream = File.OpenRead(path))
        {
            sha256 = Convert.ToHexString(SHA256.HashData(hashStream)).ToLowerInvariant();
        }

        var chunkCount = (int)((fileSize + chunkSize - 1) / chunkSize);
        using var stream = File.OpenRead(path);
        var buffer = new byte[chunkSize];

        for (int index = 0; index < chunkCount; index++)
        {
            // The last chunk can be shorter than chunkSize.
            var read = stream.ReadAtLeast(buffer, chunkSize, throwOnEndOfStream: false);
            yield return new FileChunkMessage(transferId, fileName, fileSize, chunkSize, index, chunkCount, sha256, buffer[..read]);
        }
    }
}
