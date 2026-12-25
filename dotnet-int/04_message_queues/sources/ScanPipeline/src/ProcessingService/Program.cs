using Confluent.Kafka;
using Contracts;
using ProcessingService;

const string Topic = "scan.results";

var workDir = args.Length > 0 ? args[0] : "work";

// Single instance (gap 3): the lock is held until this process exits.
FileStream instanceLock;
try
{
    instanceLock = SingleInstanceLock.Acquire(workDir);
}
catch (InvalidOperationException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

using (instanceLock)
{
    var store = new TransferStore(workDir);
    var assembler = new ChunkAssembler(store);

    var producerConfig = new ProducerConfig { BootstrapServers = "localhost:9092", Acks = Acks.All, EnableIdempotence = true };
    using var deadLetterProducer = new ProducerBuilder<string, string>(producerConfig).Build();
    var completer = new TransferCompleter(store, new KafkaDeadLetterPublisher(deadLetterProducer));

    // Stale cleanup: partial transfers whose capture stopped are removed after STALE_AFTER_HOURS (default 24).
    var staleHours = double.TryParse(Environment.GetEnvironmentVariable("STALE_AFTER_HOURS"), out var configured) ? configured : 24;
    store.DeleteStale(TimeSpan.FromHours(staleHours), Console.WriteLine);

    // Restart recovery: a transfer that was complete before a crash gets no new chunk to trigger it.
    foreach (var manifest in store.LoadAll().Where(m => m.Received.Count == m.ChunkCount))
    {
        await completer.CompleteAsync(manifest);
    }

    var consumerConfig = new ConsumerConfig
    {
        BootstrapServers = "localhost:9092",
        GroupId = "scan-processing",
        AutoOffsetReset = AutoOffsetReset.Earliest,
        EnableAutoCommit = false,
    };

    var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = true;
        cts.Cancel();
    };

    using var consumer = new ConsumerBuilder<string, string>(consumerConfig).Build();
    consumer.Subscribe(Topic);

    try
    {
        while (true)
        {
            var result = consumer.Consume(cts.Token);
            var message = System.Text.Json.JsonSerializer.Deserialize<FileChunkMessage>(result.Message.Value, MessageJson.Options)!;

            if (store.IsFinished(message))
            {
                consumer.Commit(result);
                continue;
            }

            var manifest = assembler.Apply(message);
            if (manifest.Received.Count == manifest.ChunkCount)
            {
                await completer.CompleteAsync(manifest);
            }

            consumer.Commit(result);
        }
    }
    catch (OperationCanceledException)
    {
        // Ctrl+C: stop consuming.
    }
    finally
    {
        consumer.Close();
    }
}

return 0;
