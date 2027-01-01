# parallelmuhit kb

a knowledge graph of the people, works, ideas and organizations in aziz rahimov's 188 parallelmuhit.uz essays. every link is backed by a quote from the essay. there is a graph explorer in the browser and a question box that answers from the essays with citations.

## what is in the repo

- `extract.py`, `merge_names.py`, `group_ideas.py`, `add_urls.py`: the pipeline that builds the graph from the essays.
- `corpus_summary.py`, `export_markdown.py`, `download_essays.py`: essay download, markdown export and corpus stats.
- `retrieve.py`, `ask.py`, `serve.py`: question answering. `serve.py` is the local api for the question box.
- `ui/`: the web ui (vite, typescript, canvas): graph, structured browse and the question box. see `ui/README.md`.
- `launcher.py`, `build.py`, `build_windows.bat`: the one-click program (see below).
- `STATUS.md`, `TASK_*.md`: the project's plan and history.

the essays and the generated graph are not in git. `extract/` and `pdp/parallelmuhit/` are gitignored.

## what you need

- python 3.10 or newer, with the pipeline's packages:
  ```sh
  python3 -m pip install pyyaml pydantic beautifulsoup4 markdownify httpx pytest
  ```
- node.js, a recent lts (22 or newer).
- the `claude` cli, logged in with your subscription. the model calls (`extract.py`, `merge_names.py`, `group_ideas.py`, `ask.py`) run `claude -p`. the scripts drop `ANTHROPIC_API_KEY` from the environment on purpose.

## one-click program (build once, double-click to run)

the program bundles the graph explorer, the graph data, the essay answers and the question box into one file. double-click it and the browser opens the page. nothing else has to be installed, except the `claude` cli for the question box.

- windows: run `build_windows.bat` (needs python and node.js). the result is `build\dist\parallelmuhit-kb.exe`.
- macos or linux: `python3 build.py`. the result is `build/dist/parallelmuhit-kb`.

build it from a checkout where `extract/` has the pipeline output and `ui/` has run `npm install`. PyInstaller builds for the system it runs on, so build the windows program on windows.

the program reads `data/` and `ui/` from the folder next to it first, so you can swap in a new graph without rebuilding. close the window or press ctrl-c to stop it.

the program contains the essay answers in `extract/sonnet/`, which hold essay text. share the file only with people who may read the essays.

## run the graph explorer (the quick way)

you only need the graph file. the pipeline's output is `extract/graph_grouped.json`.

1. put `graph_grouped.json` in `extract/` next to this readme.
2. start the ui:
   ```sh
   cd ui
   npm install
   npm run dev
   ```
3. open http://localhost:5173/.

`npm run dev` copies the graph into `ui/public/` first (`sync_data.sh`). the page reads it from there.

## run the question box

the question box calls the local api on port 8787. vite proxies `/api` to it, so run both at once.

```sh
# terminal 1, from the project root
python3 serve.py            # 127.0.0.1:8787, loads the graph and the corpus once

# terminal 2
cd ui && npm run dev
```

serve.py needs `extract/graph_grouped.json` and `extract/sonnet/` (the per-essay answers). it handles one question at a time, because the subscription limit is shared. each question takes a model call.

flags: `serve.py --port 8788`, `--graph <path>`, `--sonnet-dir <path>`.

to check the answer path without the server or the model, run:

```sh
python3 ask.py "your question" --context
```

this prints the paragraphs the retriever picks.

## rebuild the graph from the essays

this is the full pipeline. it calls the model once per essay, so it uses your subscription limit (about 20 essays per 5-hour window). runs resume from the cache in `extract/`.

1. fetch the essays into `pdp/parallelmuhit/`. `download_essays.py` needs an auth token in the `TOKEN` environment variable. do not commit it.
2. write the markdown: `python3 export_markdown.py` (`--offline` converts from the cached raw text, without the api).
3. extract the entities and links: `python3 extract.py --essays all`. writes `extract/sonnet/`. add `--offline` to rebuild from cached answers only.
4. merge duplicate names: `python3 merge_names.py` (writes `extract/graph.json`).
5. group the ideas: `python3 group_ideas.py` (writes `extract/graph_grouped.json`).
6. add the source urls: `python3 add_urls.py`. no model call. run it after any rerun of steps 4 and 5.

each step can be rerun with `--offline` when you only changed code and want the same output from the cache.

## tests

```sh
python3 -m pytest          # python tests
cd ui && npm test          # ui tests (vitest)
cd ui && npm run build     # typecheck and static build into ui/dist/
```

## notes

- the question box only answers from the essays. if the context does not cover the question, it says so in uzbek.
- the quotes and urls shown to the user are copied from the data, not written by the model. `ask.py` checks every cited paragraph id against the context it gave the model.
