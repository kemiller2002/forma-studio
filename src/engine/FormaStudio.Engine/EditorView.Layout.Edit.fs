namespace FormaStudio.Engine

/// The Layout edit panel: every content value and every choosable contract property (such as a declared
/// alignment group) of the selected component. Pure. Flat lists beside the page structure, not inside it: a
/// Limen list row holds only simple values.
[<RequireQualifiedAccess>]
module LayoutEditView =
    let private str (s: string) = JString s

    let private contentText key (n: ComponentNode) = match Map.tryFind key n.Content with Some(JString t) -> t | _ -> ""

    let private propertyText key (n: ComponentNode) =
        match Map.tryFind key n.Properties with
        | Some(JString s) -> s
        | Some(JBool b) -> (if b then "true" else "false")
        | Some(JNumber n) -> n
        | _ -> ""

    let private contentKeys (n: ComponentNode) = Components.tryFind n.Component |> Option.map _.Content |> Option.defaultValue []

    /// The first content value: what the page preview shows for the component.
    let summary (n: ComponentNode) = contentKeys n |> List.tryHead |> Option.map (fun key -> contentText key n) |> Option.defaultValue ""

    let private field (n: ComponentNode) key =
        let label = if n.Component = "heading" then sprintf "Heading %s for %s" key (Id.value n.Id) else sprintf "%s %s for %s" n.Component key (Id.value n.Id)
        JObject [ "key", str (sprintf "%s|%s" (Id.value n.Id) key); "label", str label; "text", str (contentText key n) ]

    let private choices (n: ComponentNode) (property, _) =
        let choice text value =
            JObject
                [ "key", str (sprintf "%s|%s|%s" (Id.value n.Id) property value); "label", str (sprintf "%s: %s" property text)
                  "pressed", str (if propertyText property n = value then "true" else "false") ]
        match Components.propertyChoices property with
        | [] -> []
        | options -> (options |> List.map (fun v -> choice v v)) @ [ choice (if property = "alignment" then "none" else "default") "" ]

    let fields (state: EditorState) (selected: ComponentNode option) : (string * JsonValue) list =
        let list f = selected |> Option.map f |> Option.defaultValue []
        let name = selected |> Option.map LayoutTree.name |> Option.defaultValue ""
        let action text = str (if selected.IsNone then "" else sprintf "%s: %s" text name)
        let propertyChoices = list (fun n -> Components.tryFind n.Component |> Option.map _.Properties |> Option.defaultValue [] |> List.collect (choices n))
        [ "editShown", JBool selected.IsSome
          "editTitle", str name
          "editFields", JArray(list (fun n -> contentKeys n |> List.map (field n)))
          "editHasChoices", JBool(not propertyChoices.IsEmpty)
          "editChoices", JArray propertyChoices
          "editChoicesLabel", str (sprintf "Properties of %s" name)
          "editRemoveLabel", action "Remove"
          "editMoveEarlierLabel", action "Move earlier"
          "editMoveLaterLabel", action "Move later"
          "editExportLabel", action "Export as HTML" ]
        @ IconView.layoutEdit state selected
