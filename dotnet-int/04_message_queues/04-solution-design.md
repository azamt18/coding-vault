# Scan pipeline: solution design (Kafka)

Approved design for the required task. Diagrams are Mermaid, so they render on GitHub and in most Markdown viewers.

Sections run from simplest to the main task: 1 is the hello-world milestone as built, 2 is the required scan pipeline design.

## 1. Hello-world milestone (as built, sources/KafkaHello)

**Plan:** topic `scan.results` with 3 partitions, consumer group `hello-group` starting at `earliest`, manual offset commits, and two console projects (`Producer`, `Consumer`). This is a single produce-then-consume round trip, before the chunked pipeline.

**Built:** the same as the plan, plus the following:
- Kafka UI on `:8080`, and a second `DOCKER` listener (`kafka:29092`) so containers can reach the broker.
- Producer messages have values `val-0` to `val-4`, and the producer calls `Flush` at the end.
- The consumer breaks out of its loop on Ctrl+C and closes cleanly.
- The topic was created by hand with `kafka-topics.sh`, so its partition count is set explicitly.


### Component diagram

```mermaid
flowchart LR
    subgraph Host["Host (macOS)"]
        P["Producer<br/>Program.cs (top-level)"]
        C["Consumer<br/>Program.cs (top-level)"]
        CTRL[/"Ctrl+C<br/>Console.CancelKeyPress"/]
    end

    subgraph Rancher["Rancher Desktop (docker compose)"]
        K["kafka<br/>apache/kafka:3.9.0<br/>PLAINTEXT :9092 / DOCKER :29092"]
        T[("scan.results<br/>3 partitions, RF 1")]
        UI["kafka-ui<br/>:8080"]
        K --- T
        UI -- "kafka:29092" --> K
    end

    P -- "localhost:9092, ProduceAsync" --> K
    C -- "localhost:9092, Subscribe / Consume / Commit" --> K
    CTRL -- "cts.Cancel()" --> C
```

### Class and API usage

Both projects are top-level programs with no custom classes. The model is the Confluent.Kafka API surface they use.

```mermaid
classDiagram
    class ProducerConfig {
        +string BootstrapServers
    }
    class ConsumerConfig {
        +string BootstrapServers
        +string GroupId
        +AutoOffsetReset AutoOffsetReset
        +bool EnableAutoCommit
    }
    class ProducerBuilder~K,V~ {
        +Build() IProducer
    }
    class ConsumerBuilder~K,V~ {
        +Build() IConsumer
    }
    class IProducer~K,V~ {
        +ProduceAsync(topic, message) DeliveryResult
        +Flush(timeout) int
    }
    class IConsumer~K,V~ {
        +Subscribe(topic)
        +Consume(token) ConsumeResult
        +Commit(result)
        +Close()
    }
    class DeliveryResult {
        +Key
        +Partition
        +Offset
    }
    class ConsumeResult {
        +Key
        +Partition
        +Offset
    }
    ProducerBuilder ..> ProducerConfig : uses
    ConsumerBuilder ..> ConsumerConfig : uses
    ProducerBuilder ..> IProducer : creates
    ConsumerBuilder ..> IConsumer : creates
    IProducer ..> DeliveryResult : returns
    IConsumer ..> ConsumeResult : returns
```

### Sequence: producer run

```mermaid
sequenceDiagram
    autonumber
    participant P as Producer
    participant K as Kafka (scan.results)

    loop i = 0..4
        P->>K: ProduceAsync(Key = key-i, Value = val-i)
        K-->>P: DeliveryResult (partition, offset)
        P->>P: print key, partition, offset
    end
    P->>P: Flush(10 s), exit
```

### Sequence: consumer run

```mermaid
sequenceDiagram
    autonumber
    participant C as Consumer (hello-group)
    participant K as Kafka (scan.results)
    participant O as Ctrl+C

    C->>K: Subscribe(scan.results)
    loop while (true)
        C->>K: Consume(cts.Token)
        K-->>C: ConsumeResult (key, partition, offset)
        C->>C: print key, partition, offset
        C->>K: Commit(result)
    end
    O-->>C: CancelKeyPress -> cts.Cancel()
    Note over C,K: Consume throws OperationCanceledException.<br/>The catch breaks out of the loop and the consumer is closed.
```

### Differences from the plan and known issues

- **Consumer exit on Ctrl+C: partly fixed.** The first Ctrl+C breaks the loop and closes the consumer. A second Ctrl+C during shutdown throws `ObjectDisposedException`, because the handler calls `cts.Cancel()` after `cts` was disposed. Open until the handler is fixed.
- **Producer's `Flush` is redundant.** `ProduceAsync` already waits for each delivery report. `Flush` only matters for fire-and-forget `Produce`.
- **Key-based ordering only.** Messages with the same key go to the same partition, but nothing sets a processing order across partitions. The pipeline design needs this in mind.

## 2. Main task: scan pipeline

### Approved decisions

1. **Broker:** Kafka, one topic `scan.results`, run locally from the official image (Rancher Desktop).
2. **Producer / consumer:** Data capture services produce; the Processing service consumes in one consumer group.
3. **Message:** one chunk per message, keyed by `TransferId` (so all chunks of a file land in the same partition, in order).
4. **Chunk size:** 512 KiB per chunk. The message is JSON, so `Data` is base64 (about 700 KB for a full chunk). That fits under both limits: the broker's `message.max.bytes` (1,048,588 bytes) and librdkafka's client default (1,000,000 bytes). A 1 MiB chunk would be about 1.4 MB in base64 and fail on both.
5. **Integrity:** every chunk carries the SHA-256 of the whole file. The file is verified before it is published under its final name.
6. **Reassembly:** each chunk is written at `ChunkIndex * ChunkSize` in a temp file, so chunks may arrive in any order.
7. **Delivery:** offsets are committed only after the write succeeds. A crash means reprocessing, so duplicate chunks are ignored.
8. **Completion:** checked after every chunk, inside the consume loop. When `Received.Count == ChunkCount`, verify the SHA-256 and move the file to the output folder. The loop does not wait for a further message to trigger this.
9. **Restart state (approved):** keep a manifest next to each temp file that lists the received chunk indexes. Update it after each chunk write and before the offset commit. On startup, load every manifest, and verify and move any transfer that is already complete, since no new chunk will arrive to trigger it. The move is idempotent: if the output file already exists, skip it.
10. **Failure (approved):** a hash mismatch moves the temp file and its manifest to `failed/`, logs the error, and publishes a dead-letter message to topic `scan.results.dlq`, keyed by TransferId. Nothing is written to the output folder.

### Message schema (`FileChunkMessage`)

One JSON object per Kafka message, serialized with System.Text.Json. The key is `TransferId`.

| Field | Type | Purpose |
|---|---|---|
| `TransferId` | string (GUID) | Kafka key. Groups all chunks of one file into one partition. |
| `FileName` | string | Name of the output file. |
| `FileSize` | long | Total bytes. The last chunk may be shorter, and the temp file length is checked against this. |
| `ChunkSize` | int | Bytes per chunk (512 KiB). Needed for the offset `ChunkIndex * ChunkSize`. |
| `ChunkIndex` | int | 0-based position of this chunk. |
| `ChunkCount` | int | Total chunks. Completion is `Received.Count == ChunkCount`. |
| `Sha256` | string (hex) | SHA-256 of the whole file. |
| `Data` | byte[] | Chunk bytes, at most `ChunkSize`. Base64 in the JSON. |

### Component diagram

```mermaid
flowchart LR
    subgraph Capture["Data capture services (N instances)"]
        IN[/"input folder<br/>*.pdf"/]
        CAP["DataCaptureService<br/>split + hash + produce"]
        SENT[/"sent/ folder"/]
        IN --> CAP --> SENT
    end

    subgraph Broker["Kafka (KRaft, single node)"]
        TOPIC[("topic: scan.results<br/>key = TransferId")]
    end

    subgraph Processing["Processing service (1 instance)"]
        CONS["Consumer group<br/>ProcessingService"]
        ASM["ChunkAssembler<br/>place chunk, track Received"]
        TMP[/"temp file per transfer"/]
        OUT[/"output folder<br/>verified files"/]
        CONS --> ASM --> TMP
        TMP -- "all chunks + hash OK" --> OUT
    end

    CAP -- "produce chunks" --> TOPIC
    TOPIC -- "consume chunks" --> CONS
```

### Sequence diagram: one file, with a redelivered chunk

```mermaid
sequenceDiagram
    autonumber
    participant Cap as DataCaptureService
    participant K as Kafka topic scan.results
    participant P as ProcessingService
    participant FS as Disk (temp / output)

    Cap->>Cap: compute SHA-256 of whole file
    loop each 1 MiB chunk (index 0..N-1)
        Cap->>K: produce FileChunkMessage (key = TransferId)
    end

    loop consume chunks
        K-->>P: chunk (index i)
        P->>FS: write bytes at offset i * ChunkSize
        alt chunk index already in Received
            P->>P: ignore duplicate
        else new chunk
            P->>P: add i to Received
            P->>FS: update manifest (Received)
        end
        P->>K: commit offset (after write and manifest update)
        alt Received.Count == ChunkCount
            P->>FS: SHA-256 of temp file == Sha256?
            alt hash matches
                P->>FS: move temp file to output folder, delete manifest
            else hash mismatch
                P->>FS: move temp file and manifest to failed/, log error
                P->>K: publish dead letter to scan.results.dlq
            end
        end
    end

    Note over P,K: crash before commit = chunk is redelivered, the write is repeated and the duplicate is ignored
    Note over P,FS: restart = load manifests, finish any complete transfer, resume from committed offset
```

### Open items (to decide when writing code)

- Retrying a dead-lettered transfer: not in this milestone.
- Whether the processing service runs with more than one consumer later (not needed for the required task).
