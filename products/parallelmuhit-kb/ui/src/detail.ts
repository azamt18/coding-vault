// the detail panel: one node, its essay quotes, and its links grouped by kind.
import type { KbGraph, KbLink, KbNode } from "./data";
import { LINK_KINDS } from "./data";
import { el } from "./dom";
import { urlItems } from "./urls";

export interface DetailCtx {
  graph: KbGraph;
  byId: Map<string, KbNode>;
  adj: Map<string, number[]>;
  onPick: (id: string) => void;
}

export function buildAdjacency(links: KbLink[]): Map<string, number[]> {
  const adj = new Map<string, number[]>();
  links.forEach((l, i) => {
    for (const end of [l.source, l.target]) {
      const list = adj.get(end);
      if (list) list.push(i); else adj.set(end, [i]);
    }
  });
  return adj;
}

export function renderDetail(host: HTMLElement, id: string | null, ctx: DetailCtx): void {
  if (!id) {
    host.replaceChildren(el("p", { class: "muted" }, "select a node to see its details, links and quotes."));
    return;
  }
  const n = ctx.byId.get(id);
  if (!n) return;
  const label = (x: string) => ctx.byId.get(x)?.label ?? x;
  const parts: Node[] = [el("h2", {}, n.label)];
  const meta = [n.type];
  if (n.theme) meta.push(`theme: ${n.theme}`);
  if (n.mention_count) meta.push(`${n.mention_count} mentions`);
  parts.push(el("p", { class: "meta" }, meta.join(" · ")));
  if (n.aliases?.length) parts.push(el("p", { class: "meta" }, `also: ${n.aliases.join(", ")}`));

  const desc = Object.entries(n.descriptions ?? {});
  if (desc.length) {
    parts.push(el("h3", {}, "in the essays"));
    parts.push(el("ul", {}, ...desc.map(([eid, text]) =>
      el("li", {}, el("strong", {}, label(eid)), el("br"), text))));
  }

  const urls = urlItems(n.urls);
  if (urls.length) {
    parts.push(el("h3", {}, "links"));
    parts.push(el("ul", {}, ...urls.map((u) => el("li", {}, el("a", { href: u.href, target: u.target, rel: u.rel }, u.label)))));
  }

  const groups = new Map<string, KbLink[]>();
  for (const i of ctx.adj.get(id) ?? []) {
    const l = ctx.graph.links[i];
    const list = groups.get(l.kind);
    if (list) list.push(l); else groups.set(l.kind, [l]);
  }
  const kinds = [...groups.keys()].sort((a, b) => LINK_KINDS.indexOf(a as never) - LINK_KINDS.indexOf(b as never));
  for (const k of kinds) {
    const list = groups.get(k)!;
    parts.push(el("h3", {}, `${k.replace(/_/g, " ")} (${list.length})`));
    parts.push(el("ul", {}, ...list.slice(0, 60).map((l) => {
      const other = l.source === id ? l.target : l.source;
      const btn = el("button", { class: "linkbtn", type: "button" }, label(other));
      btn.addEventListener("click", () => ctx.onPick(other));
      const bits: (Node | string)[] = [btn];
      if (l.source !== id) bits.push(" (from)");
      if (l.essay) bits.push(el("span", { class: "kind" }, ` · ${label(`essay:${l.essay}`)}`));
      if (l.label) bits.push(el("span", { class: "kind" }, ` · ${l.label}`));
      if (l.quote) bits.push(el("blockquote", {}, l.quote));
      return el("li", {}, ...bits);
    })));
    if (list.length > 60) parts.push(el("p", { class: "muted" }, `and ${list.length - 60} more`));
  }
  host.replaceChildren(...parts);
}
