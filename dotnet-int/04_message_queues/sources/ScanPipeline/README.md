# ScanPipeline

Scan pipeline from the 04_message_queues hometask. Data capture splits each file into chunks and sends them through Kafka. The processing service reassembles the file, verifies its SHA-256 hash, and publishes it. Failed files go to a dead-letter topic. The full design discussion is in `../04-solution-design.md`.

## Solution design

### Approved decisions

1. **Broker:** Kafka, topic `scan.results`, run locally from the official image (Rancher Desktop, see `../KafkaHello`).
2. **Producer / consumer:** data capture services produce; the processing service consumes in one consumer group (`scan-processing`).
3. **Message:** one chunk per message, JSON, keyed by `TransferId`. All chunks of a file land in one partition, in order.
4. **Chunk size:** 512 KiB per chunk. The JSON `Data` field is base64, so a full chunk is about 700 KB. That fits under the broker's `message.max.bytes` (1,048,588 bytes) and the client default (1,000,000 bytes). A 1 MiB chunk would be about 1.4 MB and fail.
5. **Integrity:** every chunk carries the SHA-256 of the whole file. The file is verified before it is published.
6. **Reassembly:** each chunk is written at `ChunkIndex * ChunkSize` in a temp file that is pre-sized to `FileSize`, so chunks may arrive in any order.
7. **Delivery:** offsets are committed only after the write and the manifest update succeed. A crash means reprocessing, so duplicate chunks are ignored.
8. **Completion:** checked after every chunk, inside the consume loop. When `Received.Count == ChunkCount`, the hash is verified and the file is published.
9. **Restart state:** a manifest per transfer lists the received chunk indexes. It is saved before each offset commit and loaded on startup. A transfer that was complete before a crash is finished at startup.
10. **Failure:** a hash mismatch moves the temp file and manifest to `work/failed/`, logs the error, and publishes a dead-letter message to `scan.results.dlq`, keyed by `TransferId`. Nothing is written to `work/output/`.

### Message schema

One JSON object per Kafka message (`Contracts.FileChunkMessage`):

| Field | Type | Purpose |
|---|---|---|
| `TransferId` | GUID | Kafka key. Groups the chunks of one file. |
| `FileName` | string | Output file name. Only the name is kept (no path). |
| `FileSize` | long | Total bytes. The last chunk may be shorter. |
| `ChunkSize` | int | Bytes per chunk. Needed for the offset. |
| `ChunkIndex` | int | 0-based position. |
| `ChunkCount` | int | Total chunks. |
| `Sha256` | string (hex) | SHA-256 of the whole file. |
| `Data` | byte[] | Chunk bytes. Base64 in the JSON. |

Dead-letter message (`Contracts.DeadLetterMessage`): `TransferId`, `FileName`, `Reason`, `ExpectedSha256`, `ActualSha256`.

### Components

```mermaid
flowchart LR
    subgraph Capture["DataCaptureService"]
        IN[/"input/*.pdf"/]
        SPLIT["FileChunker.Split<br/>hash + 512 KiB chunks"]
        SENT[/"sent/"/]
        IN --> SPLIT --> SENT
    end

    subgraph Broker["Kafka"]
        TOPIC[("scan.results<br/>key = TransferId")]
        DLQ[("scan.results.dlq")]
    end

    subgraph Processing["ProcessingService"]
        LOOP["consume loop<br/>(scan-processing group)"]
        ASM["ChunkAssembler<br/>write chunk, save manifest"]
        DONE["TransferCompleter<br/>verify hash"]
        TEMP[/"work/temp<br/>.part + .manifest.json"/]
        OUT[/"work/output/"/]
        FAIL[/"work/failed/"/]
        LOOP --> ASM --> TEMP
        LOOP -- "all chunks received" --> DONE
        DONE -- "hash OK" --> OUT
        DONE -- "hash mismatch" --> FAIL
    end

    SPLIT -- "produce chunks" --> TOPIC
    TOPIC -- "consume" --> LOOP
    DONE -- "dead letter" --> DLQ
```

### Sequence: one file, with a redelivered chunk

```mermaid
sequenceDiagram
    autonumber
    participant Cap as DataCaptureService
    participant K as Kafka scan.results
    participant P as ProcessingService
    participant FS as work/ folder

    Cap->>K: produce each chunk (key = TransferId)
    loop consume chunks
        K-->>P: chunk (index i)
        P->>FS: write bytes at i * ChunkSize
        alt index already in Received
            P->>P: ignore duplicate
        else new
            P->>FS: add i to Received, save manifest
        end
        P->>K: commit offset
        alt Received.Count == ChunkCount
            P->>FS: SHA-256 of .part == Sha256?
            alt hash matches
                P->>FS: move to output/, delete manifest
            else mismatch
                P->>FS: move to failed/, log error
                P->>K: dead letter to scan.results.dlq
            end
        end
    end
```

A crash before the commit redelivers the chunk. The write is repeated at the same offset, and the duplicate is ignored. A late duplicate for a finished transfer is skipped (`TransferStore.IsFinished`), so it cannot start a new partial file.

## Layout

```
src/
  Contracts/             FileChunkMessage, DeadLetterMessage, FileChunker (shared)
  DataCaptureService/    input/ -> chunks -> Kafka -> sent/
  ProcessingService/     Kafka -> work/ -> output/ or failed/ + DLQ
tests/
  ProcessingService.Tests/
```

## Prerequisites

- Kafka running from `../KafkaHello` (`docker compose start`).
- Topics `scan.results` (3 partitions, created in the hello-world step) and `scan.results.dlq`:

```bash
docker exec kafkahello-kafka-1 /opt/kafka/bin/kafka-topics.sh --bootstrap-server localhost:9092 \
  --create --if-not-exists --topic scan.results.dlq --partitions 3 --replication-factor 1
```

## Run

```bash
# 1. Put files into input/ (any file type), then start the processing service
dotnet run --project src/ProcessingService        # writes to work/
# 2. In another terminal, capture the files
dotnet run --project src/DataCaptureService       # reads input/, moves files to sent/

# Capture from the repo samples instead (files stay in samples/input/)
dotnet run --project src/DataCaptureService -- samples/input/scan-a.pdf --keep-source
dotnet run --project src/DataCaptureService -- samples/input --keep-source    # whole folder
```

Results: verified files appear in `work/output/` as `<TransferId>_<FileName>`. Hash mismatches go to `work/failed/` and to `scan.results.dlq`.

Run only one `ProcessingService` per `work/` folder. A second one exits with an error.

Stale partial transfers are removed on startup. Set `STALE_AFTER_HOURS` to change the 24-hour default.

Replay a captured file (for example after a dead-letter): `dotnet run --project src/DataCaptureService -- replay scan.pdf`

## Manual test with sample files

`samples/input/` holds three files. Test them one at a time:

| File | What to expect |
|---|---|
| `scan-a.pdf` (1.25 MiB, random bytes) | 3 chunks. Published to `work/output/<TransferId>_scan-a.pdf`, same bytes. |
| `note.txt` (90 bytes) | 1 chunk. Published to `work/output/<TransferId>_note.txt`. |
| `empty.pdf` (0 bytes) | Skipped by capture. Stays in `input/`. |

For each file:
1. Start `ProcessingService` in one terminal (`dotnet run --project src/ProcessingService`).
2. In another terminal, capture one sample straight from `samples/input/`. The sample stays where it is:
   ```bash
   dotnet run --project src/DataCaptureService -- samples/input/scan-a.pdf --keep-source
   ```
   Give a folder instead (`samples/input`) to capture all three.
3. Check `work/output/` and compare the hash with the original (`shasum -a 256`).
4. Press Ctrl+C in the processing terminal and clear `work/` before the next file.

The hash-mismatch case is not a sample file. Run `python3 tests/e2e/run_e2e.py mismatch` for it.

## Tests

```bash
dotnet test
```

Covers the chunker (sizes, exact multiples, hash on every chunk, empty file), the transfer store (pre-allocation, path sanitizing, manifest round trip, finished check), and the completer (publish, mismatch to `failed/` plus dead letter, idempotent cleanup). The `ChunkAssembler` tests cover reverse-order reassembly, duplicates, and restart.

## Known gaps

| # | Gap | Severity | Why it matters |
|---|---|---|---|
| 1 | No retry for dead-lettered transfers. | Low | Evidence is kept in `work/failed/` and in the DLQ, but nothing replays it. |
| 2 | A partial capture leaves a dead transfer in `work/temp/`. | Medium | Nothing alerts, the folder grows, and a rerun gets a new `TransferId`, so the partial is never cleaned up. |
| 3 | Only one processing instance is supported. Enforced by a lock file in `work/`. | Accepted | Kafka rebalances partitions to other instances, which have no local manifest or `.part` file, so in-progress transfers would stay incomplete forever. Two instances on different machines are not blocked by the lock. |
| 4 | Same-name output is silently skipped. | High | `IsFinished` and the completer treat any existing `output/<FileName>` as done, so a different file with the same name is dropped with no error. |

Gaps 1, 2 and 4 are fixed (see TODO below). Gap 3 is accepted for now: a single instance per `work/` folder.

## TODO

Each item is a small task. The fix is the suggested direction, not a final design.

- [x] **Gap 1: replay tool.** Done. `dotnet run --project src/DataCaptureService -- replay <file>` moves a file from `sent/` back to `input/`. The next capture run sends it as a new transfer. Do not repair the bytes in `failed/`, since the bad chunks came from the producer.
- [x] **Gap 2: stale transfer cleanup.** Done. On startup, `ProcessingService` deletes `work/temp/` transfers whose manifest has not changed for `STALE_AFTER_HOURS` (default 24) and logs each one. A rerun of capture still gets a new `TransferId`. A stable ID per file is a possible later change.
- [x] **Gap 3: single instance.** Decided: one instance per `work/` folder. `ProcessingService` takes an exclusive lock on `work/processing.lock` at startup and exits with an error if another instance holds it. The lock is released automatically when a process exits. Shared storage (a database row plus a shared volume) remains the option if we ever need several instances. That is a later change.
- [x] **Gap 4: unique output names.** Done. Verified files are written to `work/output/<TransferId>_<FileName>`, so two files with the same name both survive. The "already published" check uses the same name.
