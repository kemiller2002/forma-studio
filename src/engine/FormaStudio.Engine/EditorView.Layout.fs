namespace FormaStudio.Engine

/// The Layout panel, projected from the editor state for the Limen view (one
/// panel of EditorView). Pure. Every component on the open page is listed, at any
/// depth, and the selected one is edited beside the list (LayoutEditView), so
/// nothing on the page is reachable only by adding it; and the pre-export checks
/// (LayoutChecks) are shown before export.
[<RequireQualifiedAccess>]
module LayoutView =
    let private str (s: string) = JString s
    let private item (fields: (string * JsonValue) list) = JObject fields

    /// One row of the page structure, which the preview also reads.
    let private layoutItem (state: EditorState) (parent: ComponentNode option, c: ComponentNode) =
        let place = match parent with Some p -> sprintf "Inside %s" (LayoutTree.name p) | None -> "On the page"
        let alignment = Components.alignmentOf c |> Option.map (fun e -> sprintf " Declares an alignment group: its items share a %s edge." e) |> Option.defaultValue ""
        item (
            [ "key", str (Id.value c.Id); "title", str (LayoutTree.name c); "place", str (place + "." + alignment)
              "current", str (if state.Layout.Selected = Some c.Id then "true" else "false")
              "text", str (LayoutEditView.summary c); "kind", str c.Component
              "isHeading", JBool(c.Component = "heading"); "notHeading", JBool(c.Component <> "heading") ]
            @ IconView.preview state.Icons (ProjectOps.componentIcon c))

    let private checks (page: Page option) =
        page |> Option.map LayoutChecks.page |> Option.defaultValue []
        |> List.mapi (fun i f -> item [ "key", str (sprintf "%d:%s:%s" i f.Code f.Target); "text", str (LayoutChecks.describe f) ])

    let private checkCount (items: JsonValue list) =
        match items.Length with
        | 0 -> "No problems found before export."
        | 1 -> "1 problem to review before export."
        | n -> sprintf "%d problems to review before export." n

    let fields (state: EditorState) : (string * JsonValue) list =
        let p = EditorState.project state
        let page = EditorState.openPage state
        let exported = page |> Option.orElse (p.Pages |> List.tryHead)
        let layoutChecks, exportChecks = checks page, checks exported
        let containers =
            page |> Option.map LayoutTree.entries |> Option.defaultValue []
            |> List.map snd
            |> List.filter (fun n -> n.Component <> "stack" && not (List.isEmpty (Components.tryFind n.Component |> Option.map _.Slots |> Option.defaultValue [])))
        let density =
            page |> Option.bind LayoutTree.rootOf |> Option.bind (fun root -> Map.tryFind "density" root.Properties)
            |> Option.bind (function JString d -> Some d | _ -> None) |> Option.defaultValue "standard"
        let selected = page |> Option.map LayoutTree.entries |> Option.defaultValue [] |> List.map snd |> List.tryFind (fun n -> Some n.Id = state.Layout.Selected)
        [ "pageName", str (page |> Option.map _.Name |> Option.defaultValue "")
          "density", str density
          "layoutItems", page |> Option.map LayoutTree.entries |> Option.defaultValue [] |> List.map (layoutItem state) |> JArray
          "componentChoices",
          Components.catalog |> List.filter (fun c -> c.Id <> "stack" && c.Id <> "heading") |> List.map (fun c -> item [ "key", str c.Id; "label", str ("Add " + c.Id.Replace("-", " ")) ]) |> JArray
          "layoutTargets",
          ("root", "page") :: (containers |> List.map (fun n -> Id.value n.Id, LayoutTree.name n))
          |> List.map (fun (k, label) -> item [ "key", str k; "label", str ("Add into " + label); "pressed", str (if (state.Layout.Target |> Option.defaultValue "root") = k then "true" else "false") ])
          |> JArray
          "densities", Components.densities |> List.map (fun d -> item [ "key", str d; "label", str (LayoutWords.sentence d); "pressed", str (if d = density then "true" else "false") ]) |> JArray
          "layoutChecks", JArray layoutChecks
          "layoutCheckSummary", str (checkCount layoutChecks)
          "exportChecks", JArray exportChecks
          "exportCheckSummary", str (match exported with Some pg -> sprintf "%s: %s" pg.Name (checkCount exportChecks) | None -> "No Layout page to check.") ]
        @ LayoutEditView.fields state selected
