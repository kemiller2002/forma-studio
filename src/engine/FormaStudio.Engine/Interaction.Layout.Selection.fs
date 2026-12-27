namespace FormaStudio.Engine

/// The component selected for editing on the Layout surface. Selecting is one event; everything else that
/// moves the selection follows from what the page holds before and after an event, so no edit, undo, merge or
/// page change can leave a selection that is not on the open page.
[<RequireQualifiedAccess>]
module internal LayoutSelection =
    let select (key: string) (state: EditorState) =
        match Id.create<ComponentKind> (key.Split('|').[0]) with
        | Ok id when LayoutTree.ids (EditorState.openPage state) |> List.contains id ->
            { state with Layout = { state.Layout with Selected = Some id }; Status = sprintf "Editing %s." (Id.value id) }
        | _ -> Interaction.status "That component is no longer on the page." state

    /// The edit panel's own buttons sit outside any list, so they carry no key: they act on the selection.
    let private argsFor (event: EditorEvent) (args: EventArgs) (state: EditorState) =
        match event, args.Key, EditorState.openPage state, state.Layout.Selected with
        | (EditorEvent.Layout(LayoutEvent.LayoutMoveUp | LayoutEvent.LayoutMoveDown | LayoutEvent.LayoutRemove)
          | EditorEvent.Export ExportEvent.ExportComponent
          | EditorEvent.Icons IconEvent.IconPick), "", Some _, Some id -> { args with Key = Id.value id }
        | _ -> args

    /// The item now in a removed one's place in the list, or the last one when it was at the end.
    let private neighbour (before: ComponentNodeId list) (now: ComponentNodeId list) (gone: ComponentNodeId) =
        let at = before |> List.tryFindIndex ((=) gone) |> Option.defaultValue 0
        now |> List.tryItem at |> Option.orElse (List.tryLast now)

    let private settled (event: EditorEvent) (before: EditorState) (after: EditorState) =
        let was, now = LayoutTree.ids (EditorState.openPage before), LayoutTree.ids (EditorState.openPage after)
        let added =
            match event with
            | EditorEvent.Layout(LayoutEvent.LayoutAddHeading | LayoutEvent.LayoutAddComponent) -> now |> List.tryFind (fun id -> not (List.contains id was))
            | _ -> None
        let kept =
            match after.Layout.Selected with
            | _ when after.Page <> before.Page -> None
            | Some id when not (List.contains id now) -> neighbour was now id
            | selected -> selected
        { after with Layout = { after.Layout with Selected = added |> Option.orElse kept } }

    /// Runs one event with the selection supplied to it, and leaves a selection that is on the page.
    let around (update: EditorEvent -> EventArgs -> EditorState -> EditorState * 'effects) event args (state: EditorState) =
        let next, effects = update event (argsFor event args state) state
        settled event state next, effects
