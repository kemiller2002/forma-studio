namespace FormaStudio.Engine

/// What the Layout surface is working on. View state: it never enters the project or its history.
type LayoutFocus =
    { /// Where new components go: a container on the open page, or its root stack.
      Target: string option
      /// The component the edit panel shows. LayoutSelection keeps it one that is on the open page.
      Selected: ComponentNodeId option }

[<RequireQualifiedAccess>]
module LayoutFocus =
    let none = { Target = None; Selected = None }

/// The open page as the Layout surface lists it.
[<RequireQualifiedAccess>]
module LayoutTree =
    let rootOf (page: Page) = page.Nodes |> List.tryFind (fun n -> n.Component = "stack")

    /// Every component under the root stack with the container that holds it, in document order.
    let entries (page: Page) : (ComponentNode option * ComponentNode) list =
        let rec walk (parent: ComponentNode option) (nodes: ComponentNode list) =
            nodes |> List.collect (fun n -> (parent, n) :: (n.Slots |> Map.toList |> List.collect (snd >> walk (Some n))))
        rootOf page |> Option.map (fun root -> root.Slots |> Map.tryFind "children" |> Option.defaultValue [] |> walk None) |> Option.defaultValue []

    let ids (page: Page option) = page |> Option.map (entries >> List.map (fun (_, n) -> n.Id)) |> Option.defaultValue []

    let name (n: ComponentNode) = sprintf "%s %s" n.Component (Id.value n.Id)
