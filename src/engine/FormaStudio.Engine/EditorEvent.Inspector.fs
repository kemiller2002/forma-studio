namespace FormaStudio.Engine

/// Inspector: metadata values, appearance, color rules and lanes of the selection.
[<RequireQualifiedAccess>]
type InspectorEvent =
    | ChooseField
    | SetFieldValue
    | SetFieldOption
    | SetFieldUnknown
    | ClearField
    | SetFill
    | ChooseFillPalette
    | ResetFill
    | ChooseStyle
    /// Removes the named style of the selected item.
    | ClearStyle
    | MappingValue
    | MappingSlot
    | CreateMappingRule
    | AssignLane
    /// Takes the selected node out of its lane.
    | ClearLane
