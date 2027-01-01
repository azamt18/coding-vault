"""one-click launcher for the parallelmuhit kb.

starts one local server on 127.0.0.1 that serves the graph explorer, the graph data and the
question box (/api/ask), then opens the browser. stop it with ctrl-c or by closing the window.

run from source:   python3 launcher.py
packaged:          build/dist/parallelmuhit-kb(.exe)   (see build.py)

data and ui are looked up in this order:
  1. a `data/` and `ui/` folder next to the program (lets you swap the graph without rebuilding)
  2. the copies bundled into the packaged program (`data/`, `ui_dist/`)
  3. the project's own `extract/` and `ui/dist/` when run from source
"""

import json
import mimetypes
import socket
import sys
import threading
import urllib.parse
import webbrowser
from http.server import ThreadingHTTPServer
from pathlib import Path

import ask
import retrieve
import serve

DEFAULT_PORT = 8787
GRAPH_NAME = "graph_grouped.json"


def bundle_dir() -> Path:
    if getattr(sys, "frozen", False):
        return Path(getattr(sys, "_MEIPASS"))
    return Path(__file__).resolve().parent


def exe_dir() -> Path:
    if getattr(sys, "frozen", False):
        return Path(sys.executable).resolve().parent
    return Path(__file__).resolve().parent


def find_paths() -> tuple[Path, Path]:
    """-> (data dir with graph_grouped.json and sonnet/, ui dir with index.html)."""
    here = exe_dir()
    bundled = bundle_dir()
    data_candidates = [here / "data", bundled / "data", bundled / "extract"]
    ui_candidates = [here / "ui", bundled / "ui_dist", bundled / "ui" / "dist"]
    data = next((p for p in data_candidates if (p / GRAPH_NAME).is_file()), None)
    ui = next((p for p in ui_candidates if (p / "index.html").is_file()), None)
    if data is None:
        raise SystemExit(f"no {GRAPH_NAME} found. put a data/ folder next to the program.")
    if ui is None:
        raise SystemExit("no ui found. put a ui/ folder next to the program.")
    return data, ui


def pick_port(preferred: int) -> int:
    for port in range(preferred, preferred + 20):
        with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as s:
            try:
                s.bind(("127.0.0.1", port))
                return port
            except OSError:
                continue
    raise SystemExit(f"ports {preferred}-{preferred + 19} are busy. close the other program and try again.")


def make_app_handler(service: serve.Service, ui_dir: Path, data_dir: Path):
    api = serve.make_handler(service)
    ui_root = ui_dir.resolve()
    data_root = data_dir.resolve()

    class AppHandler(api):
        def do_GET(self):
            path = urllib.parse.urlparse(self.path).path
            if path == "/api/health":
                return super().do_GET()
            if path == "/graph_grouped.json":
                return self._file(data_root / GRAPH_NAME)
            rel = "index.html" if path in ("", "/") else path.lstrip("/")
            target = (ui_root / rel).resolve()
            if ui_root not in target.parents and target != ui_root:
                return self._send(404, {"error": "not found"})
            return self._file(target)

        def _file(self, target: Path):
            if not target.is_file():
                return self._send(404, {"error": "not found"})
            body = target.read_bytes()
            ctype = mimetypes.guess_type(str(target))[0] or "application/octet-stream"
            self.send_response(200)
            self.send_header("Content-Type", ctype)
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)

    return AppHandler


def main() -> None:
    try:
        data_dir, ui_dir = find_paths()
        graph = data_dir / GRAPH_NAME
        sonnet = data_dir / "sonnet"
        print("loading the graph and the essay answers ...", flush=True)
        g = json.loads(graph.read_text(encoding="utf-8"))
        corpus = retrieve.load_corpus(sonnet)
        svc = serve.Service(corpus, retrieve.BM25(list(corpus.values())), g["nodes"], g["links"], ask.cli_generate)

        port = pick_port(DEFAULT_PORT)
        srv = ThreadingHTTPServer(("127.0.0.1", port), make_app_handler(svc, ui_dir, data_dir))
        url = f"http://127.0.0.1:{port}/"
        print(f"parallelmuhit kb is running at {url}", flush=True)
        print("the question box needs the `claude` command installed and logged in.", flush=True)
        print("close this window or press ctrl-c to stop.", flush=True)
        threading.Timer(0.8, webbrowser.open, [url]).start()
        srv.serve_forever()
    except KeyboardInterrupt:
        print("\nstopped.")
    except SystemExit as exc:
        if exc.code not in (None, 0):
            print(f"\nerror: {exc.code}")
            if getattr(sys, "frozen", False):
                input("press enter to close ...")
            raise
    except Exception as exc:  # show the cause instead of a window that closes at once
        print(f"\nerror: {type(exc).__name__}: {exc}")
        if getattr(sys, "frozen", False):
            input("press enter to close ...")
        raise


if __name__ == "__main__":
    main()
