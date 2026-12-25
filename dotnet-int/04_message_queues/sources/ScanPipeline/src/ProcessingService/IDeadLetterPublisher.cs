using System.Text.Json;
using Confluent.Kafka;
using Contracts;

namespace ProcessingService;

public interface IDeadLetterPublisher
{
    Task PublishAsync(DeadLetterMessage message);
}

// Publishes to scan.results.dlq, keyed by TransferId.
public sealed class KafkaDeadLetterPublisher(IProducer<string, string> producer) : IDeadLetterPublisher
{
    public async Task PublishAsync(DeadLetterMessage message)
    {
        await producer.ProduceAsync("scan.results.dlq", new Message<string, string>
        {
            Key = message.TransferId.ToString(),
            Value = JsonSerializer.Serialize(message, MessageJson.Options),
        });
    }
}
