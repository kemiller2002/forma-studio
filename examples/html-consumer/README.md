# HTML consumer proof

An ordinary static web project that uses HTML exported from Forma Studio. It
knows Forma (it installs Forma's public CSS) and nothing about Studio: no Studio
runtime, format, classes or script.

```text
Forma Studio -> design -> HTML export -> this project -> render
```

- `designs.forma-studio.json` holds the reference designs. They were authored
  through Studio's command core (`src/engine/FormaStudio.Engine/Designs.fs`):
  a normal application composition, a responsive composition and a page with
  an embedded workflow.
- `site/*.html` are complete-document exports: application, responsive,
  workflow, branded (the application page with the Example Harbor brand),
  echelon (the application page with the Echelon brand, which the project
  serves from the installed `@echelon-foundry/echelon-theme`) and a workflow
  file exported directly.
- `content/*.fragment.html` are fragment exports. The project's own
  `build.mjs` inserts them into its `layout.html`, as any site would include
  markup.

Regenerate with `node scripts/export-reference-html.mjs`. Check determinism
with `node scripts/export-reference-html.mjs --check`. Build the site with
`npm run html:consumer`. `npm run html:presentation` builds it and runs Forma's
presentation checker with `forma.policy.json`, which names the stylesheets the
site may load. Tests are in `tests/browser/html-consumer.spec.mjs`.
