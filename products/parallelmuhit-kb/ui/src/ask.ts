// the question box. it needs the local server (/api); without it the view says so.
import type { AskResult } from "./answer";
import { answerView, essayNodeId } from "./answer";
import { el } from "./dom";

export function renderAsk(host: HTMLElement, onCite: (nodeId: string) => void): void {
  const q = el("textarea", { rows: 3, maxlength: 500, placeholder: "savol yozing, masalan: Taleb haqida nima deydi?", "aria-label": "question" });
  const send = el("button", { type: "button", class: "primary" }, "ask");
  const state = el("span", { class: "muted", "aria-live": "polite" });
  const out = el("div", { class: "answer" });
  const form = el("div", { class: "ask-form" }, q, el("div", { class: "row" }, send, state));
  const offline = el("p", { class: "muted" }, "the question box needs the local app. start it with the launcher or `python3 serve.py`.");
  host.replaceChildren(el("p", { class: "muted" }, "answers come from the essays, with every quote checked against the data."), form, out);
  form.hidden = true;
  fetch("/api/health").then((r) => (r.ok ? r.json() : null)).then((j) => {
    if (j && j.ok) form.hidden = false;
    else host.append(offline);
  }).catch(() => host.append(offline));

  const show = (r: AskResult) => {
    const v = answerView(r);
    const parts: Node[] = [];
    if (v.warning) parts.push(el("p", { class: "warn" }, v.warning));
    const quotes = new Map<string, HTMLElement>();
    const text = el("p", { class: "answer-text" });
    for (const s of v.segments) {
      if ("text" in s) { text.append(s.text); continue; }
      const b = el("button", { class: "cite", type: "button" }, `[${s.cite}]`);
      b.addEventListener("click", () => {
        onCite(essayNodeId(s.cite));
        quotes.get(s.cite)?.scrollIntoView({ block: "nearest" });
      });
      text.append(b);
    }
    parts.push(text);
    for (const c of v.citations) {
      const links = [
        ...(c.essayUrl ? [el("a", { href: c.essayUrl, target: "_blank", rel: "noopener noreferrer" }, "↗ essay")] : []),
        ...c.links.map((u) => el("a", { href: u.href, target: u.target, rel: u.rel }, u.label)),
      ];
      const box = el("div", { class: "citation" },
        el("p", { class: "meta" }, `${c.id} · ${c.title}`),
        el("blockquote", {}, c.quote),
        links.length ? el("div", { class: "urls" }, ...links) : null);
      quotes.set(c.id, box);
      parts.push(box);
    }
    out.replaceChildren(...parts);
  };

  const ask = async () => {
    const question = q.value.trim();
    if (!question) return;
    send.setAttribute("disabled", "");
    state.textContent = "thinking… (about 15 s)";
    out.replaceChildren();
    try {
      const res = await fetch("/api/ask", { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ question }) });
      const data = await res.json();
      if (!res.ok) throw new Error(data.error ?? `error ${res.status}`);
      show(data as AskResult);
      state.textContent = "";
    } catch (e) {
      state.textContent = "";
      out.replaceChildren(el("p", { class: "warn" }, String((e as Error).message ?? e)));
    } finally {
      send.removeAttribute("disabled");
    }
  };
  send.addEventListener("click", ask);
  q.addEventListener("keydown", (e) => { if (e.key === "Enter" && (e.metaKey || e.ctrlKey)) ask(); });
}
