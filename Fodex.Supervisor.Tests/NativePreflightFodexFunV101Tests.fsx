#if INTERACTIVE
#load "SharedCacheTestSupport.fsx"
#else
module NativePreflightFodexFunV101Tests
#endif
open System
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open Microsoft.FSharp.Quotations
open Expecto
open Fodex.Supervisor
open Fodex.Supervisor.Contracts.Concepts
open Fodex.Supervisor.Contracts.CoreMod
open ImplementationTestSupportV300
open ImplementationTestSupportV301
open SharedCacheTestSupport

let fresh:Expr<NativeModelDirectoryInputV100 -> FeasibleT<_,Task<Result<NativeModelCatalogSnapshotV100,exn>>,exn>> =
    <@ fun _ -> fun _ -> Ok(Task.FromResult(Ok(Fresh(DateTimeOffset.UtcNow,[|
        JsonSerializer.SerializeToElement {|id="gpt-6.2-sol";model="gpt-6.2-sol";supportedReasoningEfforts=[|{|reasoningEffort="high"|};{|reasoningEffort="ultra"|}|];serviceTiers=[|{|id="priority"|}|]|}
        JsonSerializer.SerializeToElement {|id="gemini-4-hydrogen-high";model="gemini-4-hydrogen-high"|}
        JsonSerializer.SerializeToElement {|id="gemini-4-hydrogen-medium";model="gemini-4-hydrogen-medium"|}
        JsonSerializer.SerializeToElement {|id="gemini-4-hydrogen-xhigh";model="gemini-4-hydrogen-xhigh"|} |])))) @>
let stale:Expr<NativeModelDirectoryInputV100 -> FeasibleT<_,Task<Result<NativeModelCatalogSnapshotV100,exn>>,exn>> =
    <@ fun _ -> fun _ -> Ok(Task.FromResult(Ok(Stale(DateTimeOffset.UtcNow,[||],InvalidOperationException "offline" :> exn)))) @>
let mcp:Expr<NativeAgyCacheInputV100 -> FeasibleT<_,Task<Result<unit,exn>>,exn>> =
    <@ fun _ -> fun _ -> Ok(Task.FromResult(Error(InvalidOperationException "MCP_SENTINEL" :> exn))) @>
let setup node source=
    FodexFunctions.initialize()
    FodexFunRegistry.register node "NativeModels.List" (System.Version(1,0,0)) source
    FodexFunRegistry.register node "NativeMcpConfiguration.EnsureAgy" (System.Version(1,0,0)) mcp
    evaluated<NativePreflightInputV100,Task<Result<JsonElement array,exn>>> "1.0.1" node "Native.PrepareTurn"
let settings model effort fast:NativeSettingsV300={Model=model;Effort=effort;Fast=fast;Memory=true}
let input node provider state ensure token=node,ctx,(provider,"nonexistent-must-not-start.exe","F:/fodex"),state,ensure,token
let errorMessage=function Error(error:exn) -> error.Message | Ok _ -> failtest "Expected refusal"

[<Tests>]
let tests=testList "Native preflight V101" [
    testCase "Codex priority and ultra flow through the new validator without generating" <| fun () -> withNode(fun node ->
        let prepare=setup node fresh
        Expect.isOk (prepare(input node "codex" (settings "gpt-6.2-sol" "ultra" true) true CancellationToken.None) |> required |> wait) "no AGY MCP or native executable")
    testCase "AGY strict pair is checked before optional first-turn MCP configuration" <| fun () -> withNode(fun node ->
        let prepare=setup node fresh
        let invalid=prepare(input node "agy" (settings "gemini-4-hydrogen-medium" "high" false) true CancellationToken.None) |> required |> wait |> errorMessage
        Expect.stringContains invalid "requires effort medium" "MCP sentinel was not reached"
        let valid=prepare(input node "agy" (settings "gemini-4-hydrogen-medium" "medium" false) true CancellationToken.None) |> required |> wait
        Expect.isOk valid "a valid ordinary turn may continue when its optional cache configuration is unavailable"
        Expect.isOk (prepare(input node "agy" (settings "gemini-4-hydrogen-high" "high" false) false CancellationToken.None) |> required |> wait) "already configured; no generation")
    testCase "stale cannot approve settings and cancellation prevents late work" <| fun () -> withNode(fun node ->
        let prepare=setup node stale
        Expect.equal (prepare(input node "codex" (settings "gpt-6.2-sol" "high" false) false CancellationToken.None) |> required |> wait |> errorMessage) "模型清單暫時無法取得" "not a model removal"
        use cancel=new CancellationTokenSource()
        cancel.Cancel()
        Expect.isError (prepare(input node "agy" (settings "gemini-4-hydrogen-high" "high" false) true cancel.Token) |> required |> wait) "cancelled before side effects")
    testCase "unchanged SessionReady target still protects typed provider identities" <| fun () -> withNode(fun node ->
        let check=evaluated<NativeModelSessionCheckInputV100,unit> "1.0.0" node "NativeModel.CheckSessionReady"
        Expect.isError (check("agy",None,true)) "active first turn stays running"
        Expect.isError (check("agy",Some(NativeCodexSessionId "codex-sid"),false)) "no SID reinterpretation"
        Expect.isOk (check("codex",Some(NativeCodexSessionId "codex-sid"),false)) "same provider")
]
#if INTERACTIVE
if runTestsWithCLIArgs [] [||] tests<>0 then failwith "NativePreflightFodexFunV101Tests failed"
#endif
