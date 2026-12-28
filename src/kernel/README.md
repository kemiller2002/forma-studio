# Forma Studio browser boundary

This directory is the browser-mechanism side of the Limen boundary.

It is intentionally small. It may contain the wiring required to:

- start the Limen BrowserKernel;
- transport serializable messages to/from the F# WebAssembly engine;
- perform browser capabilities through Limen;
- host editor-only DOM integration that contains no application meaning.

It MUST NOT decide project legality, component legality, navigation semantics,
validation outcomes, undo/redo behavior, or other Studio domain decisions.

Forma owns the rendered presentation contracts. The F# engine owns application
authority. Limen carries data across this threshold.

## Flow editor (kemiller2002/forma-studio#11)

`index.html` is the Flow editor page, built from public Forma classes and
Limen `data-*` bindings. `main.js` starts the Limen `BrowserKernel` with
`transport.js`, which carries messages to the F# engine compiled to .NET
WebAssembly (`src/wasm/FormaStudio.Wasm`). That C# file only marshals messages;
every decision is in the F# engine (`EditorApp.fs` dispatches typed events to
the `Interaction.*.fs` update functions).

`editor-events.js` is generated from the F# `EditorEvent` union, the single
source of event names. Kernel scripts emit events through it rather than string
literals, and every `data-event` in `index.html` must name one of its events;
the engine test suite checks both (`EditorEventContractTests.fs`). Regenerate it
with `FORMA_STUDIO_UPDATE_GENERATED=1 npm run engine:test`.

`gestures.js` is the one piece of editor-only DOM integration. A pointer drag
previews with a CSS translate and emits a single `gesture-move` semantic event
when released. Forma makes nodes of an editable diagram
(`data-forma-editing`) not text-selectable: a selection left by one drag would turn the next drag into a native text drag, which
cancels the pointer before the move commits. Arrow keys on a focused item emit the same event. The canonical
project changes only through that one engine command.

The editor has no styles of its own. `index.html` uses only Forma classes: the
application shell, toolbar, item list, workspace shell, key-value list and the
diagram editing parts (selection, resize and endpoint handles, alignment
guides). A missing piece is added to Forma, not here.

The Layout surface lists the page's components and edits the selected one in a
panel beside the list. The two are separate because a Limen list row holds only
simple values, so a row cannot repeat its own list of fields. The panel's
buttons carry no key; the engine applies them to the selected component.

The canvas binds no inline style: Limen 0.7.0 refuses `data-bind-style`
(limen#18, Limen `docs/29-binding-security.md`). The engine projects geometry
and colors as the `data-forma-diagram-*` attributes Forma reads. A color is
either a `#rrggbb` literal or `var(--forma-…)`, so a token stays a token and
themes and brands still apply. A browser reads them with typed `attr()`. The
suite passes in Chromium 158, Firefox 155 and WebKit 26.6; an older browser
without it shows the notice at the top of the page (`main.js`), because every
item would sit in one corner.

`focus.js` keeps the keyboard's place. When a command takes its own button away
("Remove", "Done"), it moves focus to the closest named region that is left, never
to another command. It knows nothing of what the command did. Limen has no focus
support; if it gains one, this file goes.

`npm run editor:presentation` checks the built page with Forma's own checker
under `forma.policy.json`, which pins the Forma release and every stylesheet by
SHA-256. Its findings must be exactly the ones listed, each with its reason, in
`forma.known.json`. After a Forma upgrade, build and run `npm run forma:pin`,
and review the change.

Build and test:

```bash
npm run app:build   # dotnet publish + assemble app-dist/
npm run app:test    # Playwright (Chromium)
```
