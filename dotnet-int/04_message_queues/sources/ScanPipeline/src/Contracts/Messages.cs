using System.Text.Json;

namespace Contracts;

// One Kafka message = one chunk of one file. Key = TransferId.
public sealed record FileChunkMessage(
    Guid TransferId,
    string FileName,
    long FileSize,
    int ChunkSize,
    int ChunkIndex,
    int ChunkCount,
    string Sha256,
    byte[] Data);

// Published to scan.results.dlq when a transfer fails verification. Key = TransferId.
public sealed record DeadLetterMessage(
    Guid TransferId,
    string FileName,
    string Reason,
    string ExpectedSha256,
    string ActualSha256);

public static class MessageJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}
