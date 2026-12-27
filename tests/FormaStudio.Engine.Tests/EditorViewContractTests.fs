/// The editor page's Limen view contract (src/kernel/index.view.json).
///
/// The contract states every key the engine projects, with its kind, and every
/// event the page may send, with the list row it comes from and whether it
/// carries a value. Forma's checker (FORMA-P034, FORMA-P035) and Limen's own
/// view-contract tooling check the page against it; these tests check the
/// engine against it, so a binding cannot name something the engine never sends:
///  - every view projected in every characterization scenario has exactly the
///    declared keys, item fields and kinds;
///  - the declared events are the engine's own events.
///
/// Rewrite the `view` part from what the engine projects (`events` is kept) with:
///   FORMA_STUDIO_UPDATE_GENERATED=1 dotnet run --project tests/FormaStudio.Engine.Tests -c Release
module EditorViewContractTests

open System
open System.IO
open System.Text.Encodings.Web
open System.Text.Json
open System.Text.Json.Nodes
open FormaStudio.Engine
open Harness

type private Entry =
    | Scalar of string
    | Items of Map<string, string>

let private contractPath =
    let rec up (d: DirectoryInfo | null) =
        match d with
        | null -> failwith "repository root not found"
        | d when File.Exists(Path.Combine(d.FullName, "REQUIREMENTS.md")) -> d.FullName
        | d -> up d.Parent
    Path.Combine(up (DirectoryInfo(AppContext.BaseDirectory)), "src", "kernel", "index.view.json")

let private kind value =
    match value with
    | JString _ -> Some "string"
    | JNumber _ -> Some "number"
    | JBool _ -> Some "boolean"
    | _ -> None

let private members value = match value with JObject m -> m | _ -> []

/// Lists inside a list row. Limen's protocol has no nested lists ("ViewItem admits only primitives"), so the
/// contract cannot state them, although the 0.9.1 kernel happens to render them. Known, and to be removed by
/// flattening the Layout editor; the test below fails if one is added or when these are gone.
let private knownNestedLists = [ "layoutItems[].contentFields"; "layoutItems[].propertyChoices" ]

let private isList value = match value with JArray _ -> true | _ -> false
let private flat = List.filter (snd >> isList >> not)

let private projections =
    lazy (EditorCharacterizationTests.scenarios () |> List.map (fun s -> s.Name, EditorCharacterizationTests.projectedViews s))

/// The kinds seen for one key; more than one is a "scalar".
let private merged (kinds: string list) = match List.distinct kinds with [ one ] -> one | _ -> "scalar"

let private observed () =
    projections.Value
    |> List.collect (snd >> List.collect members)
    |> List.groupBy fst
    |> List.map (fun (key, pairs) ->
        let values = pairs |> List.map snd
        let rows = values |> List.collect (function JArray items -> items | _ -> [])
        key,
        if List.exists isList values then
            rows |> List.collect (members >> flat) |> List.groupBy fst |> List.map (fun (f, vs) -> f, vs |> List.choose (snd >> kind) |> merged) |> Map.ofList |> Items
        else values |> List.choose kind |> merged |> Scalar)
    |> Map.ofList

let private stringOf (node: JsonNode | null) = match node with null -> "" | n -> n.ToString()
let private objectOf (node: JsonNode | null) = match node with :? JsonObject as o -> o | _ -> JsonObject()
let private readContract () = File.ReadAllText contractPath |> JsonNode.Parse |> objectOf

let private declared (contract: JsonObject) =
    objectOf contract.["view"]
    |> Seq.map (fun kv ->
        kv.Key,
        match kv.Value with
        | :? JsonObject as o -> objectOf o.["list"] |> Seq.map (fun f -> f.Key, stringOf f.Value) |> Map.ofSeq |> Items
        | other -> Scalar(stringOf other))
    |> Map.ofSeq

let private updated (contract: JsonObject) =
    let object (pairs: (string * (JsonNode | null)) seq) = JsonObject(pairs |> Seq.map (fun (k, v) -> Collections.Generic.KeyValuePair(k, v)))
    let scalar (k: string) : JsonNode | null = JsonValue.Create k
    let fields (m: Map<string, string>) = m |> Map.toSeq |> Seq.map (fun (k, v) -> k, scalar v) |> object
    let entry e : JsonNode | null = match e with Scalar k -> scalar k | Items m -> object [ "list", (fields m : JsonNode) ]
    let view = observed () |> Map.toSeq |> Seq.map (fun (k, e) -> k, entry e) |> object
    let result = object [ "doc", scalar (stringOf contract.["doc"]); "view", (view : JsonNode); "events", (objectOf contract.["events"]).DeepClone() ]
    result.ToJsonString(JsonSerializerOptions(WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping)) + "\n"

let private accepts expected value = kind value |> Option.exists (fun k -> expected = "scalar" || k = expected)

/// How one projected view departs from the contract; empty when it does not.
let private departures (contract: Map<string, Entry>) view =
    let actual = members view |> Map.ofList
    let exact at (expected: Map<string, 'a>) (found: Map<string, JsonValue>) =
        [ for KeyValue(k, _) in expected do if not (found.ContainsKey k) then yield sprintf "%s%s is missing" at k
          for KeyValue(k, _) in found do if not (expected.ContainsKey k) then yield sprintf "%s%s is not in the contract" at k ]
    let value key entry found =
        match entry, found with
        | Scalar expected, v when accepts expected v -> []
        | Scalar expected, _ -> [ sprintf "%s is not a %s" key expected ]
        | Items fields, JArray rows ->
            rows
            |> List.collect (fun row ->
                let cells = members row |> flat |> Map.ofList
                exact (key + "[].") fields cells
                @ [ for KeyValue(f, expected) in fields do
                        match cells.TryFind f with
                        | Some v when not (accepts expected v) -> yield sprintf "%s[].%s is not a %s" key f expected
                        | _ -> () ])
        | Items _, _ -> [ sprintf "%s is not a list" key ]
    exact "" contract actual
    @ (contract |> Map.toList |> List.collect (fun (k, e) -> actual.TryFind k |> Option.map (value k e) |> Option.defaultValue []))
    |> List.distinct

let everyProjectionConforms =
    test "View contract: every view the engine projects has exactly the declared keys and kinds" (fun () ->
        if Environment.GetEnvironmentVariable "FORMA_STUDIO_UPDATE_GENERATED" = "1" then File.WriteAllText(contractPath, updated (readContract ()))
        let contract = declared (readContract ())
        let wrong = projections.Value |> List.collect (fun (name, views) -> views |> List.collect (departures contract) |> List.distinct |> List.map (sprintf "%s: %s" name))
        expect (List.isEmpty wrong) (sprintf "%d departure(s) from src/kernel/index.view.json:\n  %s" wrong.Length (wrong |> List.truncate 12 |> String.concat "\n  ")))

let everyListIsExercised =
    test "View contract: every list has rows in some scenario, so its fields are evidence" (fun () ->
        let empty = observed () |> Map.toList |> List.choose (function k, Items fields when fields.IsEmpty -> Some k | _ -> None)
        expect (List.isEmpty empty) (sprintf "lists no scenario fills (add a scenario): %A" empty))

let eventsAreTheEngines =
    test "View contract: the declared events are the engine's events, less the agent-only ones" (fun () ->
        let events = objectOf (readContract ()).["events"] |> Seq.map _.Key |> Set.ofSeq
        let expected = (EditorEvent.catalog |> List.map snd |> Set.ofList) - (EditorEventContractTests.agentOnly |> List.map fst |> Set.ofList)
        equal [] (expected - events |> Set.toList) "engine events the contract lacks"
        equal [] (events - expected |> Set.toList) "contract events the engine does not take from the page")

let nestedListsAreKnown =
    test "View contract: the lists nested in list rows are exactly the known ones Limen cannot declare" (fun () ->
        let nested =
            projections.Value
            |> List.collect (snd >> List.collect members)
            |> List.collect (fun (key, value) ->
                match value with
                | JArray rows -> rows |> List.collect members |> List.filter (snd >> isList) |> List.map (fun (f, _) -> sprintf "%s[].%s" key f)
                | _ -> [])
        equal knownNestedLists (nested |> List.distinct |> List.sort) "nested lists")

let all = [ everyProjectionConforms; nestedListsAreKnown; everyListIsExercised; eventsAreTheEngines ]
