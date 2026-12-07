#if INTERACTIVE
#load "NativeOwnerTestSupportV412.fsx"
#else
module ModelMigrationPersistenceV101Tests
#endif
open System
open System.IO
open System.Threading.Tasks
open Expecto
open Fodex.Supervisor
open Fodex.Supervisor.Contracts.Concepts
open Fodex.Supervisor.Contracts.CoreMod
open Fodex.Supervisor.Contracts.CommandMod
open ImplementationTestSupportV300
open ImplementationTestSupportV301
open SharedCacheTestSupport

/// 真 SQL／graph restore／不同 node；只替換外部 catalog，沒有生成與偽造的 native SID。
let withFactory cs session arguments action=withNode(fun node ->
    FodexFunctions.initialize()
    FodexFunRegistry.register node "NativeModels.List" (System.Version(1,0,0)) NativeOwnerTestSupportV412.catalogQuotation
    let create=evaluated<FodexAgentCreationV402,FodexAgent<string,obj>> "4.1.4" node FodexAgentFodexFunV414.target
    let factory=create(node,cs,session,[||],Mcp,ServiceWrapperFodexFunV109.freeUrl(),ignore,ignore) |> required
    try
        let loop=factory.CreateReActLoop(node,arguments,ctx) |> required
        let wrapper=factory.CreateWrapper(node,arguments,ctx) |> required
        action node loop wrapper
    finally
        (box factory :?> IAsyncDisposable).DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds 30.) |> waitUnit)

let arguments="--native-adapter agy --model gemini-3.8-flash-high --effort high --native-agy-model gemini-3.8-flash-high --native-agy-effort high --working-directory F:/fodex --sub-codex-model test --sub-codex-effort high --sub-agy-model gemini-4-hydrogen-high --sub-agy-effort high"
let saved node cs session participant=
    evaluated<string*ReActParticipantSessionId*ReActParticipant,string option> "4.0.2" node ParticipantConfigurationFodexFunV402.targetLoad (cs,session,participant) |> required |> Option.get

[<Tests>]
let tests=testSequenced <| testList "Model migration persistence V101" [
    testCase "explicit legacy main migration persists canonical args across different nodes without a turn" <| fun () -> withDatabase(fun cs ->
        let session=Guid.NewGuid(),None
        let root=1L,session
        let mutable main=None
        withFactory cs session arguments (fun node loop wrapper ->
            // 原有 session 已經 Start 過；AGY 的 Start 只建 logical handle，不生成。
            wrapper.PinStartAsync(node,Some "3.0.1")() |> wait |> required |> ignore
            let leaf=loop.SetNativeModel(root,"gemini-4-hydrogen-medium","medium") |> required |> wait |> required
            Expect.isNone leaf.SessionId "no generated SID invented"
            let participant=ReActTopologyFodexFunV301.main(loop.ReadDataFlow session |> required,root) |> required
            main<-Some participant
            let value=SupervisorArgs.parseText ctx (saved node cs session participant) |> required
            Expect.isFalse (value.Contains SupervisorArgument.Native_Agy_Model) "old alias removed"
            Expect.isFalse (value.Contains SupervisorArgument.Native_Agy_Effort) "old effort alias removed")
        withFactory cs session arguments (fun node loop _ ->
            let graph=loop.ReadDataFlow session |> required
            let participant=ReActTopologyFodexFunV301.main(graph,root) |> required
            Expect.equal (Some participant) main "logical N and session preserved"
            Expect.isError (loop.ResolveParticipant participant) "restoration remains cold"
            let parse=evaluated<LoggerUtil.UniContext*string,NativeAgySettingsV300> "3.0.3" node NativeAgySettingsFodexFunV303.targetFromArguments
            let value=parse(ctx,saved node cs session participant) |> required
            Expect.equal (value.Model,value.Effort) ("gemini-4-hydrogen-medium","medium") "new defaults did not overwrite persisted choice"))

    testCase "restored unbound raw validates before materialization and can migrate via its original N" <| fun () -> withDatabase(fun cs ->
        let session=Guid.NewGuid(),None
        let root=1L,session
        let mutable raw=None
        withFactory cs session arguments (fun node loop wrapper ->
            wrapper.PinStartAsync(node,Some "3.0.1")() |> wait |> required |> ignore
            raw<-Some(loop.CreateParticipants(root,1,ReActParticipantKind.RawExec,"--native-adapter agy --model gemini-3.8-flash-high --effort high") |> wait |> required |> Array.exactlyOne))
        withFactory cs session arguments (fun node loop _ ->
            let participant=raw.Value
            let graph=loop.ReadDataFlow session |> required
            let original=match graph.GetLabel(ReActEndpoint.Participant participant) with ReActNode.Participant value -> value | _ -> failtest "raw missing"
            let before=saved node cs session participant
            Expect.isError (loop.SetNativeModel(participant,"gemini-4-hydrogen-medium","high") |> required |> wait) "invalid cold pair"
            Expect.equal (saved node cs session participant) before "no SQL update"
            let unchanged=match (loop.ReadDataFlow session |> required).GetLabel(ReActEndpoint.Participant participant) with ReActNode.Participant value -> value | _ -> failtest "raw removed"
            Expect.equal unchanged.ActorAddress original.ActorAddress "validation did not create a new actor binding"
            let next=loop.SetNativeModel(participant,"gemini-4-hydrogen-xhigh","xhigh") |> required |> wait |> required
            Expect.equal next.Number (fst participant) "same control N"
            Expect.equal next.SessionId original.SessionId "native SID unchanged, including None"
            let parse=evaluated<LoggerUtil.UniContext*string,NativeAgySettingsV300> "3.0.3" node NativeAgySettingsFodexFunV303.targetFromArguments
            let value=parse(ctx,saved node cs session participant) |> required
            Expect.equal (value.Model,value.Effort) ("gemini-4-hydrogen-xhigh","xhigh") "formal owner API updated cold raw configuration"))
]
#if INTERACTIVE
if runTestsWithCLIArgs [] [||] tests<>0 then failwith "ModelMigrationPersistenceV101Tests failed"
#endif
