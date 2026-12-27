namespace FormaStudio.Engine

/// What to produce.
type HtmlTarget =
    /// Markup to insert into an existing page, with a leading comment declaring its assets.
    | HtmlFragment
    /// A complete document that opens as ordinary HTML with the declared public assets.
    | HtmlDocument

/// The Echelon brand for Forma 1.x. Forma 1.0 became brand-neutral (BNR-001) and
/// no longer ships brands/echelon.css; the brand is the public, released
/// @echelon-foundry/echelon-theme package, loaded after Forma's stylesheets.
[<RequireQualifiedAccess>]
module EchelonTheme =
    /// The brand id: the export choice, and the value of data-forma-brand.
    let brand = "echelon"
    let packageName = "@echelon-foundry/echelon-theme"
    /// The pinned release (package.json, capabilities.lock.json, vendor/echelon-theme).
    let version = "1.1.0"
    /// The theme's stylesheets in its documented load order, after Forma's.
    /// echelon-fonts.css loads the self-hosted fonts beside it (fonts/*.woff2).
    let stylesheets = [ "echelon.css"; "echelon-fonts.css"; "echelon-app.css" ]
    /// Where a consuming project that installed the package serves its dist files.
    let defaultBase = "node_modules/@echelon-foundry/echelon-theme/dist/"
    let dependencies = stylesheets |> List.map (fun path -> Forma.Workflow.Stylesheet(packageName, version, path))

type HtmlExportOptions =
    { Target: HtmlTarget
      /// Where the consuming project serves Forma's dist files.
      FormaBase: string
      /// Optional public brand, as data-forma-brand: a Forma brand (Forma's brands/<id>.css),
      /// or "echelon", which loads @echelon-foundry/echelon-theme (EchelonTheme).
      Brand: string option
      /// Where the consuming project serves @echelon-foundry/echelon-theme's dist files
      /// (used only with the Echelon brand).
      ThemeBase: string
      Theme: string option
      Language: string
      /// For workflows only: wrap the static figure in the public <forma-workflow>
      /// element (read-only view) and declare its runtime. Off by default: static stays static.
      InteractiveWorkflow: bool
      /// Where the consuming project serves @echelon-foundry/forma-workflow's dist files.
      WorkflowRuntimeBase: string
      /// The pinned Forma release's verified icon collection, or None when that
      /// release has none. Icons are inlined from it; nothing is fetched or invented.
      Icons: IconCatalog option }

type HtmlExportResult =
    { Html: string
      Dependencies: Forma.Workflow.Dependency list
      /// Design content that has no public Forma contract and was left out.
      Omitted: string list
      /// What the export contains but the consuming project must still supply.
      Notes: string list }

/// Standards-based HTML export (REQUIREMENTS.md "Standards-based HTML design
/// export", EHA-080..084). Each Studio component maps to its public Forma
/// markup; workflows are rendered by Forma itself. Output is deterministic,
/// contains no script and no Studio class, id or runtime, and escapes every
/// authored value (it is built with Forma's escaping Markup tree).
[<RequireQualifiedAccess>]
module HtmlExport =
    open Forma.Workflow

    let defaults =
        { Target = HtmlFragment
          FormaBase = "node_modules/@echelon-foundry/design-system/dist/"
          Brand = None
          ThemeBase = EchelonTheme.defaultBase
          Theme = None
          Language = "en"
          InteractiveWorkflow = false
          WorkflowRuntimeBase = "node_modules/@echelon-foundry/forma-workflow/dist/"
          Icons = None }

    let private el = Markup.el
    let private text = Markup.text

    let private content (key: string) (node: ComponentNode) =
        match node.Content |> Map.tryFind key with
        | Some(JString s) -> Some s
        | _ -> None

    let private property (key: string) (node: ComponentNode) = node.Properties |> Map.tryFind key

    let private children (node: ComponentNode) = node.Slots |> Map.tryFind "children" |> Option.defaultValue []

    let private nodeId (node: ComponentNode) = Id.value node.Id

    /// The icon to place in a component (its `icon` property), as the release's own decorative inline
    /// SVG (stamped with its Forma version), or why the stored icon was not exported.
    /// The document keeps the icon in every case (Forma ICON-013, ICON-014).
    let private iconOf (icons: IconCatalog option) (node: ComponentNode) : Markup list * string list =
        let keep why = [], [ $"{nodeId node}: {why}; the document keeps it" ]
        match ProjectOps.componentIcon node, icons with
        | None, _ -> [], []
        | Some(MalformedIcon _), _ -> keep "the stored icon is not a valid Forma icon name, so it was not exported"
        | Some(NamedIcon _), _ when not (Components.supportsIcon node.Component) -> keep $"a {node.Component} has no place for an icon, so its icon was not exported"
        | Some(NamedIcon _), _ when node.Component = "workflow" -> keep "Forma's workflow figure has no place for an inline icon, so its icon was not exported"
        | Some(NamedIcon name), None -> keep $"icon \"{IconName.value name}\" was not exported because the pinned Forma release has no icon collection"
        | Some(NamedIcon name), Some catalog ->
            match IconCatalog.artwork name catalog with
            | Some markup -> [ markup ], []
            | None -> keep $"icon \"{IconName.value name}\" is not in Forma {catalog.FormaVersion}'s icon collection, so it was not exported"

    /// The element a declared alignment group measures for one child: a field's
    /// control (not its label), otherwise the child's own root element.
    let rec private peerMark (group: string) (markup: Markup) =
        let add attrs = attrs @ [ "data-uli-align-peer", group ]
        match markup with
        | Element(name, attrs, children) when attrs |> List.contains ("class", "forma-field") ->
            let control = children |> List.tryFindIndex (function Element("input", _, _) -> true | _ -> false)
            match control with
            | Some i -> Element(name, attrs, children |> List.mapi (fun j c -> match c with Element(n, a, k) when i = j -> Element(n, add a, k) | other -> other))
            | None -> Element(name, add attrs, children)
        | Element(name, attrs, children) -> Element(name, add attrs, children)
        | other -> other

    /// A container's declared alignment (ULI-L01, ULI-L10): the group and edge on the
    /// container, and a peer mark on each direct child's measured element.
    let private declareAlignment (node: ComponentNode) (markup: Markup list) =
        match Components.alignmentOf node with
        | Some edge ->
            let group = Id.value node.Id
            [ "data-uli-align-group", group; "data-uli-align-edge", edge ], markup |> List.map (peerMark group)
        | None -> [], markup

    let rec private exportNode (icons: IconCatalog option) (workflows: WorkflowLibrary) (node: ComponentNode) : Markup list * string list =
        let kids () =
            let parts = children node |> List.map (exportNode icons workflows)
            parts |> List.collect fst, parts |> List.collect snd
        let icon, iconNotes = iconOf icons node
        // The icon precedes the text it decorates; the text stays the accessible name.
        let withIcon (content: Markup list) = icon @ content
        let one m = [ m ], iconNotes
        match node.Component with
        | "stack" ->
            let markup, omitted = kids ()
            let density = match property "density" node with Some(JString d) -> [ "data-density", d ] | _ -> []
            [ el "div" ([ "class", "forma-stack" ] @ density) markup ], iconNotes @ omitted
        | "heading" ->
            let level = match property "level" node with Some(JNumber n) -> (match System.Int32.TryParse n with | true, v when v >= 1 && v <= 6 -> v | _ -> 2) | _ -> 2
            one (el ("h" + string level) [] [ text (content "text" node |> Option.defaultValue "") ])
        | "text" -> one (el "p" [] [ text (content "text" node |> Option.defaultValue "") ])
        | "button" ->
            let kind = match property "type" node with Some(JString "submit") -> "submit" | _ -> "button"
            one (el "button" [ "type", kind ] (withIcon [ text (content "label" node |> Option.defaultValue "") ]))
        | "link-button" ->
            let label = content "label" node |> Option.defaultValue ""
            match content "href" node |> Option.filter Validation.isSafeUrl with
            | Some href -> one (el "a" [ "class", "forma-button"; "href", href ] (withIcon [ text label ]))
            | None -> [ el "span" [] (withIcon [ text label ]) ], iconNotes @ [ $"{nodeId node}: link target is missing or not http, https, mailto or relative, so it was exported as text" ]
        | "text-field" ->
            let id = "field-" + nodeId node
            let description = content "description" node
            let required = match property "required" node with Some(JBool true) -> [ "required", "" ] | _ -> []
            let inputType = match property "inputType" node with Some(JString t) -> t | _ -> "text"
            let name = content "name" node |> Option.defaultValue (nodeId node)
            one (
                el
                    "div"
                    [ "class", "forma-field" ]
                    [ yield el "label" [ "class", "forma-field__label"; "for", id ] [ text (content "label" node |> Option.defaultValue "") ]
                      match description with
                      | Some d -> yield el "span" [ "class", "forma-field__description"; "id", id + "-description" ] [ text d ]
                      | None -> ()
                      yield
                          el
                              "input"
                              ([ "id", id; "name", name; "type", inputType ]
                               @ (description |> Option.map (fun _ -> [ "aria-describedby", id + "-description" ]) |> Option.defaultValue [])
                               @ required)
                              [] ]
            )
        | "actions" ->
            let markup, omitted = kids ()
            let declared, markup = declareAlignment node markup
            [ el "div" ([ "class", "forma-actions" ] @ declared) markup ], iconNotes @ omitted
        | "surface" ->
            // Forma leaves the space between a surface's children to the author; without a stack they touch.
            let markup, omitted = kids ()
            let titleId = "surface-" + nodeId node
            match content "title" node with
            | Some title -> [ el "section" [ "class", "forma-surface forma-stack"; "aria-labelledby", titleId ] (el "h2" [ "id", titleId ] [ text title ] :: markup) ], iconNotes @ omitted
            | None -> [ el "div" [ "class", "forma-surface forma-stack" ] markup ], iconNotes @ omitted
        | "responsive-grid" ->
            let markup, omitted = kids ()
            let declared, markup = declareAlignment node markup
            match content "label" node with
            | Some label -> [ el "section" ([ "class", "forma-responsive-grid"; "aria-label", label ] @ declared) markup ], iconNotes @ omitted
            | None -> [ el "div" ([ "class", "forma-responsive-grid" ] @ declared) markup ], iconNotes @ omitted
        | "alert" ->
            one (
                el
                    "div"
                    [ "class", "forma-alert"; "role", "status" ]
                    [ el "div" [ "class", "forma-alert__icon"; "aria-hidden", "true" ] (if List.isEmpty icon then [ text "!" ] else icon)
                      el
                          "div"
                          []
                          [ el "h3" [ "class", "forma-alert__title" ] [ text (content "title" node |> Option.defaultValue "") ]
                            el "p" [] [ text (content "text" node |> Option.defaultValue "") ] ] ]
            )
        | "metric-card" ->
            one (
                el
                    "article"
                    [ "class", "forma-metric-card" ]
                    [ yield el "div" [ "class", "forma-metric-card__label" ] (withIcon [ text (content "label" node |> Option.defaultValue "") ])
                      yield el "div" [ "class", "forma-metric-card__value" ] [ text (content "value" node |> Option.defaultValue "") ]
                      match content "context" node with
                      | Some c -> yield el "div" [ "class", "forma-metric-card__context" ] [ text c ]
                      | None -> () ]
            )
        | "workflow" ->
            let id = match property "workflow" node with Some(JString s) -> Some s | _ -> None
            match id |> Option.bind (fun i -> workflows.Entries |> List.tryFind (fun e -> e.Id = i)) |> Option.bind (fun e -> (Validation.load e.Text).Workflow) with
            | Some w -> one (Render.figure RenderOptions.defaults w)
            | None ->
                let missing = defaultArg id "(none)"
                [], iconNotes @ [ $"{nodeId node}: workflow \"{missing}\" is not open in this project" ]
        | other -> [], iconNotes @ [ $"{nodeId node}: \"{other}\" has no public Forma contract in Studio's catalog and was not exported" ]

    let private brandOk (b: string option) = b |> Option.filter (fun v -> System.Text.RegularExpressions.Regex.IsMatch(v, "^[a-z][a-z0-9-]{0,63}$"))
    let private themeOk (t: string option) = t |> Option.filter (fun v -> v = "light" || v = "dark")

    /// True for the Echelon brand, which Forma itself no longer ships.
    let private isEchelon (b: string option) = brandOk b = Some EchelonTheme.brand

    /// A brand's stylesheets, after Forma's: the Echelon theme's, in its order, or
    /// the Forma release's brands/<id>.css.
    let private brandDependencies (formaVersion: string) (brand: string option) =
        match brandOk brand with
        | Some b when b = EchelonTheme.brand -> EchelonTheme.dependencies
        | Some b -> [ Stylesheet(Render.formaPackage, formaVersion, $"brands/{b}.css") ]
        | None -> []

    /// The stylesheet that defines Forma's page frame (`.forma-container`). components.css
    /// does not, so a document that links only that has the class and no gutter.
    /// Only documents have a frame; a fragment takes its page's.
    let private frameDependencies (formaVersion: string) (target: HtmlTarget) =
        match target with
        | HtmlDocument -> [ Stylesheet(Render.formaPackage, formaVersion, "marketing.css") ]
        | HtmlFragment -> []

    let rec private hasDiagram (markup: Markup list) : bool =
        markup
        |> List.exists (function
            | Element("figure", attributes, _) when attributes |> List.contains ("class", "forma-diagram") -> true
            | Element(_, _, children) -> hasDiagram children
            | _ -> false)

    /// Forma's page frame around a document's content (forma:patterns/container.html): it keeps the
    /// content off the edge of the screen (FORMA-P026) at the standard page width. A workflow figure
    /// is laid out in one long row, so its page takes Forma's wide frame and scrolls it less.
    let private frame (body: Markup list) =
        let width = if hasDiagram body then [ "data-forma-width", "wide" ] else []
        el "div" ([ "class", "forma-container" ] @ width) body

    let private joinUrl (baseUrl: string) (path: string) =
        if baseUrl.EndsWith "/" then baseUrl + path else baseUrl + "/" + path

    /// Where the consuming project serves a declared package's files.
    let private baseFor (opts: HtmlExportOptions) (pkg: string) =
        if pkg = EchelonTheme.packageName then opts.ThemeBase
        elif pkg = Render.workflowPackage then opts.WorkflowRuntimeBase
        else opts.FormaBase

    /// A complete document: the declared stylesheets (and runtime modules) linked in order.
    let private document (opts: HtmlExportOptions) (language: string) (direction: string option) (title: string) (description: string option) (deps: Dependency list) (body: Markup list) =
        let href pkg path = joinUrl (baseFor opts pkg) path
        let links = deps |> List.choose (function Stylesheet(pkg, _, path) -> Some(el "link" [ "rel", "stylesheet"; "href", href pkg path ] []) | RuntimeModule _ -> None)
        let scripts = deps |> List.choose (function RuntimeModule(pkg, _, path) -> Some(Markup.moduleScript (href pkg path)) | Stylesheet _ -> None)
        let htmlAttrs =
            [ yield "lang", language
              match direction with Some d -> yield "dir", d | None -> ()
              match brandOk opts.Brand with Some b -> yield "data-forma-brand", b | None -> ()
              match themeOk opts.Theme with Some t -> yield "data-forma-theme", t | None -> () ]
        let head =
            el
                "head"
                []
                ([ el "meta" [ "charset", "utf-8" ] []
                   el "meta" [ "name", "viewport"; "content", "width=device-width, initial-scale=1" ] []
                   el "title" [] [ text title ] ]
                 @ (description |> Option.map (fun d -> el "meta" [ "name", "description"; "content", d ] []) |> Option.toList)
                 @ links
                 @ scripts)
        "<!doctype html>\n" + Markup.renderAll [ el "html" htmlAttrs [ head; el "body" [] [ el "main" [] [ frame body ] ] ] ]

    /// The Forma release of any icon inlined in the markup (from its version stamp).
    let rec private iconRelease (markup: Markup list) =
        markup
        |> List.tryPick (function
            | Element("forma-icon", attributes, _) -> attributes |> List.tryFind (fst >> (=) "data-forma-version") |> Option.map snd
            | Element(_, _, children) -> iconRelease children
            | _ -> None)

    /// The visible text of some markup, without the artwork of an icon.
    let rec private visibleText (markup: Markup list) : string =
        markup
        |> List.map (function
            | Text value -> value
            | Element("forma-icon", _, _)
            | Comment _ -> ""
            | Element(_, _, children) -> visibleText children)
        |> String.concat ""

    let rec private buttonLabels (markup: Markup list) : string list =
        markup
        |> List.collect (function
            | Element("button", _, children) -> [ visibleText children ]
            | Element(_, _, children) -> buttonLabels children
            | _ -> [])

    /// A design holds a button's look, label and type, but not what it does, and no form for a submit
    /// button to submit. The export invents neither; it says which buttons the project must wire.
    let private buttonNotes (markup: Markup list) : string list =
        match buttonLabels markup with
        | [] -> []
        | labels ->
            let names = labels |> List.map (fun label -> $"\"{label}\"") |> String.concat ", "
            [ $"The design does not say what these buttons do, so they do nothing until your project adds their action or form: {names}." ]

    /// Static designs declare Forma's stylesheets. A design with icons declares them
    /// at the release the icons came from, whose components.css sizes and colors them.
    let private dependencies (opts: HtmlExportOptions) (release: string option) =
        let version = release |> Option.defaultValue (Capabilities.formaVersion.ToString())
        (Render.staticDependencies |> List.map (function Stylesheet(pkg, _, path) when release.IsSome -> Stylesheet(pkg, version, path) | d -> d))
        @ frameDependencies version opts.Target
        @ brandDependencies version opts.Brand

    let private wrap (opts: HtmlExportOptions) (title: string) (description: string option) (body: Markup list) (omitted: string list) =
        let deps = dependencies opts (iconRelease body)
        let notes = buttonNotes body
        match opts.Target with
        | HtmlFragment ->
            { Html = Markup.renderAll (Render.dependencyComment deps :: body); Dependencies = deps; Omitted = omitted; Notes = notes }
        | HtmlDocument ->
            { Html = document opts opts.Language None title description deps body; Dependencies = deps; Omitted = omitted; Notes = notes }

    /// Exports one Layout page.
    let page (opts: HtmlExportOptions) (workflows: WorkflowLibrary) (page: Page) =
        let parts = page.Nodes |> List.map (exportNode opts.Icons workflows)
        wrap opts (page.Title |> Option.defaultValue page.Name) page.Description (parts |> List.collect fst) (parts |> List.collect snd)

    /// Exports one component and everything inside it (a component hierarchy).
    let componentTree (opts: HtmlExportOptions) (workflows: WorkflowLibrary) (page: Page) (id: ComponentNodeId) =
        let rec find (nodes: ComponentNode list) =
            nodes |> List.tryPick (fun n -> if n.Id = id then Some n else n.Slots |> Map.toList |> List.collect snd |> find)
        find page.Nodes
        |> Option.map (fun node ->
            let markup, omitted = exportNode opts.Icons workflows node
            wrap opts (page.Title |> Option.defaultValue page.Name) page.Description markup omitted)

    /// Exports one portable workflow (rendered by Forma). Interactive output is
    /// Forma's own interactive document or fragment, with the public runtime declared.
    let workflow (opts: HtmlExportOptions) (entry: WorkflowEntry) =
        match (Validation.load entry.Text).Workflow with
        | Some w when opts.InteractiveWorkflow && isEchelon opts.Brand ->
            // Forma's interactive output knows only Forma's own brands, so Studio composes
            // the same parts (Forma's interactive element and declared runtime) with the
            // Echelon theme's stylesheets after Forma's, before the runtime's.
            let formaOpts =
                { DocumentOptions.defaults with
                    FormaBase = opts.FormaBase
                    Theme = themeOk opts.Theme
                    Interactivity = InteractiveOutput(ViewMode, opts.WorkflowRuntimeBase) }
            let forma, runtime = WorkflowDocument.dependencies formaOpts |> List.partition (function Stylesheet(pkg, _, _) -> pkg = Render.formaPackage | RuntimeModule _ -> false)
            let deps = forma @ frameDependencies (Capabilities.formaVersion.ToString()) opts.Target @ EchelonTheme.dependencies @ runtime
            let body = WorkflowDocument.content formaOpts w
            let direction = match w.TextDirection with Some Rtl -> Some "rtl" | Some Ltr -> Some "ltr" | _ -> None
            let html =
                if opts.Target = HtmlDocument then document opts (w.Language |> Option.defaultValue opts.Language) direction w.Title w.Description deps [ body ]
                else Markup.renderAll [ Render.dependencyComment deps; body ]
            Ok { Html = html; Dependencies = deps; Omitted = []; Notes = [] }
        | Some w when opts.InteractiveWorkflow ->
            let formaOpts =
                { DocumentOptions.defaults with
                    FormaBase = opts.FormaBase
                    Brand = brandOk opts.Brand
                    Theme = themeOk opts.Theme
                    Interactivity = InteractiveOutput(ViewMode, opts.WorkflowRuntimeBase) }
            let rendered = if opts.Target = HtmlDocument then WorkflowDocument.document formaOpts w else WorkflowDocument.fragment formaOpts w
            Ok { Html = rendered.Html; Dependencies = rendered.Dependencies; Omitted = []; Notes = [] }
        | Some w ->
            let figure = Render.figure RenderOptions.defaults w
            Ok(wrap { opts with Language = w.Language |> Option.defaultValue opts.Language } w.Title w.Description [ figure ] [])
        | None -> Error "The workflow could not be read."

    /// Forma's static layout check of a workflow (LayoutCheck, LCE-001) as
    /// "subject: message (code)" lines: authored geometry too small for its
    /// text, overlapping nodes, connectors through nodes, colliding labels. Like
    /// LayoutChecks for pages, it never blocks an export and does not replace a
    /// browser measuring the exported markup.
    let layoutIssues (entry: WorkflowEntry) : string list =
        match (Validation.load entry.Text).Workflow with
        | Some w -> LayoutCheck.check w |> List.map (fun issue -> $"{issue.Subject}: {issue.Message} ({issue.Code})")
        | None -> []

    /// The export summary note for those issues: none when the layout is clean.
    let layoutNote (issues: string list) : string list =
        match issues with
        | [] -> []
        | _ ->
            let more = if issues.Length > 3 then $" ({issues.Length - 3} more.)" else ""
            [ $"Forma's layout check found {issues.Length} issue(s): " + String.concat " " (List.truncate 3 issues) + more ]

    /// A machine-readable dependency list for the export.
    let dependencyText (result: HtmlExportResult) = Forma.Workflow.Json.serialize (WorkflowDocument.dependencyJson result.Dependencies)
