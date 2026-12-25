using Confluent.Kafka;
using Contracts;

const string Topic = "scan.results";
const int ChunkSize = 512 * 1024;

// Replay: `dotnet run -- replay <file>` moves a captured file from sent/ back to input/.
// The next capture run then sends it again as a new transfer.
if (args.Length == 2 && args[0] == "replay")
{
    var name = Path.GetFileName(args[1]);
    File.Move(Path.Combine("sent", name), Path.Combine("input", name), overwrite: false);
    Console.WriteLine($"{name} moved back to input/. Run the capture again.");
    return;
}

// Usage: capture [inputDir] [sentDir] [--keep-source]
// --keep-source leaves each file where it is (use it for samples/input, so the repo copies stay).
var positional = args.Where(a => !a.StartsWith("--")).ToArray();
var keepSource = args.Contains("--keep-source");
var inputDir = positional.Length > 0 ? positional[0] : "input";
var sentDir = positional.Length > 1 ? positional[1] : "sent";
// inputDir can be a folder (all files in it) or a single file (only that file).
if (!File.Exists(inputDir)) Directory.CreateDirectory(inputDir);
Directory.CreateDirectory(sentDir);
var files = File.Exists(inputDir) ? new List<string> { inputDir } : Directory.EnumerateFiles(inputDir).ToList();
if (files.Count == 0)
{
    Console.WriteLine($"no files found in {Path.GetFullPath(inputDir)}.");
    Console.WriteLine("Give a file or folder, for example: -- samples/input --keep-source");
    return;
}

var config = new ProducerConfig { BootstrapServers = "localhost:9092", Acks = Acks.All, EnableIdempotence = true };
using var producer = new ProducerBuilder<string, string>(config).Build();

foreach (var path in files)
{
    var fileName = Path.GetFileName(path);
    if (new FileInfo(path).Length == 0)
    {
        // Zero chunks would never complete on the processing side.
        Console.WriteLine($"{fileName}: empty, skipped");
        continue;
    }

    var transferId = Guid.NewGuid();
    foreach (var message in FileChunker.Split(path, transferId, ChunkSize))
    {
        var json = System.Text.Json.JsonSerializer.Serialize(message, MessageJson.Options);
        var delivery = await producer.ProduceAsync(Topic, new Message<string, string> { Key = transferId.ToString(), Value = json });
        Console.WriteLine($"{fileName}: chunk {message.ChunkIndex + 1}/{message.ChunkCount} -> partition {delivery.Partition}, offset {delivery.Offset}");
    }

    if (!keepSource)
    {
        File.Move(path, Path.Combine(sentDir, fileName));
    }
}
