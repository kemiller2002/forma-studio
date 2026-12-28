// <forma-workflow>: the embeddable Forma workflow renderer/editor.
//
// This file is browser plumbing only. It forwards DOM events and host API calls
// to the F# engine (Forma.Workflow, compiled to .NET WebAssembly) as data, renders
// the HTML the engine returns, and re-emits the engine's events as DOM events.
// It makes no workflow decision. Host boundary: forma-workflow-host/1 (see
// docs/workflow/EMBEDDING.md in kemiller2002/forma).
export const PROTOCOL = "forma-workflow-host/1";

const MODES = ["view", "inspect", "edit", "pick", "runtime"];
let defaultTransport;
let instanceCounter = 0;

/**
 * Loads the bundled .NET WebAssembly engine once per page. Every element on the
 * page shares it; each element is a separate instance inside the engine.
 */
export function createWasmTransport(baseUrl = new URL("./engine/", import.meta.url).href) {
  let exportsPromise;
  const load = () => {
    exportsPromise ??= (async () => {
      const { dotnet } = await import(new URL("_framework/dotnet.js", baseUrl).href);
      const runtime = await dotnet.create();
      const exported = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
      return exported.FormaWorkflowInterop;
    })();
    return exportsPromise;
  };
  return {
    async start() { await load(); },
    async dispatch(message) { return (await load()).Dispatch(message); },
    async document(instance) { return (await load()).Document(instance); },
    async dispose(instance) { (await load()).Dispose(instance); },
    async validate(text) { return JSON.parse((await load()).Validate(text)); }
  };
}

// Instance ids this page's elements hold. The engine accepts ids of this form only,
// and also uses the id as the prefix of every id inside the editor.
const INSTANCE_ID = /^[A-Za-z][A-Za-z0-9_-]{0,63}$/;
const holders = new Map();
const freshId = () => {
  const id = `fw${++instanceCounter}`;
  return holders.has(id) ? freshId() : id;
};

// -- redrawing in place -----------------------------------------------------------
// The engine returns the whole view. Elements that are still there are kept, so
// focus, the cursor, typing, open sections, scrolling and a click in progress survive.
// A row's id is its position, so what the row is about (data-fw-arg) decides when it is given.
const OWN_NAMES = ["data-fw-event", "data-fw-key", "data-fw-arg"];
const ownIdentity = (element) => [element.hasAttribute("data-fw-arg") ? "" : element.id, ...OWN_NAMES.map((name) => element.getAttribute(name) ?? "")].join("|");
const isNamed = (element) => element.matches("[id], [data-fw-event]");

const identity = (node) => {
  if (node.nodeType !== Node.ELEMENT_NODE) return node.nodeName;
  const name = node.nodeName;
  if (isNamed(node)) return `${name}|${ownIdentity(node)}`;
  if (name === "OPTION") return `${name}|${node.value}`;
  // A section's title can end in a count, such as "Metadata (2)".
  if (name === "DETAILS") return `${name}|${node.querySelector("summary")?.textContent.replace(/ \(\d+\)$/, "")}`;
  // Element ids in the inspector are the same for every object, so the object key decides.
  if (node.matches(".forma-workflow-editor__inspector")) return `${name}|${node.querySelector("[data-fw-key]")?.dataset.fwKey}`;
  if (node.matches("li, .forma-field, .forma-select-field")) {
    const first = node.querySelector("[id], [data-fw-event]");
    return `${name}|${first ? ownIdentity(first) : ""}`;
  }
  return `${name}|${(node.getAttribute("class") ?? "").split(" ")[0]}|${node.getAttribute("aria-label") ?? ""}`;
};

const syncAttributes = (live, next) => {
  // The reader opens and closes sections; the engine only says how one starts.
  const synced = (name) => !(name === "open" && live.nodeName === "DETAILS");
  for (const { name } of [...live.attributes]) if (synced(name) && !next.hasAttribute(name)) live.removeAttribute(name);
  for (const { name, value } of next.attributes) if (synced(name) && live.getAttribute(name) !== value) live.setAttribute(name, value);
};

const syncChildren = (live, next, typing) => {
  const unused = [...live.childNodes].reduce((map, node) => {
    const key = identity(node);
    return map.set(key, [...(map.get(key) ?? []), node]);
  }, new Map());
  const pairs = [...next.childNodes].map((child) => [child, unused.get(identity(child))?.shift()]);
  for (const node of [...unused.values()].flat()) node.remove();
  pairs.reduce((place, [child, kept]) => {
    if (kept) syncNode(kept, child, typing);
    const node = kept ?? child;
    if (node === place) return place.nextSibling;
    live.insertBefore(node, place);
    return place;
  }, live.firstChild);
};

const syncNode = (live, next, typing) => {
  if (live.nodeType !== Node.ELEMENT_NODE) {
    if (live.data !== next.data) live.data = next.data;
    return;
  }
  syncAttributes(live, next);
  syncChildren(live, next, typing);
  // A control that edits the document shows the document, except while someone types in it.
  // Fields of a form that is not submitted yet belong to the reader and are left alone.
  if (live === typing || !live.matches("input[data-fw-event], select[data-fw-event], textarea[data-fw-event]")) return;
  if (live.type === "checkbox") live.checked = next.checked;
  else if (live.value !== next.value) live.value = next.value;
};

export class FormaWorkflowElement extends HTMLElement {
  static get observedAttributes() { return ["mode"]; }

  #transport;
  #instance;
  #root;
  #started = false;
  #queue = Promise.resolve();
  #suppressClick = false;
  #typing = null;
  #kept = null;
  #inline;

  /** A transport may be assigned before the element connects (for example by a .NET host such as Forma Studio). */
  set transport(value) { this.#transport = value; }
  get transport() { return this.#transport; }

  get mode() { const m = this.getAttribute("mode"); return MODES.includes(m) ? m : "view"; }
  set mode(value) { this.setAttribute("mode", value); }

  connectedCallback() {
    // Moved within the page: the engine still holds the document and its history.
    if (this.#started) return;
    this.#started = true;
    this.#claimInstance();
    this.#transport ??= (defaultTransport ??= createWasmTransport(this.getAttribute("engine") || undefined));
    const source = this.querySelector(":scope > script.forma-workflow-source");
    // The static figure stays visible until the engine replaces it.
    this.#root = document.createElement("div");
    this.#root.className = "forma-workflow-host";
    this.#wire(this.#root);
    this.#enqueue(() => {
      // A document kept from before the element was taken out wins, unless the inline one has changed since then.
      const inline = source?.textContent || null;
      const changed = this.#inline !== undefined && inline && inline !== this.#inline;
      this.#inline = inline;
      return this.#dispatch({ type: "init", mode: this.mode, document: changed ? inline : this.#kept ?? inline });
    }).then(() => {
      delete this.dataset.fwError;
      for (const child of [...this.children]) if (child !== this.#root && child !== source) child.remove();
      this.append(this.#root);
      this.dispatchEvent(new CustomEvent("forma-workflow-ready", { bubbles: true }));
    }, (error) => this.#fail(error));
  }

  disconnectedCallback() {
    // Moving an element disconnects and reconnects it at once, so look again afterwards.
    queueMicrotask(() => { if (!this.isConnected) this.#release(); });
  }

  // Uses the element's own id when the engine accepts it and no other element on the page holds it.
  #claimInstance() {
    const wanted = this.getAttribute("instance") || this.id;
    const holder = holders.get(wanted);
    const free = !holder || holder === this || !holder.isConnected;
    this.#instance = INSTANCE_ID.test(wanted) && free ? wanted : freshId();
    if (this.#instance === wanted && holder && holder !== this) {
      const released = holder.#release();
      this.#enqueue(() => released.catch(() => {}));
    }
    holders.set(this.#instance, this);
  }

  // Keeps the document with the element, then frees the engine's copy.
  #release() {
    if (!this.#started) return this.#queue;
    this.#started = false;
    const instance = this.#instance;
    return this.#enqueue(async () => {
      // Each step reports its own failure, so a document that cannot be read is still freed.
      const attempt = async (run) => { try { return await run(); } catch (error) { this.#fail(error); return null; } };
      this.#kept = (await attempt(() => this.#transport.document(instance))) || null;
      await attempt(() => this.#transport.dispose(instance));
      if (!this.#started && holders.get(instance) === this) holders.delete(instance);
    });
  }

  attributeChangedCallback(name, previous, next) {
    if (name === "mode" && this.#started && previous !== next) this.#send({ type: "mode", mode: this.mode });
  }

  // -- public host API (forma-workflow-host/1) -----------------------------------
  load(workflow) { return this.#send({ type: "load", document: typeof workflow === "string" ? workflow : JSON.stringify(workflow) }); }
  async getWorkflow() { const text = await (this.#started ? this.#transport.document(this.#instance) : this.#enqueue(() => this.#kept)); return text ? JSON.parse(text) : null; }
  select(objects) { return this.#send({ type: "select", objects }); }
  focusObject(object) { return this.#send({ type: "focus", object }); }
  execute(command) { return this.#send({ type: "command", command }); }
  undo() { return this.#send({ type: "undo" }); }
  redo() { return this.#send({ type: "redo" }); }
  setRuntimeState(states) { return this.#send({ type: "runtime", states }); }
  validate(workflow) { return this.#transport.validate(typeof workflow === "string" ? workflow : JSON.stringify(workflow)); }

  // -- plumbing -----------------------------------------------------------------
  #enqueue(run) {
    this.#queue = this.#queue.then(run, run);
    return this.#queue;
  }

  async #dispatch(message) {
    const reply = JSON.parse(await this.#transport.dispatch(JSON.stringify({ protocol: PROTOCOL, instance: this.#instance, ...message })));
    this.#apply(reply);
    return reply;
  }

  #send(message) {
    return this.#enqueue(this.#started ? () => this.#dispatch(message) : () => this.#whileDetached(message));
  }

  // Outside the page the engine holds nothing for this element: a document waits for the next start.
  #whileDetached(message) {
    if (message.type === "load") {
      this.#kept = message.document;
      // It also wins over an inline document that was changed before this call.
      if (this.#inline !== undefined) this.#inline = this.querySelector(":scope > script.forma-workflow-source")?.textContent || null;
    }
    const reply = { events: message.type === "load" ? [] : [{ type: "refused", message: "The workflow element is not in the page." }] };
    this.#apply(reply);
    return reply;
  }

  #fail(error) {
    this.dataset.fwError = "true";
    this.dispatchEvent(new CustomEvent("forma-workflow-error", { bubbles: true, detail: { message: String(error && error.message || error) } }));
  }

  #apply(reply) {
    if (typeof reply.html === "string") {
      const focused = this.#root.contains(document.activeElement) ? document.activeElement : null;
      const section = focused?.closest("details");
      const inInspector = focused?.closest(".forma-workflow-editor__inspector");
      const viewport = this.#root.querySelector(".forma-diagram__viewport");
      const scroll = viewport ? [viewport.scrollLeft, viewport.scrollTop] : null;
      if (reply.events?.some((event) => event.type === "load")) this.#forgetInput();
      // The engine builds this markup from a typed tree that escapes all text and attributes.
      const next = document.createElement("template");
      next.innerHTML = reply.html;
      syncChildren(this.#root, next.content, this.#typing);
      const nextViewport = this.#root.querySelector(".forma-diagram__viewport");
      if (scroll && nextViewport) [nextViewport.scrollLeft, nextViewport.scrollTop] = scroll;
      const lost = focused && (document.activeElement !== focused || focused.disabled);
      // When the focused control is gone or disabled, the nearest place left is its toolbar group,
      // its section's title or the inspector's heading.
      const nearest = () => {
        const group = focused.closest("[role=group]");
        if (this.#root.contains(focused) && !focused.disabled) return focused;
        if (this.#root.contains(group)) return group;
        if (this.#root.contains(section)) return section.querySelector("summary");
        return inInspector ? this.#root.querySelector(".forma-workflow-editor__inspector > h2") : null;
      };
      const target = reply.focus ? this.#root.querySelector(`#${CSS.escape(reply.focus)}`) : lost ? nearest() : null;
      if (target) {
        target.focus({ preventScroll: !reply.focus });
        if (reply.focus) target.scrollIntoView({ block: "nearest", inline: "nearest" });
      }
    }
    for (const event of reply.events ?? []) {
      this.dispatchEvent(new CustomEvent(`forma-workflow-${event.type}`, { bubbles: true, detail: event }));
    }
  }

  // Another document may use the same object ids, so nothing typed for the last one may stay.
  #forgetInput() {
    // Put back first: a browser reports a change when a control with typing in it is removed.
    if (this.#typing) this.#typing.value = this.#typing.defaultValue;
    this.#typing = null;
    this.#root.querySelector(".forma-workflow-editor__inspector")?.remove();
  }

  #event(name, extra) { return this.#send({ type: "event", event: { name, ...extra } }); }

  #wire(root) {
    root.addEventListener("click", (e) => {
      if (this.#suppressClick) { this.#suppressClick = false; return; }
      const control = e.target.closest("[data-fw-event]");
      if (!control || !root.contains(control)) return;
      if (control.matches("input, select, textarea, form, option")) return;
      if (control.matches("button[disabled]")) return;
      if (control.tagName === "BUTTON" && control.type === "submit") return;
      e.preventDefault();
      this.#event(control.dataset.fwEvent, {
        key: control.dataset.fwKey, arg: control.dataset.fwArg, value: control.value ?? undefined,
        toggle: e.ctrlKey || e.metaKey || e.shiftKey, shift: e.shiftKey
      });
    });
    root.addEventListener("input", (e) => { this.#typing = e.target; });
    root.addEventListener("focusout", () => { this.#typing = null; });
    root.addEventListener("change", (e) => {
      this.#typing = null;
      const control = e.target.closest("input[data-fw-event], select[data-fw-event], textarea[data-fw-event]");
      if (!control) return;
      const value = control.type === "checkbox" ? String(control.checked) : control.value;
      const fields = control.dataset.fwType ? { type: control.dataset.fwType } : undefined;
      this.#event(control.dataset.fwEvent, { key: control.dataset.fwKey, arg: control.dataset.fwArg, value, fields });
    });
    root.addEventListener("submit", (e) => {
      const form = e.target.closest("form[data-fw-event]");
      if (!form) return;
      e.preventDefault();
      const fields = Object.fromEntries([...new FormData(form)].filter(([, v]) => typeof v === "string"));
      this.#event(form.dataset.fwEvent, { key: form.dataset.fwKey, fields })
        .then((reply) => { if (reply.events?.some((event) => event.type === "change")) form.reset(); });
    });
    root.addEventListener("keydown", (e) => {
      const control = e.target.closest("[data-fw-key]");
      if (!control || e.target.matches("input, select, textarea")) return;
      if (!["ArrowLeft", "ArrowRight", "ArrowUp", "ArrowDown", "Delete", "Backspace", "Escape"].includes(e.key)) return;
      if (e.key.startsWith("Arrow") && this.mode !== "edit") return;
      e.preventDefault();
      this.#event("key", { key: control.dataset.fwKey, value: e.key, shift: e.shiftKey });
    });
    this.#wireGestures(root);
  }

  // Pointer gestures preview with a CSS transform and send one event when released.
  #wireGestures(root) {
    let gesture = null;
    root.addEventListener("pointerdown", (e) => {
      const handle = e.target.closest("[data-fw-drag]");
      if (!handle || this.mode !== "edit" || e.button > 0) return;
      const kind = handle.dataset.fwDrag;
      const node = handle.closest("article") || handle;
      gesture = { kind, key: handle.dataset.fwKey, node, x: e.clientX, y: e.clientY, moved: false, pointer: e.pointerId };
      handle.setPointerCapture(e.pointerId);
      if (kind !== "move") e.preventDefault();
    });
    root.addEventListener("pointermove", (e) => {
      if (!gesture || e.pointerId !== gesture.pointer) return;
      const dx = e.clientX - gesture.x;
      const dy = e.clientY - gesture.y;
      if (!gesture.moved && Math.hypot(dx, dy) < 4) return;
      gesture.moved = true;
      if (gesture.kind === "move") gesture.node.style.translate = `${dx}px ${dy}px`;
      if (gesture.kind === "resize") gesture.node.style.outline = "2px dashed currentColor";
      if (gesture.kind === "connect") gesture.node.dataset.fwConnecting = "true";
    });
    const finish = (e) => {
      if (!gesture || e.pointerId !== gesture.pointer) return;
      const g = gesture;
      gesture = null;
      g.node.style.translate = "";
      g.node.style.outline = "";
      delete g.node.dataset.fwConnecting;
      if (!g.moved || e.type === "pointercancel") return;
      this.#suppressClick = true;
      const dx = Math.round(e.clientX - g.x);
      const dy = Math.round(e.clientY - g.y);
      if (g.kind === "move") this.#event("gesture-move", { key: g.key, value: `${dx} ${dy}` });
      if (g.kind === "resize") this.#event("gesture-resize", { key: g.key, value: `${dx} ${dy}` });
      if (g.kind === "connect") {
        const over = document.elementFromPoint(e.clientX, e.clientY)?.closest("article[data-fw-key]");
        if (over && root.contains(over)) this.#event("gesture-connect", { key: g.key, value: over.dataset.fwKey });
      }
    };
    root.addEventListener("pointerup", finish);
    root.addEventListener("pointercancel", finish);
  }
}

if (!customElements.get("forma-workflow")) customElements.define("forma-workflow", FormaWorkflowElement);
