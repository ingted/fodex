#if INTERACTIVE
#load "CompiledFixtureReferences.fsx"
#else
module WrapperAgentV413Tests
#endif
open System
open System.IO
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
open NativeOwnerTestSupportV413

let load node cs session participant=evaluated<string*ReActParticipantSessionId*ReActParticipant,string option> "4.0.2" node ParticipantConfigurationFodexFunV402.targetLoad (cs,session,participant) |> required
let native (loop:ReActLoop<string,obj>) session=loop.ResolveParticipant(main loop session) |> required

let refusedCache:Expr<NativeAgyCacheInputV100 -> FeasibleT<_,Task<Result<unit,exn>>,exn>> =
    <@ fun _ -> fun _ -> Ok(Task.FromResult(Error(InvalidOperationException "cache fixture unavailable" :> exn))) @>

/// 同一個真 native/preflight/loop fixture，比較舊 pin 的誤導訊息與新版保留的原始理由。
/// EnsureAgy 之前就拒絕，故沒有模型生成，也不能憑空建立 SID。
let failureCase version expected = testCase ("preflight without SID via "+version) <| fun () ->
    withOwnerVersion version (fun node _ _ _ owner wrapper _ folder events ->
        FodexFunRegistry.register node "NativeMcpConfiguration.EnsureAgy" (System.Version(1,0,0)) refusedCache
        let ended=task {
            use timeout=new Threading.CancellationTokenSource(TimeSpan.FromSeconds 20.)
            let mutable final=None
            while final.IsNone do
                let! source,_,event=events.Reader.ReadAsync(timeout.Token).AsTask()
                match event with AgentEnd(_,_,Message text) when source=ReActEndpoint.Participant owner -> final<-Some text | _ -> ()
            return final.Value }
        wrapper.Request("do not launch the model") |> wait |> required |> ignore
        let text=ended.GetAwaiter().GetResult()
        Expect.stringContains text expected "preserve the actual failure, without requiring a fabricated SID"
        Expect.isFalse (File.Exists(Path.Combine(folder,"started.ready"))) "preflight refused before process launch")

[<Tests>]
let tests=testSequenced <| testList "Wrapper model owner V413" [
    failureCase "4.1.2" "Completed turn has no Codex sid"
    failureCase "4.1.3" "cache fixture unavailable"
    testCase "AGY model and effort commands persist the complete canonical pair without generation" <| fun () -> withOwner(fun node cs loop session owner wrapper _ folder _ ->
        command loop owner wrapper ("/model "+hydrogen "medium") |> wait |> required |> ignore
        let medium=settings(native loop session) |> fst
        Expect.equal (medium.Model,medium.Effort) (hydrogen "medium","medium") "single Model is canonical"
        command loop owner wrapper "/effort xhigh" |> wait |> required |> ignore
        let next=settings(native loop session) |> fst
        Expect.equal (next.Model,next.Effort) (hydrogen "xhigh","xhigh") "single Effort selects sibling"
        let args=load node cs session (main loop session) |> Option.get
        let parsed=evaluated<LoggerUtil.UniContext*string,NativeAgySettingsV300> "3.0.3" node "NativeAgySettings.FromArguments" (ctx,args) |> required
        Expect.equal (parsed.Model,parsed.Effort) (next.Model,next.Effort) "restart args agree"
        Expect.isFalse (File.Exists(Path.Combine(folder,"started.ready"))) "management is not a model turn")
    testCase "strict pair and AGY unsupported speed fail without native or persistent changes" <| fun () -> withOwner(fun node cs loop session owner wrapper _ folder _ ->
        let leaf=main loop session
        let previous=load node cs session leaf
        Expect.isError (loop.SetNativeModel(owner,hydrogen "medium","high") |> required |> wait) "explicit contradictory pair"
        Expect.isError (command loop owner wrapper "/fast" |> wait) "not a Codex participant"
        Expect.equal ((settings(native loop session) |> fst).Model) (hydrogen "high") "runtime unchanged"
        Expect.equal (load node cs session leaf) previous "no SQL mutation"
        Expect.isFalse (File.Exists(Path.Combine(folder,"started.ready"))) "no CLI")
    testCase "nested wrapper scalar control reaches its owner and leaves root main unchanged" <| fun () -> withOwner(fun node cs loop session owner wrapper _ _ _ ->
        let child=loop.CreateParticipants(owner,1,ReActParticipantKind.Wrapper,"--native-adapter agy --model gemini-4-hydrogen-high --effort high") |> wait |> required |> Array.exactlyOne
        command loop owner wrapper (sprintf "/effort(%d) medium" (fst child)) |> wait |> required |> ignore
        let view=loop.ReadDataFlow session |> required
        let leaf=ReActTopologyFodexFunV301.main(view,child) |> required
        let childSettings=settings(loop.ResolveParticipant leaf |> required) |> fst
        Expect.equal (childSettings.Model,childSettings.Effort) (hydrogen "medium","medium") "nested owner"
        Expect.equal ((settings(native loop session) |> fst).Model) (hydrogen "high") "root independence"
        let saved=load node cs session leaf |> Option.get |> SupervisorArgs.parseText ctx |> required
        Expect.equal (saved.GetResult SupervisorArgument.Model) (hydrogen "medium") "same root persistence scope")
    testCase "SQL rejection returns failure and leaves native settings unchanged" <| fun () -> withOwner(fun node cs loop session owner wrapper _ folder _ ->
        load node cs session (main loop session) |> ignore
        execute cs "ALTER TABLE dbo.FodexParticipantConfiguration ADD CONSTRAINT CK_V413_RejectMedium CHECK(Arguments NOT LIKE '%hydrogen-medium%')"
        Expect.isError (command loop owner wrapper ("/model "+hydrogen "medium") |> wait) "do not acknowledge a failed save"
        Expect.equal ((settings(native loop session) |> fst).Model) (hydrogen "high") "save failed before native apply"
        Expect.isFalse (File.Exists(Path.Combine(folder,"started.ready"))) "no model turn")
    testCase "first active AGY without SID stays running until terminal SID appears" <| fun () -> withOwner(fun _ _ loop session owner wrapper _ folder _ ->
        // 直接測 native 的第一個 turn；wrapper 首輪會加 harness，不能把那個 prompt
        // 誤當成 fixture 的精確 WAIT。IAgent.Send 仍走真 native owner/Proc/SQL。
        let agent=native loop session
        agent.Send(box(RunTurn(StartTurn,box "WAIT",0L,None))) |> required |> ignore
        awaitFile(Path.Combine(folder,"started.ready")) |> waitUnit
        Expect.isError (command loop owner wrapper ("/model "+hydrogen "medium") |> wait) "initial SID is not fabricated"
        Expect.isTrue (settings agent |> snd) "generation was not cancelled"
        File.WriteAllText(Path.Combine(folder,"release"),"",Text.UTF8Encoding(false))
        let finished=task {
            // direct native 的 End 路由至其 wrapper；沒有 wrapper order 時不轉 Human sink。
            // 觀察真正 native 的 busy/SID，不要求額外生成一個不存在的 user-facing End。
            use timeout=new Threading.CancellationTokenSource(TimeSpan.FromSeconds 10.)
            while settings agent |> snd do do! Task.Delay(10,timeout.Token) }
        finished |> waitUnit
        let before=(native loop session).GetSessionId() |> required
        command loop owner wrapper ("/model "+hydrogen "medium") |> wait |> required |> ignore
        Expect.equal ((native loop session).GetSessionId() |> required) before "same actual AGY SID")
]
#if INTERACTIVE
;;
if runTestsWithCLIArgs [] [||] tests<>0 then failwith "WrapperAgentV413Tests failed"
#endif
