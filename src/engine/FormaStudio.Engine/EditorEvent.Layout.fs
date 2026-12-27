namespace FormaStudio.Engine

/// Layout pages and surface navigation, part of the editor's event vocabulary (EditorEvent.fs). Component keys
/// are "<component id>|..."; moving and removing without a key act on the selected component (LayoutSelection).
[<RequireQualifiedAccess>]
type LayoutEvent =
    | AddPage
    | OpenPage
    | OpenDiagram
    | LayoutAddHeading
    /// Sets one content value (key "<component id>" or "<component id>|<content key>").
    | LayoutSetText
    | LayoutTarget
    | LayoutSelect // Shows one component in the edit panel (key "<component id>").
    | LayoutAddComponent
    | LayoutMoveUp
    | LayoutMoveDown
    | LayoutDensity
    /// Sets or clears one contract property (key "<component id>|<property>|<value>"; an empty value clears it).
    | LayoutSetProperty
    /// Removes a component and everything inside it (key "<component id>|...").
    | LayoutRemove
