// the graph view: a canvas with pan, zoom, hover and focus. layout is a static force-atlas pass,
// run once, so the picture does not keep moving after it opens.
import { MultiDirectedGraph } from "graphology";
import forceAtlas2, { inferSettings } from "graphology-layout-forceatlas2";
import type { KbGraph, KbNode } from "./data";
import { neighbourhood } from "./focus";
import type { Visible } from "./filters";
import { TYPE_COLOR } from "./colors";

export type Pos = { x: number; y: number };

export function layout(g: KbGraph): Map<string, Pos> {
  const G = new MultiDirectedGraph();
  g.nodes.forEach((n, i) => {
    const a = i * 2.39996; // golden angle: an even start, so the layout converges quickly
    const r = Math.sqrt(i) * 10;
    G.addNode(n.id, { x: Math.cos(a) * r, y: Math.sin(a) * r });
  });
  for (const l of g.links) if (l.source !== l.target) G.addEdge(l.source, l.target);
  // default gravity fills the whole area; strong gravity squeezes the graph into a hollow ring
  forceAtlas2.assign(G, { iterations: 300, settings: { ...inferSettings(G), barnesHutOptimize: true } });
  const out = new Map<string, Pos>();
  G.forEachNode((id, attr) => out.set(id, { x: attr.x as number, y: attr.y as number }));
  return out;
}

export class GraphView {
  private ctx: CanvasRenderingContext2D;
  private W = 0;
  private H = 0;
  private dpr = 1;
  private view = { k: 1, ox: 0, oy: 0 };
  private fitted = false;
  private dirty = true;
  private vis: Visible | null = null;
  private focusSet: Set<string> | null = null;
  selected: string | null = null;
  private hovered: string | null = null;
  private bounds = { minX: 0, maxX: 1, minY: 0, maxY: 1 };
  private pos: Map<string, Pos>;
  private byId = new Map<string, KbNode>();
  private links: KbGraph["links"];
  private readonly cv: HTMLCanvasElement;
  private readonly stage: HTMLElement;
  private readonly onSelect: (id: string | null, center?: boolean) => void;

  constructor(stage: HTMLElement, g: KbGraph, pos: Map<string, Pos>, onSelect: (id: string | null, center?: boolean) => void) {
    this.stage = stage;
    this.onSelect = onSelect;
    this.pos = pos;
    this.links = g.links;
    g.nodes.forEach((n) => this.byId.set(n.id, n));
    for (const p of pos.values()) {
      this.bounds.minX = Math.min(this.bounds.minX, p.x); this.bounds.maxX = Math.max(this.bounds.maxX, p.x);
      this.bounds.minY = Math.min(this.bounds.minY, p.y); this.bounds.maxY = Math.max(this.bounds.maxY, p.y);
    }
    this.cv = document.createElement("canvas");
    this.cv.setAttribute("role", "img");
    this.cv.setAttribute("aria-label", "graph of the knowledge base");
    this.stage.append(this.cv);
    this.ctx = this.cv.getContext("2d")!;
    this.bind();
    new ResizeObserver(() => this.resize()).observe(this.stage);
    requestAnimationFrame(this.loop);
  }

  setVisible(v: Visible): void {
    this.vis = v;
    this.applyFocus();
    this.dirty = true;
  }

  select(id: string | null, center = false): void {
    this.selected = id;
    this.applyFocus();
    if (id && center) this.centerOn(id);
    this.dirty = true;
  }

  reset(): void {
    this.fitted = false;
    this.fit();
    this.select(null);
  }

  private applyFocus(): void {
    if (!this.selected || !this.vis) { this.focusSet = null; return; }
    this.focusSet = neighbourhood(this.links, this.selected, this.vis.links);
  }

  private isNodeVisible(id: string): boolean {
    return !this.vis || this.vis.nodes.has(id);
  }

  private isLinkVisible(i: number): boolean {
    return !this.vis || this.vis.links.has(i);
  }

  private resize(): void {
    const r = this.stage.getBoundingClientRect();
    this.W = r.width; this.H = r.height;
    this.dpr = window.devicePixelRatio || 1;
    this.cv.width = Math.round(this.W * this.dpr);
    this.cv.height = Math.round(this.H * this.dpr);
    this.cv.style.width = `${this.W}px`;
    this.cv.style.height = `${this.H}px`;
    if (!this.fitted) this.fit();
    this.dirty = true;
  }

  private fit(): void {
    if (!this.W || !this.H) return;
    const pad = 30;
    const b = this.bounds;
    const k = Math.min((this.W - pad * 2) / Math.max(1, b.maxX - b.minX), (this.H - pad * 2) / Math.max(1, b.maxY - b.minY));
    this.view = { k, ox: this.W / 2 - ((b.minX + b.maxX) / 2) * k, oy: this.H / 2 - ((b.minY + b.maxY) / 2) * k };
    this.fitted = true;
  }

  private centerOn(id: string): void {
    const p = this.pos.get(id);
    if (!p) return;
    this.view.ox = this.W / 2 - p.x * this.view.k;
    this.view.oy = this.H / 2 - p.y * this.view.k;
  }

  private toScreen(p: Pos): [number, number] {
    return [p.x * this.view.k + this.view.ox, p.y * this.view.k + this.view.oy];
  }

  private radius(n: KbNode): number {
    return Math.min(14, 2.5 + Math.sqrt(n.mention_count || 1) * 1.4);
  }

  private draw(): void {
    this.dirty = false;
    const ctx = this.ctx;
    ctx.setTransform(this.dpr, 0, 0, this.dpr, 0, 0);
    ctx.clearRect(0, 0, this.W, this.H);
    const css = getComputedStyle(document.documentElement);
    const lineCol = css.getPropertyValue("--line").trim() || "#888";
    const fgCol = css.getPropertyValue("--fg").trim() || "#222";
    const focusCol = css.getPropertyValue("--focus").trim() || "#c2541e";
    const sel = this.selected;
    const focus = this.focusSet;

    ctx.lineWidth = 1;
    this.links.forEach((l, i) => {
      if (!this.isLinkVisible(i)) return;
      const pa = this.pos.get(l.source), pb = this.pos.get(l.target);
      if (!pa || !pb) return;
      const touches = sel !== null && (l.source === sel || l.target === sel);
      const dim = focus !== null && !touches;
      ctx.globalAlpha = dim ? 0.05 : touches ? 0.85 : 0.22;
      const [ax, ay] = this.toScreen(pa), [bx, by] = this.toScreen(pb);
      ctx.strokeStyle = touches ? focusCol : lineCol;
      ctx.beginPath(); ctx.moveTo(ax, ay); ctx.lineTo(bx, by); ctx.stroke();
    });

    for (const n of this.byId.values()) {
      if (!this.isNodeVisible(n.id)) continue;
      const p = this.pos.get(n.id);
      if (!p) continue;
      const [x, y] = this.toScreen(p);
      const r = this.radius(n);
      ctx.globalAlpha = focus && !focus.has(n.id) ? 0.12 : 1;
      ctx.beginPath(); ctx.arc(x, y, r, 0, Math.PI * 2);
      ctx.fillStyle = TYPE_COLOR[n.type] ?? "#888";
      ctx.fill();
      if (n.id === sel) {
        ctx.lineWidth = 2.5; ctx.strokeStyle = focusCol; ctx.stroke();
      }
    }

    ctx.font = "12px system-ui, sans-serif";
    ctx.textBaseline = "middle";
    // labels: most important first; a label that would sit on one already drawn is skipped,
    // except the selected and hovered node, which always keep their label
    type Cand = { n: KbNode; x: number; y: number; pri: number };
    const cands: Cand[] = [];
    for (const n of this.byId.values()) {
      if (!this.isNodeVisible(n.id)) continue;
      const pri = n.id === sel || n.id === this.hovered ? 3 : focus !== null && focus.has(n.id) ? 2 : 1;
      const big = (n.mention_count ?? 0) >= 12;
      if (pri === 1 && !big && this.view.k <= 2.2) continue;
      const p = this.pos.get(n.id);
      if (!p) continue;
      const [x, y] = this.toScreen(p);
      cands.push({ n, x, y, pri });
    }
    cands.sort((a, b) => b.pri - a.pri || (b.n.mention_count ?? 0) - (a.n.mention_count ?? 0));
    const placed: [number, number, number, number][] = [];
    for (const c of cands) {
      const x0 = c.x + this.radius(c.n) + 4;
      const w = ctx.measureText(c.n.label).width;
      const box: [number, number, number, number] = [x0 - 2, c.y - 7, x0 + w + 2, c.y + 7];
      const forced = c.pri === 3;
      if (!forced && placed.some((b) => box[0] < b[2] && box[2] > b[0] && box[1] < b[3] && box[3] > b[1])) continue;
      placed.push(box);
      ctx.globalAlpha = focus && !focus.has(c.n.id) && c.n.id !== this.hovered ? 0.15 : 1;
      ctx.fillStyle = fgCol;
      ctx.fillText(c.n.label, x0, c.y);
    }
    ctx.globalAlpha = 1;
  }

  private loop = (): void => {
    if (this.dirty) this.draw();
    requestAnimationFrame(this.loop);
  };

  private hit(x: number, y: number): KbNode | null {
    let best: KbNode | null = null;
    let bestD = Infinity;
    for (const n of this.byId.values()) {
      if (!this.isNodeVisible(n.id)) continue;
      const p = this.pos.get(n.id);
      if (!p) continue;
      const [sx, sy] = this.toScreen(p);
      const r = this.radius(n) + 4;
      const d = (sx - x) ** 2 + (sy - y) ** 2;
      if (d <= r * r && d < bestD) { bestD = d; best = n; }
    }
    return best;
  }

  private zoomAt(x: number, y: number, factor: number): void {
    const k = Math.min(40, Math.max(0.05, this.view.k * factor));
    const wx = (x - this.view.ox) / this.view.k, wy = (y - this.view.oy) / this.view.k;
    this.view = { k, ox: x - wx * k, oy: y - wy * k };
    this.dirty = true;
  }

  private bind(): void {
    const pointers = new Map<number, { x: number; y: number }>();
    let drag: { x: number; y: number; ox: number; oy: number } | null = null;
    let moved = false;
    let pinch = 0;
    const at = (e: MouseEvent) => {
      const r = this.cv.getBoundingClientRect();
      return { x: e.clientX - r.left, y: e.clientY - r.top };
    };
    this.cv.addEventListener("pointerdown", (e) => {
      this.cv.setPointerCapture(e.pointerId);
      pointers.set(e.pointerId, at(e));
      if (pointers.size === 1) { drag = { ...at(e), ox: this.view.ox, oy: this.view.oy }; moved = false; }
      if (pointers.size === 2) { const [a, b] = [...pointers.values()]; pinch = Math.hypot(a.x - b.x, a.y - b.y); }
    });
    this.cv.addEventListener("pointermove", (e) => {
      const p = at(e);
      if (pointers.has(e.pointerId)) pointers.set(e.pointerId, p);
      if (pointers.size === 2) {
        const [a, b] = [...pointers.values()];
        const d = Math.hypot(a.x - b.x, a.y - b.y);
        if (pinch > 0) this.zoomAt((a.x + b.x) / 2, (a.y + b.y) / 2, d / pinch);
        pinch = d; moved = true; this.dirty = true;
        return;
      }
      if (drag && pointers.size === 1) {
        const dx = p.x - drag.x, dy = p.y - drag.y;
        if (Math.abs(dx) + Math.abs(dy) > 4) moved = true;
        this.view.ox = drag.ox + dx; this.view.oy = drag.oy + dy; this.dirty = true;
      } else if (!drag) {
        const h = this.hit(p.x, p.y)?.id ?? null;
        if (h !== this.hovered) { this.hovered = h; this.cv.style.cursor = h ? "pointer" : "grab"; this.dirty = true; }
      }
    });
    const end = (e: PointerEvent) => {
      const wasSingle = pointers.size === 1;
      pointers.delete(e.pointerId);
      if (pointers.size === 0) {
        if (wasSingle && !moved && e.type === "pointerup") {
          const p = at(e);
          const h = this.hit(p.x, p.y);
          this.onSelect(h ? h.id : null, false);
        }
        drag = null;
      }
    };
    this.cv.addEventListener("pointerup", end);
    this.cv.addEventListener("pointercancel", end);
    this.cv.addEventListener("pointerleave", () => { if (this.hovered) { this.hovered = null; this.dirty = true; } });
    this.cv.addEventListener("wheel", (e) => {
      e.preventDefault();
      const p = at(e);
      this.zoomAt(p.x, p.y, Math.exp(-e.deltaY * 0.0015));
    }, { passive: false });
  }
}
