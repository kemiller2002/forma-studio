namespace FormaStudio.Engine

/// The icon picker: the Forma icon of a Layout item or a diagram node, chosen
/// from the pinned release. Part of the editor's vocabulary (EditorEvent.fs).
[<RequireQualifiedAccess>]
type IconEvent =
    /// Opens the picker for a Layout item (key "<component id>|...").
    | IconPick
    /// Opens the picker for the selected node.
    | IconPickSelected
    /// Filters the offered icons by name, category, label or keyword.
    | IconSearch
    /// Sets the icon named by the key on the picker's object.
    | IconChoose
    /// Removes the picker object's icon.
    | IconClear
    /// Copies the current icon's verified inline HTML to the clipboard.
    | IconCopy
    | IconClose
