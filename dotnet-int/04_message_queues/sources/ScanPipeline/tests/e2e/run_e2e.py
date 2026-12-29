#!/usr/bin/env python3
"""End-to-end checks for ScanPipeline.

Needs Kafka from ../../../KafkaHello running (`docker compose start`) and the services built
(`dotnet build` in ScanPipeline). Each run works in a temp folder, so nothing is written to the repo.

Usage:
  python3 tests/e2e/run_e2e.py happy       capture 3 files, check they are published
  python3 tests/e2e/run_e2e.py mismatch    send a corrupted transfer, check failed/ and the dead-letter topic

Set KAFKA_CONTAINER to change the broker container name (default kafkahello-kafka-1).
Set KEEP_TEMP=1 to keep the temp folder after the run.
"""
import base64
import hashlib
import json
import os
import pty
import select
import shutil
import subprocess
import sys
import tempfile
import time
import uuid
from pathlib import Path

PROJECT = Path(__file__).resolve().parents[2]  # ScanPipeline
PROCESSING_DLL = PROJECT / "src/ProcessingService/bin/Debug/net10.0/ProcessingService.dll"
CAPTURE_DLL = PROJECT / "src/DataCaptureService/bin/Debug/net10.0/DataCaptureService.dll"
KAFKA = os.environ.get("KAFKA_CONTAINER", "kafkahello-kafka-1")
CHUNK = 512 * 1024

# Docker Desktop is not allowed here; Rancher Desktop exposes its socket under ~/.rd.
RANCHER_SOCK = Path.home() / ".rd/docker.sock"
if RANCHER_SOCK.exists():
    os.environ["PATH"] = f"{Path.home() / '.rd/bin'}:{os.environ['PATH']}"
    os.environ["DOCKER_HOST"] = f"unix://{RANCHER_SOCK}"


def drain(fd, seconds, sink):
    end = time.time() + seconds
    while time.time() < end:
        ready, _, _ = select.select([fd], [], [], 0.2)
        if ready:
            try:
                sink.append(os.read(fd, 65536))
            except OSError:
                return


def start_processing(workdir):
    # A pseudo-terminal makes Ctrl+C a real terminal interrupt.
    pid, fd = pty.fork()
    if pid == 0:
        os.chdir(workdir)
        os.execvp("dotnet", ["dotnet", str(PROCESSING_DLL), "work"])
    return pid, fd


def stop_processing(pid, fd, out):
    os.write(fd, b"\x03")
    drain(fd, 6, out)
    done, status = os.waitpid(pid, os.WNOHANG)
    if done == 0:
        os.kill(pid, 9)
        os.waitpid(pid, 0)
        return None
    return os.waitstatus_to_exitcode(status)


def kafka_exec(args, stdin=None, timeout=120):
    cmd = ["docker", "exec"] + (["-i"] if stdin else []) + [KAFKA] + args
    return subprocess.run(cmd, stdin=stdin, capture_output=True, text=True, timeout=timeout)


def sha256_of(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


def report(checks):
    for name, ok in checks:
        print(("PASS " if ok else "FAIL ") + name)
    return all(ok for _, ok in checks)


def happy(root):
    original = os.urandom(1310720)  # 1.25 MiB: 3 chunks, the last one short
    (root / "input").mkdir()
    (root / "input/scan-a.pdf").write_bytes(original)
    (root / "input/note.txt").write_bytes(b"hello from e2e\n" * 6)
    (root / "input/empty.pdf").write_bytes(b"")

    pid, fd = start_processing(root)
    out = []
    drain(fd, 8, out)  # startup and subscribe
    capture = subprocess.run(["dotnet", str(CAPTURE_DLL)], cwd=root, capture_output=True, text=True, timeout=180)
    drain(fd, 12, out)  # let the processing service consume
    exit_code = stop_processing(pid, fd, out)

    published = list((root / "work/output").iterdir())

    def published_hash(suffix):
        match = [p for p in published if p.name.endswith(suffix)]
        return sha256_of(match[0]) if match else None

    return report([
        ("capture exit 0", capture.returncode == 0),
        ("processing exit 0 on Ctrl+C", exit_code == 0),
        ("two files published", len(published) == 2),
        ("scan-a.pdf hash matches", published_hash("_scan-a.pdf") == hashlib.sha256(original).hexdigest()),
        ("note.txt hash matches", published_hash("_note.txt") == sha256_of(root / "sent/note.txt")),
        ("work/temp and work/failed empty", not any((root / "work/temp").iterdir()) and not any((root / "work/failed").iterdir())),
        ("empty file skipped and left in input/", (root / "input/empty.pdf").exists()),
    ])


def mismatch(root):
    original = os.urandom(600 * 1024)  # 2 chunks: 512 KiB + 88 KiB
    expected = hashlib.sha256(original).hexdigest()
    transfer = str(uuid.uuid4())
    count = (len(original) + CHUNK - 1) // CHUNK

    lines = []
    for index in range(count):
        data = bytearray(original[index * CHUNK:(index + 1) * CHUNK])
        if index == 1:
            data[0] ^= 0xFF  # corrupt one byte, so the assembled file cannot match the hash
        message = {"transferId": transfer, "fileName": "tampered.pdf", "fileSize": len(original),
                   "chunkSize": CHUNK, "chunkIndex": index, "chunkCount": count,
                   "sha256": expected, "data": base64.b64encode(bytes(data)).decode()}
        lines.append(f"{transfer}:{json.dumps(message)}")
    messages_file = root / "bad-messages.txt"
    messages_file.write_text("\n".join(lines) + "\n")

    pid, fd = start_processing(root)
    out = []
    drain(fd, 8, out)
    with open(messages_file) as f:
        produced = kafka_exec(["/opt/kafka/bin/kafka-console-producer.sh", "--bootstrap-server", "localhost:9092",
                               "--topic", "scan.results", "--property", "parse.key=true",
                               "--property", "key.separator=:"], stdin=f)
    drain(fd, 12, out)
    exit_code = stop_processing(pid, fd, out)

    dlq = kafka_exec(["/opt/kafka/bin/kafka-console-consumer.sh", "--bootstrap-server", "localhost:9092",
                      "--topic", "scan.results.dlq", "--from-beginning", "--timeout-ms", "15000",
                      "--property", "print.key=true"], timeout=180)
    dead = next((json.loads(line.split("\t", 1)[1]) for line in dlq.stdout.splitlines()
                 if line.startswith(transfer + "\t")), None)

    failed_dir = root / "work/failed"
    return report([
        ("produce exit 0", produced.returncode == 0),
        ("processing exit 0 on Ctrl+C", exit_code == 0),
        ("nothing published", not any((root / "work/output").iterdir())),
        ("failed/ has .part and manifest", (failed_dir / f"{transfer}.part").exists()
         and (failed_dir / f"{transfer}.manifest.json").exists()),
        ("dead-letter message with reason and expected hash",
         dead is not None and dead["reason"] == "sha256 mismatch" and dead["expectedSha256"] == expected),
        ("dead-letter actual hash matches failed/.part",
         dead is not None and dead["actualSha256"] == sha256_of(failed_dir / f"{transfer}.part")),
    ])


def main():
    scenarios = {"happy": happy, "mismatch": mismatch}
    if len(sys.argv) != 2 or sys.argv[1] not in scenarios or not (PROCESSING_DLL.exists() and CAPTURE_DLL.exists()):
        print(__doc__)
        print("Build first: dotnet build (in ScanPipeline)")
        return 2

    root = Path(tempfile.mkdtemp(prefix=f"e2e-{sys.argv[1]}-"))
    passed = scenarios[sys.argv[1]](root)
    if passed and not os.environ.get("KEEP_TEMP"):
        shutil.rmtree(root)
    else:
        print(f"temp folder kept: {root}")
    print("RESULT:", "pass" if passed else "fail")
    return 0 if passed else 1


if __name__ == "__main__":
    sys.exit(main())
