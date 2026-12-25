using Confluent.Kafka;

const string Topic = "scan.results";

var config = new ProducerConfig
{
    BootstrapServers = "localhost:9092",
};

// plan: build a producer from `config`, then send 5 messages to `Topic`.
// Use keys "key-0" .. "key-4" so they spread over the 3 partitions, and print
// each delivery result (key, partition, offset). Flush before the program exits.
using (var producer = new ProducerBuilder<string, string>(config).Build())
{
    for (int i = 0; i < 5; i++)
    {
        var result = await producer.ProduceAsync(Topic, new Message<string, string> { Key = $"key-{i}", Value = $"val-{i}"});
        Console.WriteLine($"key: {result.Key}, partition: {result.Partition}, offset: {result.Offset}");
    }
    
    // flush after ProduceAsync makes no sense as ProduceAsync already waits for each delivery.
    // flush is useful in fire-and-forget
    var remaining = producer.Flush(TimeSpan.FromSeconds(10));
    if (remaining > 0)
        Console.WriteLine($"{remaining} messages were not flushed before timeout.");
}
