/// The Layout surface edits one selected component. Selection is view state that
/// always names a component on the open page, whatever event came before it.
module LayoutSelectionTests

open FormaStudio.Engine
open Harness

let private send name key value =
    JObject [ "kind", JString "Event"; "event", JObject [ "name", JString name; "key", JString key; "value", JString value ] ]

let private ev name = send name "" ""
let private evk name key = send name key ""
let private apply events state = events |> List.fold (fun s e -> EditorApp.handle e s |> fst) state
let private start events = EditorApp.start () |> apply events
let private selected (s: EditorState) = s.Layout.Selected |> Option.map Id.value
let private view key s = Json.field key (EditorApp.view s) |> Option.defaultValue JNull
let private rows key field s = match view key s with JArray items -> items |> List.choose (Json.field field) | _ -> []
let private three = [ ev "add-page"; ev "layout-add-heading"; evk "layout-add-component" "text"; evk "layout-add-component" "text-field" ]

let addingSelects =
    test "Layout selection: a new component is selected, at any depth; a refused one changes nothing" (fun () ->
        equal None (selected (start [ ev "add-page" ])) "an empty page has nothing to edit"
        equal (Some "page-1-text-field") (selected (start three)) "the newest"
        let nested = start [ ev "add-page"; evk "layout-add-component" "surface"; evk "layout-target" "page-1-surface"; evk "layout-add-component" "text" ]
        equal (Some "page-1-text") (selected nested) "a nested one too"
        equal (Some "page-1-text-field") (selected (start three |> apply [ evk "layout-add-component" "bogus" ])) "a refused addition changes nothing")

let selecting =
    test "Layout selection: choosing an item is view state, shows all its fields and choices, and never enters history" (fun () ->
        let before = start three
        let after = apply [ evk "layout-select" "page-1-heading" ] before
        equal (Some "page-1-heading") (selected after) "chosen"
        equal before.Session after.Session "no command, no history entry"
        equal [ JString "Heading text for page-1-heading" ] (rows "editFields" "label" after) "heading fields"
        equal 3 (rows "editFields" "label" before |> List.length) "every content value of a text field"
        equal [ JString "true"; JString "false"; JString "false" ] (rows "layoutItems" "current" after) "one current row"
        equal before.Layout (apply [ evk "layout-select" "nothing" ] before).Layout "an unknown key is refused")

let removing =
    test "Layout selection: removing the selected one selects its neighbour; removing the last clears the panel" (fun () ->
        let middle = start three |> apply [ evk "layout-select" "page-1-text"; ev "layout-remove" ]
        equal (Some "page-1-text-field") (selected middle) "the next item takes its place"
        let last = apply [ ev "layout-remove" ] middle
        equal (Some "page-1-heading") (selected last) "at the end, the one before"
        let none = apply [ ev "layout-remove" ] last
        equal None (selected none) "nothing left"
        equal (JBool false) (view "editShown" none) "the panel says there is nothing to edit"
        equal (Some "page-1-text-field") (selected (start three |> apply [ evk "layout-remove" "page-1-heading|text" ])) "removing another keeps the selection")

let removingContainer =
    test "Layout selection: a selection inside a removed container moves to a component that is still on the page" (fun () ->
        let s = start [ ev "add-page"; ev "layout-add-heading"; evk "layout-add-component" "surface"; evk "layout-target" "page-1-surface"; evk "layout-add-component" "text"; evk "layout-remove" "page-1-surface" ]
        equal (Some "page-1-heading") (selected s) "not the removed child")

let undoRedoAndPages =
    test "Layout selection: undo, redo and page changes leave no stale selection" (fun () ->
        let undone = start three |> apply [ ev "undo" ]
        equal (Some "page-1-text") (selected undone) "undoing the addition selects what is left"
        equal None (selected (undone |> apply [ ev "undo"; ev "undo" ])) "an empty page"
        equal None (selected (undone |> apply [ ev "undo"; ev "undo"; ev "undo" ])) "a page that is gone"
        equal None (selected (start three |> apply [ ev "add-page" ])) "another page"
        equal None (selected (start three |> apply [ ev "open-diagram"; evk "open-page" "page-1" ])) "reopened")

let keylessActions =
    test "Layout selection: the panel's keyless actions act on the selected component; an explicit key still wins" (fun () ->
        let order s = rows "layoutItems" "key" s
        let moved = start three |> apply [ ev "layout-move-up" ]
        equal [ JString "page-1-heading"; JString "page-1-text-field"; JString "page-1-text" ] (order moved) "selected moved"
        equal (Some "page-1-text-field") (selected moved) "and stays selected"
        equal [ JString "page-1-text"; JString "page-1-heading"; JString "page-1-text-field" ] (start three |> apply [ evk "layout-move-up" "page-1-text" ] |> order) "explicit key"
        let exported = start three |> apply [ ev "export-component" ]
        expect (exported.Export.FileName.StartsWith "page-1-text-field") exported.Export.FileName
        let icon = start [ ev "add-page"; evk "layout-add-component" "button"; ev "icon-pick" ]
        equal (Some(ComponentRef(idOf "page-1", idOf "page-1-button"))) icon.Icons.Target "icon target"
        let nothing = start [ ev "add-page" ]
        equal nothing.Session (apply [ ev "layout-remove"; ev "layout-move-up"; ev "export-component" ] nothing).Session "nothing selected, nothing changed")

let densityPressed =
    test "Layout: the spacing choice says which one is in use" (fun () ->
        let pressed s = List.zip (rows "densities" "key" s) (rows "densities" "pressed" s) |> List.filter (snd >> (=) (JString "true")) |> List.map fst
        equal [ JString "standard" ] (pressed (start [ ev "add-page" ])) "default"
        equal [ JString "compact" ] (pressed (start [ ev "add-page"; evk "layout-density" "compact" ])) "chosen")

let all = [ addingSelects; selecting; removing; removingContainer; undoRedoAndPages; keylessActions; densityPressed ]
