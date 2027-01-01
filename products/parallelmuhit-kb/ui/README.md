# parallelmuhit kb: the web ui

the page that reads the graph. vite, typescript, plain dom and canvas. the look follows parallelmuhit.uz: a dark sidebar, a list of views, one blue accent, and a light theme behind the toggle.

```sh
npm install
npm run dev      # copies the graph json into public/ (sync_data.sh), then serves it on :5173
npm test         # vitest: filters, focus, search, answers, urls, data loading
npm run build    # typecheck and a static build into dist/
```

`npm run dev` proxies `/api` to `127.0.0.1:8787`, the question box's server (`python3 serve.py`, from the project root). without that server the ask view says so and the other views still work.

## views

- **graph**: every visible node on a canvas. drag to move, scroll or pinch to zoom, click a node to select it. the selected node and its neighbours stay bright, the rest dim. labels skip spots that would overlap. the layout is computed once when the page opens (about a second), so it does not keep moving.
- **browse**: one row per node, with type, theme, mentions, link count and essay count. click a header to sort, and filter by theme or by "has source links". a row opens the same detail panel as the graph.
- **ask the essays**: the question box. answers come from the essays, and every quote and link is copied from the data, not written by the model.

## filters and search

the sidebar filters (node types, link kinds, one essay) apply to the graph and the browse table together. the search box finds names and aliases. in the graph it jumps to the best match, and in the browse table it filters the rows.

## files

- `src/data.ts`: loads and checks the graph json.
- `src/filters.ts`, `src/focus.ts`, `src/search.ts`: what is shown, and the neighbourhood of a node. pure, with tests.
- `src/answer.ts`, `src/urls.ts`: the question box's view model and safe links. pure, with tests.
- `src/graph.ts`: the canvas view and the one-off layout.
- `src/browse.ts`: the structured table.
- `src/detail.ts`: the detail panel.
- `src/ask.ts`: the question box.
- `src/main.ts`: wires it together. `src/style.css`: the theme.
