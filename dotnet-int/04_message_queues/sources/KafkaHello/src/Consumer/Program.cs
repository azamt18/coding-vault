using Confluent.Kafka;

const string Topic = "scan.results";

var config = new ConsumerConfig
{
    BootstrapServers = "localhost:9092",
    GroupId = "hello-group",
    AutoOffsetReset = AutoOffsetReset.Earliest,
    EnableAutoCommit = false,
};

// plan: build a consumer from `config`, subscribe to `Topic`, and loop until Ctrl+C.
// For each message print key, partition and offset, then commit that offset manually. Close the consumer on exit.
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

using (var consumer = new ConsumerBuilder<string, string>(config).Build())
{
    consumer.Subscribe(Topic);

    while (true)
    {
        try
        {
            var result = consumer.Consume(cts.Token);

            // handle consumed message.
            Console.WriteLine($"key: {result.Key}, partition: {result.Partition}, offset: {result.Offset}");
            consumer.Commit(result);
        }
        catch (OperationCanceledException)
        {
            break;
        }
    }

    consumer.Close();
}


