#if INTERACTIVE
#load "SharedCacheTestSupport.fsx"
#else
module NativeModelChangeFodexFunV101Tests
#endif
open System
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open Microsoft.FSharp.Quotations
open Expecto
open Fodex.Supervisor
open Fodex.Supervisor.Contracts.CommandMod
open Fodex.Supervisor.Contracts.Concepts
open Fodex.Supervisor.Contracts.CoreMod
open ImplementationTestSupportV300
open ImplementationTestSupportV301
open SharedCacheTestSupport

let fresh:Expr<NativeModelDirectoryInputV100 -> FeasibleT<_,Task<Result<NativeModelCatalogSnapshotV100,exn>>,exn>> =
    <@ fun _ -> fun _ -> Ok(Task.FromResult(Ok(Fresh(DateTimeOffset.UtcNow,[|
        JsonSerializer.SerializeToElement {|id="gpt-6.2-sol";model="gpt-6.2-sol";supportedReasoningEfforts=[|{|reasoningEffort="high"|}|];serviceTiers=[|{|id="priority"|}|]|}
        JsonSerializer.SerializeToElement {|id="gemini-4-hydrogen-high";model="gemini-4-hydrogen-high"|}
        JsonSerializer.SerializeToElement {|id="gemini-4-hydrogen-medium";model="gemini-4-hydrogen-medium"|}
        JsonSerializer.SerializeToElement {|id="gemini-4-hydrogen-xhigh";model="gemini-4-hydrogen-xhigh"|} |])))) @>
let unavailable:Expr<NativeModelDirectoryInputV100 -> FeasibleT<_,Task<Result<NativeModelCatalogSnapshotV100,exn>>,exn>> =
    <@ fun _ -> fun _ -> Ok(Task.FromResult(Error(InvalidOperationException "catalog offline" :> exn))) @>
let setup node source=
    FodexFunctions.initialize()
    FodexFunRegistry.register node "NativeModels.List" (System.Version(1,0,0)) source
let pair node=evaluated<NativeModelChangeInputV100,Task<Result<NativeModelChangeOutputV100,exn>>> "1.0.1" node "NativeModel.PrepareChange"
let single node=evaluated<NativeSettingChangeInputV101,Task<Result<NativeModelChangeOutputV100,exn>>> "1.0.1" node "NativeModel.PrepareSettingChange"
let state model effort:NativeSettingsV300={Model=model;Effort=effort;Fast=false;Memory=true}
let args adapter="--native-adapter "+adapter+" --model old --effort high --resume-session retained-sid --role main --sandbox danger-full-access --working-directory F:/fodex"
let errorMessage=function Error(error:exn) -> error.Message | Ok _ -> failtest "Expected refusal"

[<Tests>]
let tests=testList "Native model change V101" [
    testCase "Codex explicit pair preserves identity flags and permissions" <| fun () -> withNode(fun node ->
        setup node fresh
        let current={state "old" "high" with Fast=true;Memory=false}
        let _,next,updated=pair node (node,ctx,args "exec",Some(NativeCodexSessionId "retained-sid"),true,current,"gpt-6.2-sol","high",CancellationToken.None) |> required |> wait |> required
        Expect.equal next {current with Model="gpt-6.2-sol"} "complete settings"
        let parsed=SupervisorArgs.parseText ctx updated |> required
        Expect.equal (parsed.GetResult SupervisorArgument.Resume_Session) "retained-sid" "same native SID"
        Expect.equal (parsed.GetResult SupervisorArgument.Native_Adapter) "exec" "provider/adapter"
        Expect.equal (parsed.GetResult SupervisorArgument.Sandbox) "danger-full-access" "permissions"
        Expect.equal (NativeSettingsFodexFunV300.fromArguments ctx updated |> required) next "serialized settings round trip")
    testCase "AGY legacy aliases are removed by an explicit pair operation" <| fun () -> withNode(fun node ->
        setup node fresh
        let before=args "agy"+" --native-agy-model gemini-3.8-flash-high --native-agy-effort high"
        let current=state "gemini-3.8-flash-high" "high"
        let _,next,updated=pair node (node,ctx,before,Some(NativeAgentSessionId("agy","retained-sid")),false,current,"gemini-4-hydrogen-medium","medium",CancellationToken.None) |> required |> wait |> required
        let parsed=SupervisorArgs.parseText ctx updated |> required
        Expect.isFalse (parsed.Contains SupervisorArgument.Native_Agy_Model) "no stale model alias"
        Expect.isFalse (parsed.Contains SupervisorArgument.Native_Agy_Effort) "no stale effort alias"
        let read=evaluated<LoggerUtil.UniContext*string,NativeAgySettingsV300> "3.0.3" node "NativeAgySettings.FromArguments"
        Expect.equal (read(ctx,updated) |> required) {Model=next.Model;Effort=next.Effort} "what a restarted actor will read"
        Expect.equal (parsed.GetResult SupervisorArgument.Resume_Session) "retained-sid" "AGY SID retained")
    testCase "AGY scalar effort resolves a sibling before strict pair preparation" <| fun () -> withNode(fun node ->
        setup node fresh
        let _,next,_=single node (node,ctx,args "agy",Some(NativeAgentSessionId("agy","retained-sid")),false,state "gemini-4-hydrogen-high" "high",SettingChangeV300.Effort "xhigh",CancellationToken.None) |> required |> wait |> required
        Expect.equal (next.Model,next.Effort) ("gemini-4-hydrogen-xhigh","xhigh") "not high-ID/xhigh"
        Expect.isError (single node (node,ctx,args "agy",None,false,state "gemini-4-hydrogen-high" "high",SettingChangeV300.Effort "max",CancellationToken.None) |> required |> wait) "missing variant cannot be invented")
    testCase "Codex scalar Fast uses fresh priority capability and persists the full proposal" <| fun () -> withNode(fun node ->
        setup node fresh
        let _,next,updated=single node (node,ctx,args "exec",None,false,state "gpt-6.2-sol" "high",SettingChangeV300.Fast(Some true),CancellationToken.None) |> required |> wait |> required
        Expect.isTrue next.Fast "fresh priority accepted"
        Expect.equal (NativeSettingsFodexFunV300.fromArguments ctx updated |> required) next "canonical flags")
    testCase "active initial AGY without SID and provider mismatch fail before catalog" <| fun () -> withNode(fun node ->
        setup node unavailable
        let input sid busy=node,ctx,args "agy",sid,busy,state "old" "high","gemini-4-hydrogen-high","high",CancellationToken.None
        Expect.stringContains (pair node (input None true) |> required |> wait |> errorMessage) "尚無真實 native SID" "no hidden retry/cancel"
        Expect.stringContains (pair node (input (Some(NativeCodexSessionId "wrong")) false) |> required |> wait |> errorMessage) "does not belong" "typed SID")
    testCase "invalid pair and unavailable catalog stay distinguishable with no setting mutation" <| fun () -> withNode(fun node ->
        setup node fresh
        let current=state "gemini-4-hydrogen-high" "high"
        let input=node,ctx,args "agy",None,false,current,"gemini-4-hydrogen-medium","high",CancellationToken.None
        Expect.stringContains (pair node input |> required |> wait |> errorMessage) "requires effort medium" "strict pair"
        setup node unavailable
        Expect.equal (pair node input |> required |> wait |> errorMessage) "模型清單暫時無法取得" "do not interpret outage as removed model"
        Expect.equal current (state "gemini-4-hydrogen-high" "high") "immutable state")
]
#if INTERACTIVE
if runTestsWithCLIArgs [] [||] tests<>0 then failwith "NativeModelChangeFodexFunV101Tests failed"
#endif
