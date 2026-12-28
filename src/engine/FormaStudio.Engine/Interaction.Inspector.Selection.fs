namespace FormaStudio.Engine

open Interaction

/// Inspector edits of the selected item that name something else in the
/// project: its style, its lane and the color rule for a field value.
[<RequireQualifiedAccess>]
module internal SelectionEdits =
    /// An empty key removes the named style.
    let applyStyle (key: string) (state: EditorState) =
        let style = if key = "" then None else Id.create<StyleKind> key |> Result.toOption
        match EditorState.selectedRef state with
        | Some target -> run (AppearanceCmd(ApplyStyle([ target ], style))) (if style.IsSome then "Style applied." else "Style removed.") state
        | None -> status "Select an item first." state

    /// An empty key takes the node out of its lane.
    let assignLane (key: string) (state: EditorState) =
        let lane = if key = "" then None else Id.create<GroupKind> key |> Result.toOption
        match EditorState.selectedNode state with
        | Some node -> run (Flow(AssignLane(state.Diagram, node.Id, lane))) "Lane changed." state
        | None -> status "Select an item to change its lane." state

    let createMappingRule (state: EditorState) =
        let p = EditorState.project state
        match state.Field |> Option.bind (fun k -> ProjectOps.tryField k p), state.Drafts.MappingValue, state.Drafts.MappingSlot with
        | Some({ Type = EnumField options } as field), Some value, Some slotKey ->
            match options |> List.tryFind (fun o -> o.Id = value), Id.create<PaletteKind> slotKey with
            | Some option, Ok slot -> run (EditorIntents.mappingRule p field option slot) (sprintf "Items whose %s is %s now take this fill." field.Name option.Label) state
            | _ -> status "Choose a value and a palette slot." state
        | Some _, _, _ -> status "Mappings work on choice fields: choose a value and a palette slot." state
        | None, _, _ -> status "Choose a metadata field first." state
