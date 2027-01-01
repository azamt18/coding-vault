import "./style.css";
import { LINK_KINDS, loadGraph, NODE_TYPES, type KbNode } from "./data";
import { defaultFilters, visible, type Filters, type Visible } from "./filters";
import { search } from "./search";
import { GraphView, layout } from "./graph";
import { Browse, type NodeStats } from "./browse";
import { buildAdjacency, renderDetail } from "./detail";
import { renderAsk } from "./ask";
import { TYPE_COLOR, KIND_COLOR } from "./colors";
import { $, el } from "./dom";

type View = "graph" | "browse" | "ask";
const TITLES: Record<View, string> = { graph: "graph", browse: "browse", ask: "ask the essays" };

function initTheme(): void {
  let saved: string | null = null;
  try { saved = localStorage.getItem("pm-theme"); } catch { /* private window: use the default */ }
  document.documentElement.dataset.theme = saved ?? "dark";
  $("theme").addEventListener("click", () => {
    const next = document.documentElement.dataset.theme === "dark" ? "light" : "dark";
    document.documentElement.dataset.theme = next;
    try { localStorage.setItem("pm-theme", next); } catch { /* ignore */ }
  });
}

async function main(): Promise<void> {
  initTheme();
  const mainEl = $("main");
  const g = await loadGraph();
  const byId = new Map<string, KbNode>(g.nodes.map((n) => [n.id, n]));
  const adj = buildAdjacency(g.links);

  const stats = new Map<string, NodeStats>();
  for (const n of g.nodes) {
    const links = adj.get(n.id) ?? [];
    const essays = new Set(links.map((i) => g.links[i].essay).filter((e): e is string => !!e));
    stats.set(n.id, { links: links.length, essays: essays.size });
  }

  let filters: Filters = defaultFilters();
  let vis: Visible = visible(g, filters);
  let view: View = "graph";
  let selected: string | null = null;

  const detailHost = $("detail");
  const ctx = { graph: g, byId, adj, onPick: (id: string) => select(id, true) };

  function select(id: string | null, center = false): void {
    selected = id;
    graph.select(id, center);
    browse.setHighlight(id);
    renderDetail(detailHost, id, ctx);
  }

  const graph = new GraphView($("stage"), g, layout(g), (id, center) => {
    select(id, center ?? false);
  });
  const browse = new Browse($("browse"), g.nodes, stats, (id) => select(id, true));
  renderAsk($("ask"), (id) => {
    setView("graph");
    if (byId.has(id)) select(id, true);
  });

  // filters: node types, link kinds, one essay
  const typeCount = new Map<string, number>();
  g.nodes.forEach((n) => typeCount.set(n.type, (typeCount.get(n.type) ?? 0) + 1));
  const kindCount = new Map<string, number>();
  g.links.forEach((l) => kindCount.set(l.kind, (kindCount.get(l.kind) ?? 0) + 1));

  const checkbox = (label: string, color: string, count: number, on: boolean, onChange: (v: boolean) => void) => {
    const input = el("input", { type: "checkbox", checked: on });
    input.addEventListener("change", () => onChange(input.checked));
    return el("label", { class: "check" }, input,
      el("span", { class: "dot", style: `background:${color}` }), " ", label, el("span", { class: "count" }, String(count)));
  };
  $("types").replaceChildren(...NODE_TYPES.map((t) =>
    checkbox(t, TYPE_COLOR[t] ?? "#888", typeCount.get(t) ?? 0, filters.types.has(t), (v) => {
      if (v) filters.types.add(t); else filters.types.delete(t);
      applyFilters();
    })));
  $("kinds").replaceChildren(...LINK_KINDS.map((k) =>
    checkbox(k.replace(/_/g, " "), KIND_COLOR[k] ?? "#888", kindCount.get(k) ?? 0, filters.kinds.has(k), (v) => {
      if (v) filters.kinds.add(k); else filters.kinds.delete(k);
      applyFilters();
    })));
  const essaySel = $<HTMLSelectElement>("essay");
  essaySel.replaceChildren(el("option", { value: "" }, "all essays"),
    ...g.nodes.filter((n) => n.type === "essay").sort((a, b) => a.label.localeCompare(b.label))
      .map((n) => el("option", { value: n.id.replace(/^essay:/, "") }, n.label)));
  essaySel.addEventListener("change", () => {
    filters = { ...filters, essay: essaySel.value || null };
    applyFilters();
  });

  function applyFilters(): void {
    vis = visible(g, filters);
    graph.setVisible(vis);
    browse.setVisible(vis.nodes);
    $("count").textContent = `${vis.nodes.size} nodes · ${vis.links.size} links shown`;
    if (selected && !vis.nodes.has(selected)) select(null);
    renderResults();
  }

  // search: in the graph it jumps to the best match; in the browse table it filters the rows
  const q = $<HTMLInputElement>("search");
  const results = $("results");
  function renderResults(): void {
    const term = q.value.trim();
    if (!term || view === "ask") { results.replaceChildren(); return; }
    const hits = search(g.nodes.filter((n) => vis.nodes.has(n.id)), term, 8);
    results.replaceChildren(...hits.map((n) => {
      const b = el("button", { class: "result", type: "button" }, n.label);
      b.addEventListener("click", () => { setView("graph"); select(n.id, true); });
      return el("li", {}, b);
    }));
  }
  q.addEventListener("input", () => {
    browse.setQuery(q.value);
    renderResults();
    if (view === "graph") {
      const hit = search(g.nodes.filter((n) => vis.nodes.has(n.id)), q.value, 1)[0];
      if (hit) select(hit.id, true);
    }
  });

  function setView(v: View): void {
    view = v;
    for (const name of ["graph", "browse", "ask"] as const) {
      $(`view-${name}`).hidden = name !== v;
      document.querySelector(`[data-view="${name}"]`)?.classList.toggle("on", name === v);
    }
    $("title").textContent = TITLES[v];
    $("reset").hidden = v !== "graph";
    renderResults();
    mainEl.scrollTop = 0;
  }
  document.querySelectorAll<HTMLButtonElement>("[data-view]").forEach((b) => {
    b.addEventListener("click", () => setView(b.dataset.view as View));
  });
  $("reset").addEventListener("click", () => graph.reset());

  // the filter panel starts closed on phones, where it would push the graph off screen
  const filterBox = $<HTMLDetailsElement>("filters");
  filterBox.open = window.matchMedia("(min-width: 1000px)").matches;

  applyFilters();
  setView("graph");
}

main().catch((err) => {
  console.error(err);
  $("stage").replaceChildren(el("p", { class: "muted" }, String(err)));
});
