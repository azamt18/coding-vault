// structured view: one row per node, sortable, with field filters. the graph and this table
// share the same type and link filters, so a row is always something the graph can show.
import type { KbNode } from "./data";
import { el } from "./dom";
import { TYPE_COLOR } from "./colors";
import { search } from "./search";

export interface NodeStats {
  links: number;
  essays: number;
}

type SortKey = "label" | "type" | "theme" | "mentions" | "links" | "essays";

export class Browse {
  private rows: KbNode[];
  private stats: Map<string, NodeStats>;
  private shown = new Set<string>();
  private sortKey: SortKey = "mentions";
  private desc = true;
  private theme = "";
  private withUrls = false;
  private query = "";
  private highlight: string | null = null;
  private readonly onPick: (id: string) => void;
  private readonly body: HTMLTableSectionElement;
  private readonly count: HTMLElement;

  constructor(host: HTMLElement, nodes: KbNode[], stats: Map<string, NodeStats>, onPick: (id: string) => void) {
    this.rows = nodes;
    this.stats = stats;
    this.onPick = onPick;
    const themes = [...new Set(nodes.map((n) => n.theme).filter((t): t is string => !!t))].sort();
    const themeSel = el("select", { "aria-label": "theme" }, el("option", { value: "" }, "all themes"),
      ...themes.map((t) => el("option", { value: t }, t)));
    themeSel.addEventListener("change", () => { this.theme = themeSel.value; this.render(); });
    const urls = el("input", { type: "checkbox", id: "with-urls" });
    urls.addEventListener("change", () => { this.withUrls = urls.checked; this.render(); });
    this.count = el("p", { class: "muted", "aria-live": "polite" });
    const head = el("tr", {}, ...this.columns().map(([key, label]) => {
      const th = el("th", { scope: "col", class: "sortable" });
      const btn = el("button", { class: "sort" }, label);
      btn.addEventListener("click", () => {
        if (this.sortKey === key) this.desc = !this.desc;
        else { this.sortKey = key; this.desc = key === "mentions" || key === "links" || key === "essays"; }
        this.render();
      });
      th.append(btn);
      return th;
    }));
    this.body = el("tbody");
    const table = el("table", { class: "browse" }, el("thead", {}, head), this.body);
    host.replaceChildren(
      el("div", { class: "browse-filters" },
        el("label", {}, "theme ", themeSel),
        el("label", { class: "check" }, urls, " has source links")),
      this.count,
      el("div", { class: "table-wrap" }, table),
    );
  }

  private columns(): [SortKey, string][] {
    return [["label", "name"], ["type", "type"], ["theme", "theme"], ["mentions", "mentions"], ["links", "links"], ["essays", "essays"]];
  }

  setVisible(nodes: Set<string>): void {
    this.shown = nodes;
    this.render();
  }

  setQuery(q: string): void {
    this.query = q;
    this.render();
  }

  setHighlight(id: string | null): void {
    this.highlight = id;
    this.body.querySelectorAll("tr").forEach((tr) => tr.classList.toggle("on", tr.dataset.id === id));
    const row = id ? this.body.querySelector<HTMLElement>(`tr[data-id="${CSS.escape(id)}"]`) : null;
    row?.scrollIntoView({ block: "nearest" });
  }

  private matching(): KbNode[] {
    let list = this.rows.filter((n) => this.shown.has(n.id));
    if (this.theme) list = list.filter((n) => n.theme === this.theme);
    if (this.withUrls) list = list.filter((n) => (n.urls?.length ?? 0) > 0);
    if (this.query.trim()) {
      const keep = new Set(search(list, this.query, 100000).map((n) => n.id));
      list = list.filter((n) => keep.has(n.id));
    }
    const val = (n: KbNode): string | number => {
      const s = this.stats.get(n.id) ?? { links: 0, essays: 0 };
      switch (this.sortKey) {
        case "label": return n.label.toLowerCase();
        case "type": return n.type;
        case "theme": return n.theme ?? "";
        case "mentions": return n.mention_count ?? 0;
        case "links": return s.links;
        case "essays": return s.essays;
      }
    };
    const dir = this.desc ? -1 : 1;
    return list.sort((a, b) => {
      const x = val(a), y = val(b);
      if (x < y) return -dir;
      if (x > y) return dir;
      return a.label.localeCompare(b.label);
    });
  }

  render(): void {
    const list = this.matching();
    this.count.textContent = `${list.length} of ${this.rows.length} nodes`;
    this.body.replaceChildren(...list.map((n) => {
      const s = this.stats.get(n.id) ?? { links: 0, essays: 0 };
      const tr = el("tr", { "data-id": n.id, class: n.id === this.highlight ? "on" : null });
      tr.addEventListener("click", () => this.onPick(n.id));
      tr.tabIndex = 0;
      tr.addEventListener("keydown", (e) => { if ((e as KeyboardEvent).key === "Enter") this.onPick(n.id); });
      tr.append(
        el("td", {}, el("span", { class: "name" }, n.label),
          n.aliases?.length ? el("span", { class: "alias" }, n.aliases.slice(0, 3).join(", ")) : null),
        el("td", {}, el("span", { class: "dot", style: `background:${TYPE_COLOR[n.type] ?? "#888"}` }), " ", n.type),
        el("td", {}, n.theme ?? ""),
        el("td", { class: "num" }, String(n.mention_count ?? 0)),
        el("td", { class: "num" }, String(s.links)),
        el("td", { class: "num" }, String(s.essays)),
      );
      return tr;
    }));
  }
}
