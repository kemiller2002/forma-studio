/// Portable workflows in Studio (REQUIREMENTS.md "Portable workflows and
/// embeddable designer") and standards-based HTML export.
module WorkflowStudioTests

open System.IO
open System.Text.RegularExpressions
open Harness
open FormaStudio.Engine

module FW = Forma.Workflow.Validation

let private repo =
    let rec up (d: DirectoryInfo | null) =
        match d with
        | null -> failwith "repository root not found"
        | d when File.Exists(Path.Combine(d.FullName, "REQUIREMENTS.md")) -> d.FullName
        | d -> up d.Parent
    up (DirectoryInfo(System.AppContext.BaseDirectory))

let private fixture name = File.ReadAllText(Path.Combine(repo, "vendor", "forma", "workflow", "fixtures", name + ".forma-workflow.json"))
let private parse (t: string) = match Forma.Workflow.Json.parse t with Ok j -> j | Error e -> fail e
let private field name j = Forma.Workflow.Json.field name j

/// Sends one host-protocol message to the public Forma component engine, as
/// Studio's transport (StudioWorkflowInterop) does.
let private send (sessions: Forma.Workflow.Sessions) (fields: (string * Forma.Workflow.Json) list) =
    let message =
        Forma.Workflow.Json.compact (
            Forma.Workflow.Json.Object(
                [ "protocol", Forma.Workflow.Json.String Forma.Workflow.Embed.protocol; "instance", Forma.Workflow.Json.String "studio" ] @ fields
            )
        )
    let next, reply = Forma.Workflow.EmbedHost.dispatch Forma.Workflow.RenderOptions.defaults message sessions
    next, parse reply

let private changedDocument (reply: Forma.Workflow.Json) =
    match field "events" reply with
    | Some(Forma.Workflow.Json.Array events) ->
        events
        |> List.tryPick (fun e ->
            match field "type" e, field "workflow" e with
            | Some(Forma.Workflow.Json.String "change"), Some w -> Some(Forma.Workflow.Json.serialize w)
            | _ -> None)
    | _ -> None

let private str s = Forma.Workflow.Json.String s

let all =
    [ test "An externally produced workflow opens as a first-class document and keeps everything Studio does not understand" (fun () ->
          let text = fixture "extensions"
          let lib, entry = match WorkflowLibrary.openText text WorkflowLibrary.empty with Ok x -> x | Error e -> fail e
          equal "extensions" entry.Id "id"
          equal "supported-with-preserved-extensions" entry.Class "class"
          expect (Forma.Workflow.Json.equivalent (parse text) (parse entry.Text)) "nothing lost on open"
          equal (Some "extensions") lib.Current "current")

      test "A semantically invalid workflow still opens with its findings, without deleting data" (fun () ->
          let broken = (fixture "multi-step").Replace("\"node\": \"ship\"", "\"node\": \"ghost\"")
          let _, entry = match WorkflowLibrary.openText broken WorkflowLibrary.empty with Ok x -> x | Error e -> fail e
          equal "semantically-invalid" entry.Class "class"
          expect (entry.Text.Contains "ghost") "dangling reference kept for repair")

      test "Non-workflow input is refused with Forma's reason" (fun () ->
          match WorkflowLibrary.openText "{\"format\":\"bpmn\"}" WorkflowLibrary.empty with
          | Error message -> expect (message.Contains "structurally-invalid") message
          | Ok _ -> fail "accepted")

      test "Lifecycle: external producer, Forma validation, Studio open, Studio edit, save, external consumer" (fun () ->
          // External producer: a document written from the schema alone.
          let produced = fixture "node-metadata"
          equal true (FW.isValid (FW.load produced)) "Forma validation"
          // Studio opens it and shows it in the public component (Studio's transport path).
          let lib, opened = match WorkflowLibrary.openText produced WorkflowLibrary.empty with Ok x -> x | Error e -> fail e
          let sessions, _ = send Forma.Workflow.EmbedHost.empty [ "type", str "init"; "mode", str "edit"; "document", str opened.Text ]
          // Studio edit: rename a step, add a step, connect it, set metadata, arrange.
          let commands =
              [ Forma.Workflow.Json.Object [ "name", str "setLabel"; "object", str "node:qualify"; "value", str "Qualification test (rev B)" ]
                Forma.Workflow.Json.Object [ "name", str "addNode"; "kind", str "task"; "label", str "Safety sign-off" ]
                Forma.Workflow.Json.Object [ "name", str "connect"; "source", str "qualify"; "target", str "task-1" ]
                Forma.Workflow.Json.Object [ "name", str "setMetadata"; "object", str "node:release"; "key", str "approvedBy"; "value", str "Flight director" ]
                Forma.Workflow.Json.Object [ "name", str "autoLayout" ] ]
          let lib, _ =
              commands
              |> List.fold
                  (fun (lib, sessions) cmd ->
                      let sessions, reply = send sessions [ "type", str "command"; "command", cmd ]
                      match changedDocument reply with
                      | Some doc -> (match WorkflowLibrary.adoptChange doc lib with Ok(l, _) -> l | Error e -> fail e), sessions
                      | None -> fail (Forma.Workflow.Json.compact reply))
                  (lib, sessions)
          // Save and reopen (Studio's persisted form), then hand the file to a consumer.
          let restored = match WorkflowLibrary.ofStorage (WorkflowLibrary.toStorage lib) WorkflowLibrary.empty with Ok l -> l | Error e -> fail e
          let saved = parse (WorkflowLibrary.current restored).Value.Text
          let original = parse produced
          // External consumer: ids, semantics, metadata, references and extensions survived.
          let nodes j = match field "nodes" j with Some(Forma.Workflow.Json.Array ns) -> ns | _ -> []
          let byId j = nodes j |> List.map (fun n -> (match field "id" n with Some(Forma.Workflow.Json.String s) -> s | _ -> ""), n) |> Map.ofList
          let before, after = byId original, byId saved
          for KeyValue(id, n) in before do
              expect (after.ContainsKey id) $"node {id} kept"
              for key in [ "kind"; "references" ] do
                  equal (field key n) (field key after[id]) $"{id}.{key}"
          equal (field "metadata" before["build"]) (field "metadata" after["build"]) "unknown metadata kept exactly"
          equal (field "metadata" original) (field "metadata" saved) "workflow metadata kept"
          expect (after["release"] |> field "metadata" |> Option.exists (fun m -> field "approvedBy" m = Some(str "Flight director"))) "edit kept"
          equal (Some(str "Qualification test (rev B)")) (field "label" after["qualify"]) "rename kept"
          expect (after.ContainsKey "task-1") "added step kept")

      test "Extensions survive a Studio edit session unchanged" (fun () ->
          let text = fixture "extensions"
          let sessions, _ = send Forma.Workflow.EmbedHost.empty [ "type", str "init"; "mode", str "edit"; "document", str text ]
          let _, reply = send sessions [ "type", str "command"; "command", Forma.Workflow.Json.Object [ "name", str "setLabel"; "object", str "node:approve"; "value", str "Approved by range" ] ]
          let doc = parse (changedDocument reply).Value
          equal (field "extensions" (parse text)) (field "extensions" doc) "workflow extensions"
          let nodeExt j = match field "nodes" j with Some(Forma.Workflow.Json.Array ns) -> ns |> List.map (field "extensions") | _ -> []
          equal (nodeExt (parse text)) (nodeExt doc) "node extensions")

      test "The workflow library persists documents themselves under the Forma file convention" (fun () ->
          let lib = [ "minimal"; "swimlanes" ] |> List.fold (fun l n -> match WorkflowLibrary.openText (fixture n) l with Ok(x, _) -> x | Error e -> fail e) WorkflowLibrary.empty
          let restored = match WorkflowLibrary.ofStorage (WorkflowLibrary.toStorage lib) WorkflowLibrary.empty with Ok l -> l | Error e -> fail e
          equal (lib.Entries |> List.map _.Text) (restored.Entries |> List.map _.Text) "documents"
          equal "swimlanes.forma-workflow.json" (WorkflowLibrary.fileName restored.Entries[1]) "file name")

      test "Opening and switching documents asks the component to load; adopting its change does not" (fun () ->
          let lib, _ = match WorkflowLibrary.openText (fixture "minimal") WorkflowLibrary.empty with Ok x -> x | Error e -> fail e
          let changed, _ = match WorkflowLibrary.adoptChange ((fixture "minimal").Replace("\"Start\"", "\"Begin\"")) lib with Ok x -> x | Error e -> fail e
          equal lib.Revision changed.Revision "no reload for the component's own change"
          let switched = (WorkflowLibrary.select "minimal" changed).Value
          expect (switched.Revision > changed.Revision) "reload when switching") ]

let private designs () =
    match Designs.project "branching" with
    | Ok p -> p
    | Error findings -> fail (sprintf "%A" findings)

let private workflowLibrary () =
    match WorkflowLibrary.openText (fixture "branching") WorkflowLibrary.empty with
    | Ok(l, _) -> l
    | Error e -> fail e

let private publicClasses =
    lazy
        ([ "tokens.css"; "foundations.css"; "components.css" ] |> List.map (fun f -> File.ReadAllText(Path.Combine(repo, "vendor", "forma", f))) |> String.concat "\n")

let private pageOf (p: Project) id = p.Pages |> List.find (fun pg -> Id.value pg.Id = id)

let exportTests =
    [ test "Workflow export runs Forma's layout check: authored geometry that cannot hold its text is reported, fixtures are clean" (fun () ->
          let cramped =
              (fixture "minimal")
              |> parse
              |> function
                  | Forma.Workflow.Json.Object fields ->
                      let label = String.replicate 4 "Counter interrupts from the rendezvous radar stole computer capacity. "
                      let squeeze =
                          function
                          | Forma.Workflow.Json.Object node -> Forma.Workflow.Json.Object((node |> List.filter (fun (k, _) -> k <> "label" && k <> "layout")) @ [ "label", str label; "layout", Forma.Workflow.Json.Object [ "width", Forma.Workflow.Json.number 120.0; "height", Forma.Workflow.Json.number 48.0 ] ])
                          | other -> other
                      fields |> List.map (fun (k, v) -> match k, v with "nodes", Forma.Workflow.Json.Array ns -> k, Forma.Workflow.Json.Array(List.map squeeze ns) | _ -> k, v) |> Forma.Workflow.Json.Object
                  | other -> other
              |> Forma.Workflow.Json.serialize
          let _, entry = match WorkflowLibrary.openText cramped WorkflowLibrary.empty with Ok x -> x | Error e -> fail e
          let issues = HtmlExport.layoutIssues entry
          expect (issues |> List.exists (fun i -> i.EndsWith "(layout.node.too-small)")) (sprintf "too-small reported: %A" issues)
          expect (HtmlExport.layoutNote issues |> List.exactlyOne |> fun note -> note.StartsWith $"Forma's layout check found {issues.Length} issue(s): ") "the export summary names the issues"
          equal [] (HtmlExport.layoutNote []) "a clean layout adds no note"
          for name in [ "minimal"; "multi-step"; "branching" ] do
              let _, clean = match WorkflowLibrary.openText (fixture name) WorkflowLibrary.empty with Ok x -> x | Error e -> fail e
              expect (HtmlExport.layoutIssues clean).IsEmpty (sprintf "%s: %A" name (HtmlExport.layoutIssues clean)))

      test "HTML export is deterministic for the same design and options" (fun () ->
          let p, lib = designs (), workflowLibrary ()
          for id in [ "application"; "responsive"; "workflow" ] do
              for opts in [ HtmlExport.defaults; { HtmlExport.defaults with Target = HtmlDocument; Brand = Some "example-harbor" } ] do
                  equal (HtmlExport.page opts lib (pageOf p id)).Html (HtmlExport.page opts lib (pageOf (designs ()) id)).Html id)

      test "Static designs export as HTML and CSS only, with public Forma classes and nothing from Studio" (fun () ->
          let p, lib = designs (), workflowLibrary ()
          for id in [ "application"; "responsive"; "workflow" ] do
              let html = (HtmlExport.page { HtmlExport.defaults with Target = HtmlDocument } lib (pageOf p id)).Html
              expect (not (html.Contains "<script")) $"{id}: script"
              expect (not (Regex.IsMatch(html, "\\son[a-z]+=", RegexOptions.IgnoreCase))) $"{id}: handler"
              expect (not (html.ToLowerInvariant().Contains "studio")) $"{id}: Studio reference"
              for m in Regex.Matches(html, "class=\"([^\"]+)\"") do
                  for c in m.Groups[1].Value.Split ' ' do
                      expect (c.StartsWith "forma-") $"{id}: non-Forma class {c}"
                      // Public pattern markup may name a part Forma does not style (forma:patterns/metric-card.html).
                      let patternOnly = set [ "forma-metric-card__context" ]
                      expect (patternOnly.Contains c || Regex.IsMatch(publicClasses.Value, "\\." + Regex.Escape c + "(?![a-zA-Z0-9_-])")) $"{id}: {c} is not public Forma CSS")

      test "Fragments declare their assets; documents are complete and link exactly the declared assets" (fun () ->
          let p, lib = designs (), workflowLibrary ()
          let fragment = HtmlExport.page HtmlExport.defaults lib (pageOf p "application")
          expect (fragment.Html.StartsWith "<!-- Requires @echelon-foundry/design-system@2.2.0/tokens.css") fragment.Html
          let doc = HtmlExport.page { HtmlExport.defaults with Target = HtmlDocument; FormaBase = "/assets/forma/"; Brand = Some "example-harbor" } lib (pageOf p "application")
          for part in [ "<!doctype html>"; "<html lang=\"en\" data-forma-brand=\"example-harbor\">"; "<meta charset=\"utf-8\">"; "<meta name=\"viewport\""; "<title>Crew scheduling</title>"; "<main>"
                        "href=\"/assets/forma/components.css\""; "href=\"/assets/forma/brands/example-harbor.css\"" ] do
              expect (doc.Html.Contains part) part
          equal 5 doc.Dependencies.Length "dependencies"
          equal 3 fragment.Dependencies.Length "a fragment has no page frame, so it needs no stylesheet for one")

      test "A static alert is a div with role=status, as Forma's own pattern has it" (fun () ->
          let p, lib = designs (), workflowLibrary ()
          let html = (HtmlExport.page HtmlExport.defaults lib (pageOf p "application")).Html
          expect (html.Contains "<div class=\"forma-alert\" role=\"status\">") "div"
          expect (not (html.Contains "<aside")) "no aside")

      test "Documents hold Forma's page frame and link the stylesheet that defines it; fragments gain neither" (fun () ->
          let p, lib = designs (), workflowLibrary ()
          let entry = (WorkflowLibrary.current lib).Value
          let workflow opts = match HtmlExport.workflow opts entry with Ok r -> r | Error e -> fail e
          let exports target =
              let opts = { HtmlExport.defaults with Target = target; FormaBase = "f/" }
              let echelon = { opts with Brand = Some "echelon" }
              ([ "application"; "responsive"; "workflow" ] |> List.map (fun id -> id, HtmlExport.page opts lib (pageOf p id)))
              @ [ "component", (HtmlExport.componentTree opts lib (pageOf p "application") (Samples.idOf "app-form")).Value
                  "static workflow", workflow opts
                  "static workflow, Echelon", workflow echelon
                  "interactive workflow, Echelon", workflow { echelon with InteractiveWorkflow = true } ]
          for name, doc in exports HtmlDocument do
              let width = if name.Contains "workflow" then " data-forma-width=\"wide\"" else ""
              expect (Regex.IsMatch(doc.Html, $"<main>\\s*<div class=\"forma-container\"{width}>")) $"{name}: main holds the frame, wide around a workflow figure"
              expect (doc.Html.Contains "<link rel=\"stylesheet\" href=\"f/marketing.css\">") $"{name}: the stylesheet that defines .forma-container"
          for name, fragment in exports HtmlFragment do
              expect (not (fragment.Html.Contains "forma-container")) $"{name}: a fragment brings no frame"
              expect (not (fragment.Html.Contains "marketing.css")) $"{name}: or stylesheet for one")

      test "Buttons are exported without an invented action, and the export says which ones the project must wire" (fun () ->
          let p, lib = designs (), workflowLibrary ()
          let result = HtmlExport.page HtmlExport.defaults lib (pageOf p "application")
          expect (result.Html.Contains "<button type=\"submit\">Request session</button>") "the button as designed"
          expect (not (result.Html.Contains "<form") && not (result.Html.Contains "data-event")) "no form or action is invented"
          equal 1 result.Notes.Length "one note"
          expect (result.Notes.Head.Contains "\"Request session\"") result.Notes.Head
          equal [] result.Omitted "nothing was left out"
          equal [] (HtmlExport.page HtmlExport.defaults lib (pageOf p "workflow")).Notes "no button, no note")

      test "Accessibility semantics survive export: labels, descriptions, headings, landmarks and names" (fun () ->
          let p, lib = designs (), workflowLibrary ()
          let html = (HtmlExport.page HtmlExport.defaults lib (pageOf p "application")).Html
          expect (html.Contains "<label class=\"forma-field__label\" for=\"field-app-email\">Work email</label>") "label"
          expect (html.Contains "aria-describedby=\"field-app-email-description\"") "description"
          expect (html.Contains "<h1>Crew scheduling</h1>") "heading"
          expect (html.Contains "aria-labelledby=\"surface-app-form\"") "named section"
          let wf = (HtmlExport.page HtmlExport.defaults lib (pageOf p "workflow")).Html
          expect (wf.Contains "class=\"forma-diagram__relations\"") "workflow relationships in text")

      test "Authored values are escaped and unsafe links are not emitted" (fun () ->
          let p = designs ()
          let pageId = (pageOf p "application").Id
          let evil = "<script>alert(1)</script>"
          let commands =
              [ Layout(SetComponentContent(pageId, Samples.idOf "app-title", "text", evil))
                Layout(SetComponentContent(pageId, Samples.idOf "app-help", "href", "javascript:alert(1)")) ]
          let session = commands |> List.fold (fun s c -> s |> Result.bind (Editor.dispatch c)) (Ok(Editor.start p))
          let edited = match session with Ok s -> s.Project | Error f -> fail (sprintf "%A" f)
          let result = HtmlExport.page HtmlExport.defaults WorkflowLibrary.empty (pageOf edited "application")
          expect (not (result.Html.Contains "<script>")) "escaped"
          expect (result.Html.Contains "&lt;script&gt;") "text kept"
          expect (not (result.Html.Contains "javascript:")) "link dropped"
          expect (not result.Omitted.IsEmpty) "reported")

      test "A workflow exports through Forma's renderer, identical to Forma's own output" (fun () ->
          let lib = workflowLibrary ()
          let entry = (WorkflowLibrary.current lib).Value
          let studio = match HtmlExport.workflow HtmlExport.defaults entry with Ok r -> r.Html | Error e -> fail e
          let w = (FW.load entry.Text).Workflow.Value
          equal (Forma.Workflow.WorkflowDocument.fragment Forma.Workflow.DocumentOptions.defaults w).Html studio "same markup")

      test "Content without a public Forma contract is reported, never faked" (fun () ->
          let p = designs ()
          let page = pageOf p "workflow"
          let result = HtmlExport.page HtmlExport.defaults WorkflowLibrary.empty page
          expect (result.Omitted |> List.exists (fun o -> o.Contains "not open")) "missing workflow reported") ]

let interactiveTests =
    [ test "Interactive workflow export is opt-in, uses only the public runtime and declares it" (fun () ->
          let lib = workflowLibrary ()
          let entry = (WorkflowLibrary.current lib).Value
          let staticHtml = match HtmlExport.workflow HtmlExport.defaults entry with Ok r -> r | Error e -> fail e
          expect (not (staticHtml.Html.Contains "<script")) "static by default"
          let interactive = match HtmlExport.workflow { HtmlExport.defaults with InteractiveWorkflow = true; Target = HtmlDocument } entry with Ok r -> r | Error e -> fail e
          expect (interactive.Html.Contains "<forma-workflow mode=\"view\"") "public element"
          expect (interactive.Dependencies |> List.exists (function Forma.Workflow.RuntimeModule(p, _, _) -> p = "@echelon-foundry/forma-workflow" | _ -> false)) "declared runtime"
          expect (not (System.Text.RegularExpressions.Regex.IsMatch(interactive.Html, "studio-|studio\\.css|forma-studio/", System.Text.RegularExpressions.RegexOptions.IgnoreCase))) "no Studio asset or class") ]

let componentTests =
    [ test "A component hierarchy exports on its own, with its children and nothing else" (fun () ->
          let p = designs ()
          let page = pageOf p "application"
          let result = (HtmlExport.componentTree HtmlExport.defaults WorkflowLibrary.empty page (Samples.idOf "app-form")).Value
          expect (result.Html.Contains "<section class=\"forma-surface forma-stack\" aria-labelledby=\"surface-app-form\">") "root"
          expect (result.Html.Contains "field-app-email") "children"
          expect (not (result.Html.Contains "Crew scheduling</h1>")) "siblings excluded") ]

/// The Echelon export brand (Forma 1.x is brand-neutral, BNR-001): the released
/// @echelon-foundry/echelon-theme after Forma, never Forma's brands/echelon.css.
let echelonTests =
    let theme = [ "echelon.css"; "echelon-fonts.css"; "echelon-app.css" ]
    let hrefs (html: string) = [ for m in Regex.Matches(html, "<link rel=\"stylesheet\" href=\"([^\"]+)\">") -> m.Groups[1].Value ]
    let echelon = { HtmlExport.defaults with Brand = Some "echelon" }
    [ test "The Echelon brand links the theme after Forma, in the theme's order, with data-forma-brand" (fun () ->
          let p, lib = designs (), workflowLibrary ()
          let doc = HtmlExport.page { echelon with Target = HtmlDocument; FormaBase = "/assets/forma/"; ThemeBase = "/assets/echelon-theme/" } lib (pageOf p "application")
          expect (doc.Html.Contains "<html lang=\"en\" data-forma-brand=\"echelon\">") "brand attribute"
          let expected = ([ "tokens.css"; "foundations.css"; "components.css"; "marketing.css" ] |> List.map ((+) "/assets/forma/")) @ (theme |> List.map ((+) "/assets/echelon-theme/"))
          equal expected (hrefs doc.Html) "Forma, then the theme in its documented order"
          expect (not (doc.Html.Contains "brands/echelon.css")) "Forma 1.x ships no brands/echelon.css"
          let declared = theme |> List.map (fun path -> Forma.Workflow.Stylesheet("@echelon-foundry/echelon-theme", "1.1.0", path))
          equal declared (doc.Dependencies |> List.skip 4) "declared at the pinned release")

      test "Without a theme base the document links the installed package; a fragment declares it" (fun () ->
          let p, lib = designs (), workflowLibrary ()
          let doc = HtmlExport.page { echelon with Target = HtmlDocument } lib (pageOf p "application")
          expect (doc.Html.Contains "href=\"node_modules/@echelon-foundry/echelon-theme/dist/echelon.css\"") doc.Html
          let fragment = HtmlExport.page echelon lib (pageOf p "application")
          expect (fragment.Html.StartsWith "<!-- Requires @echelon-foundry/design-system@") "Forma first"
          expect (fragment.Html.Contains "@echelon-foundry/echelon-theme@1.1.0/echelon.css, @echelon-foundry/echelon-theme@1.1.0/echelon-fonts.css, @echelon-foundry/echelon-theme@1.1.0/echelon-app.css -->") (fragment.Html.Split('\n').[0]))

      test "Branding changes only the head: the Echelon document's body equals the unbranded one" (fun () ->
          let p, lib = designs (), workflowLibrary ()
          let body (html: string) = html.Substring(html.IndexOf "<body>")
          let plain = HtmlExport.page { HtmlExport.defaults with Target = HtmlDocument } lib (pageOf p "application")
          let branded = HtmlExport.page { echelon with Target = HtmlDocument } lib (pageOf p "application")
          equal (body plain.Html) (body branded.Html) "same markup")

      test "A static workflow export carries the Echelon theme; the figure is Forma's" (fun () ->
          let entry = (WorkflowLibrary.current (workflowLibrary ())).Value
          let doc = match HtmlExport.workflow { echelon with Target = HtmlDocument; FormaBase = "f/"; ThemeBase = "t/" } entry with Ok r -> r | Error e -> fail e
          expect (Regex.IsMatch(doc.Html, "<html lang=\"[a-z-]+\" data-forma-brand=\"echelon\">")) "brand attribute"
          equal ([ "f/tokens.css"; "f/foundations.css"; "f/components.css"; "f/marketing.css" ] @ (theme |> List.map ((+) "t/"))) (hrefs doc.Html) "links"
          let w = (FW.load entry.Text).Workflow.Value
          let figure = Forma.Workflow.Markup.renderAll [ Forma.Workflow.Render.figure Forma.Workflow.RenderOptions.defaults w ]
          expect (doc.Html.Replace("\n", "").Replace(" ", "").Contains(figure.Replace("\n", "").Replace(" ", ""))) "Forma's figure")

      test "An interactive workflow export with Echelon: the theme after Forma and before the public runtime" (fun () ->
          let entry = (WorkflowLibrary.current (workflowLibrary ())).Value
          let opts = { echelon with InteractiveWorkflow = true; Target = HtmlDocument; FormaBase = "f/"; ThemeBase = "t/"; WorkflowRuntimeBase = "r/" }
          let doc = match HtmlExport.workflow opts entry with Ok r -> r | Error e -> fail e
          expect (doc.Html.Contains "data-forma-brand=\"echelon\"") "brand attribute"
          equal ([ "f/tokens.css"; "f/foundations.css"; "f/components.css"; "f/marketing.css" ] @ (theme |> List.map ((+) "t/")) @ [ "r/forma-workflow.css" ]) (hrefs doc.Html) "links"
          expect (doc.Html.Contains "<script type=\"module\" src=\"r/forma-workflow.js\"></script>") "the public runtime"
          expect (doc.Html.Contains "<forma-workflow mode=\"view\"") "the public element"
          expect (not (doc.Html.Contains "brands/echelon.css")) "no Forma brand file"
          // The fragment is Forma's own interactive fragment, with the theme added to its declaration.
          let fragment = match HtmlExport.workflow { opts with Target = HtmlFragment } entry with Ok r -> r | Error e -> fail e
          let w = (FW.load entry.Text).Workflow.Value
          let forma = Forma.Workflow.WorkflowDocument.fragment { Forma.Workflow.DocumentOptions.defaults with FormaBase = "f/"; Interactivity = Forma.Workflow.InteractiveOutput(Forma.Workflow.ViewMode, "r/") } w
          let afterComment (html: string) = html.Substring(html.IndexOf "-->")
          equal (afterComment forma.Html) (afterComment fragment.Html) "same interactive markup"
          equal 8 fragment.Dependencies.Length "Forma 3, the theme 3, the runtime stylesheet and module")

      test "Other brands still load Forma's brands/<id>.css" (fun () ->
          let p, lib = designs (), workflowLibrary ()
          let doc = HtmlExport.page { HtmlExport.defaults with Target = HtmlDocument; FormaBase = "f/"; Brand = Some "example-harbor" } lib (pageOf p "application")
          equal [ "f/tokens.css"; "f/foundations.css"; "f/components.css"; "f/marketing.css"; "f/brands/example-harbor.css" ] (hrefs doc.Html) "links")

      test "The engine's Echelon theme release is the one Studio pins and verifies" (fun () ->
          let manifest = Forma.Workflow.Json.parse (File.ReadAllText(Path.Combine(repo, "vendor", "echelon-theme", "MANIFEST.json")))
          let str name = match manifest |> Result.toOption |> Option.bind (field name) with Some(Forma.Workflow.Json.String s) -> s | _ -> fail $"manifest {name}"
          equal (str "package") EchelonTheme.packageName "package"
          equal (str "version") EchelonTheme.version "version"
          let pkg = File.ReadAllText(Path.Combine(repo, "package.json"))
          expect (pkg.Contains $"\"{EchelonTheme.packageName}\": \"https://github.com/kemiller2002/echelon-design-system/releases/download/v{EchelonTheme.version}/") "package.json pins the same release") ]
