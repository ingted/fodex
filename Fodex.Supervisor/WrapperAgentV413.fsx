// 2026-12-07 model migration: new native factory and owner validation/persistence boundary; existing lifecycle retained.
#if INTERACTIVE
#load "SupervisorReferences.fsx"
#endif

namespace Fodex.Supervisor

open System
open System.Collections.Generic
open System.Diagnostics
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open Akka.Actor
open Akka.FSharp
open LoggerUtil
open Fodex.Supervisor.Contracts.Concepts
open Fodex.Supervisor.Contracts.AliasMod
open Fodex.Supervisor.Contracts.CommandMod
open Fodex.Supervisor.Contracts.CoreMod

/// 保留 wrapper 的 turn/draft/COT 狀態機；多 participant 的生命週期交給 loop 管理。
// Reuse the shared WrapperCreationV403 declared in V411.
type WrapperStopCompletionV413 = WrapperStopCompletionV413 of Result<int,exn>

[<AutoOpen>]
module WrapperAgentV413 =
    let required = ReActLoopHandlerV300.required

    /// mode 決定有沒有 sub wrapper；type 決定該 participant 使用 Codex 還是 agy。
    /// 例：SubagentsWithType(2,Some Raw,Some Agy,None) 必須變成 RawWithType Agy，
    /// 不能只保留 Raw。None 則留給 coordinator 使用既有 --subagent-type 預設。
    /// 一般 wrapper 指令與 MCP lifecycle 共用這個轉換，避免兩條路徑再次分歧。
    let subagentCreation defaultMode command =
        let count,mode,agentType,instruction =
            match command with
            | WrapperCommandV300.Subagents(count,mode,instruction) -> count,mode,None,instruction
            | WrapperCommandV300.SubagentsWithType(count,mode,agentType,instruction) -> count,mode,agentType,instruction
            | _ -> invalidArg "command" "Expected a subagent creation command"
        let baseMode = mode |> Option.defaultValue defaultMode
        let chosen =
            match agentType,baseMode with
            | Some engine,(SubagentModeV300.Raw | SubagentModeV300.RawWithType _) -> SubagentModeV300.RawWithType engine
            | Some engine,(SubagentModeV300.Wrapper | SubagentModeV300.WrapperWithType _) -> SubagentModeV300.WrapperWithType engine
            | None,mode -> mode
        count,chosen,instruction

    /// Args 仍經 Argu。新建 COT/main 不帶 SupervisorArgument.Resume_Session；同身分重綁才可明確指定原 sid。
    let nativeArguments ctx text purpose (settings: NativeSettingsV300 option) resume =
        let options = SupervisorArgs.parseText ctx text |> required
        let items = options.GetAllResults() |> List.filter (function
            | SupervisorArgument.Role _ | SupervisorArgument.Resume_Session _ -> false
            | SupervisorArgument.Model _ | SupervisorArgument.Effort _ when settings.IsSome -> false
            | _ -> true)
        let items = items @ [SupervisorArgument.Role purpose] @ (resume |> Option.map(SupervisorArgument.Resume_Session >> List.singleton) |> Option.defaultValue [])
        let items = match settings with Some value -> items @ [SupervisorArgument.Model value.Model;SupervisorArgument.Effort value.Effort] | None -> items
        let flags = settings |> Option.defaultWith(fun () -> NativeSettingsFodexFunV300.fromArguments ctx text |> required)
        SupervisorArgs.format items + sprintf " --fast %b --memory %b" flags.Fast flags.Memory

    /// 單一 wrapper 對應單一 actor。所有 long-running native 工作以 completion message 回 owner，
    /// 所以 Console ReadLine、remote request、cancel、draft 編輯可以在生成期間繼續受理。
    let create (((node,loop,cs,ctx,models,session,owner,arguments,transport),lifetime):WrapperCreationV403) =
        try
            let options = ParticipantArgumentsFodexFunV402.parser.ParseCommandLine(
                PL.parseLine ctx [|' '|] (Some '"') None true arguments,ignoreUnrecognized=true,raiseOnUsage=false)
            let defaultMode =
                match options.GetResult(ParticipantArgumentV402.Subagent_Mode,defaultValue="wrapper") with
                | "wrapper" | "wrappers" -> SubagentModeV300.Wrapper
                | "raw" -> SubagentModeV300.Raw
                | value -> invalidArg "subagent-mode" ("Unsupported mode: "+value)
            let nativeDefinition = FodexFunBinding.pin<NativeCreationV400,IAgent<string,obj>> node (Some "4.1.3") FodexFunRegistrationV410.targetServiceNative
            let native (participant,text) =
                let settings = SupervisorArgs.parseText ctx text |> required
                let configuration =
                    match transport with
                    | Mcp when fst owner=1L && settings.GetResult(SupervisorArgument.Role,defaultValue="work")="main" ->
                        let url = options.GetResult ParticipantArgumentV402.Hub_Url
                        NativeAppServerV300.mcpConfiguration(Uri(url.TrimEnd('/')+"/mcp"))
                    | _ -> dict []
                nativeDefinition(node,loop,cs,ctx,models,(participant,text,NativeProcessFodexFunV304.configuration lifetime configuration))
            let subagents (parent,count,mode) = task {
                let kind,provider =
                    match mode with
                    | SubagentModeV300.Wrapper -> ReActParticipantKind.Wrapper,None
                    | SubagentModeV300.Raw -> ReActParticipantKind.RawExec,None
                    | SubagentModeV300.WrapperWithType value -> ReActParticipantKind.Wrapper,Some value
                    | SubagentModeV300.RawWithType value -> ReActParticipantKind.RawExec,Some value
                let requested = match provider with
                                | Some SubagentTypeV300.Agy -> "--native-adapter agy"
                                | Some SubagentTypeV300.Codex -> "--native-adapter exec"
                                | None -> ""
                let! created = loop.CreateParticipants(parent,count,kind,requested)
                return created |> Result.bind(fun participants ->
                    loop.ReadDataFlow session |> Result.map(fun graph ->
                        transport,participants |> Array.map(fun p ->
                            match graph.GetLabel(ReActEndpoint.Participant p) with
                            | ReActNode.Participant info -> info.Name,p
                            | _ -> invalidOp "Created participant has no metadata"))) }
            let manage (action,selected) = task {
                let action = match action with
                             | ParticipantLifecycleV300.Start -> StartParticipant
                             | ParticipantLifecycleV300.Stop -> StopParticipant
                             | ParticipantLifecycleV300.Remove -> RetireParticipant
                let! completed = loop.ControlParticipants(owner,action,selected)
                return completed |> Result.bind(fun results ->
                    let errors = results |> Array.choose(function _,Error error -> Some error | _ -> None)
                    if errors.Length>0 then Error(AggregateException errors :> exn)
                    else Ok(results |> Array.map(fun (p,_) -> sprintf "N=%d %A" (fst p) action) |> String.concat "\n")) }
            let rawControl = loop.PinManagedParticipantChange(Some "4.0.2")
            let rawSettings = loop.PinManagedParticipantSettings(Some "4.0.2")
            let stopOrders = loop.PinParticipantOrderCancellation(Some "4.0.2")
            let parseDefinition = FodexFunBinding.pin<UniContext*string,WrapperCommandV300> node (Some "4.0.0") WrapperCommandFodexFunV300.target
            let parse text = parseDefinition(ctx,text)
            let usage = FodexFunBinding.pin<unit,string> node None WrapperCommandFodexFunV300.targetUsage
            let draftsOperation = FodexFunBinding.pin<DraftInputV300,DraftOutputV300> node None WrapperDraftFodexFunV300.targetOperate
            let settleDrafts = FodexFunBinding.pin<DraftSettlementV300,unit> node None WrapperDraftFodexFunV300.targetSettle
            let prepareModel=FodexFunBinding.pin<NativeModelChangeInputV100,Task<Result<NativeModelChangeOutputV100,exn>>> node (Some "1.0.1") NativeModelChangeFodexFunV101.target
            let prepareSetting=FodexFunBinding.pin<NativeSettingChangeInputV101,Task<Result<NativeModelChangeOutputV100,exn>>> node (Some "1.0.1") NativeModelChangeFodexFunV101.targetSetting
            let loadNativeArguments=FodexFunBinding.pin<string*ReActParticipantSessionId*ReActParticipant,string option> node (Some "4.0.2") ParticipantConfigurationFodexFunV402.targetLoad
            let saveNativeArguments=FodexFunBinding.pin<string*ReActParticipantSessionId*ReActParticipant*string,unit> node (Some "4.0.2") ParticipantConfigurationFodexFunV402.targetSave
            let renderParticipants = FodexFunBinding.pin<ParticipantListingInputV300,string> node (Some "3.0.1") ParticipantListingFodexFunV301.target
            let selectDefinition = FodexFunBinding.pin<UniContext*WrappedReActDataFlow<string>,ContextMessageV300 array> node (Some "4.0.0") WrapperContextFodexFunV300.targetSelect
            let selectContext graph = selectDefinition(ctx,graph)
            let splitContext = FodexFunBinding.pin<ContextMessageV300 array,string array> node None WrapperContextFodexFunV300.targetBatches
            let summaryPrompt = FodexFunBinding.pin<int * int * string,string> node None WrapperContextFodexFunV300.targetSummary
            let handover = FodexFunBinding.pin<int64 * (int * string) array,string> node None WrapperContextFodexFunV300.targetHandover
            let cotPrompt = FodexFunBinding.pin<string * ContextMessageV300 array,string> node None WrapperContextFodexFunV300.targetCot
            let leadership = FodexFunBinding.pin<SubagentPromptV300,string> node None SubagentFodexFunV300.target
            let resultPrompt = FodexFunBinding.pin<int64 * HubResult array,string> node None SubagentFodexFunV301.targetResults
            let subSelection = FodexFunBinding.pin<ParticipantSelectionV300,ReActParticipant array> node None SubagentFodexFunV301.targetSelect
            let subListing = FodexFunBinding.pin<SubagentListingInputV302,string> node (Some "3.0.3") SubagentFodexFunV301.targetList
            let nativeHarness = FodexFunBinding.pin<SubagentTransportV300,string> node (Some "3.0.2") SubagentFodexFunV301.targetHarness
            let selectParticipants = FodexFunBinding.pin<ParticipantSelectionV300,ReActParticipant array> node None ParticipantControlFodexFunV300.targetSelect
            let selectNative = FodexFunBinding.pin<ParticipantSelectionV300,ReActParticipant array> node None ParticipantControlFodexFunV300.targetNative
            let reserve = loop.PinParticipantReservation(Some "3.0.0")
            let lookup = loop.PinParticipantLookup(Some "3.0.0")
            let observe = loop.PinParticipantObservation(Some "3.0.0")
            let replaceMain = loop.PinMainReplacement(Some "3.0.0")
            let captureGraph = loop.PinGraphCapture(Some "3.0.0")
            let pruneGraph = loop.PinGraphPruner(Some "3.0.0")
            let record = loop.PinEventRecorder(Some "3.0.0")
            let route = loop.PinRouteWithReceipt(Some "3.0.0")
            let reportStatus = loop.PinOwnerStatusReporter(Some "3.0.0")
            let showOutput = loop.PinNativeOutputVisibility(Some "3.0.0")
            let traceOutput = loop.PinNativeOutputTrace(Some "3.0.0")
            let hubOrder=FodexFunBinding.pin<IActorRef * int64 * string * string,Task<string>> node None OrderHubFodexFunV301.targetOrder
            let hubReceive=FodexFunBinding.pin<IActorRef * CancellationToken,Task<HubResult array>> node None OrderHubFodexFunV301.targetReceive
            let hubStatus=FodexFunBinding.pin<IActorRef,Task<OrderHubStatus>> node None OrderHubFodexFunV301.targetStatus
            let hubSeal=FodexFunBinding.pin<IActorRef * int64,unit> node None OrderHubFodexFunV301.targetSeal
            let hubWatch=FodexFunBinding.pin<IActorRef * (int64 * HubResult array -> unit),Task<unit>> node None OrderHubFodexFunV301.targetWatch
            let endpoint = ReActEndpoint.Participant
            let mutable facade: IAgent<string,obj> option = None
            let selfSend message = facade.Value.Send(box message) |> ignore
            // 同步 loop/IAgent admission 保留在此 wrapper 自己的 thread，與 native/Proc 的 Pinned 不共用。
            node.Settings.InjectTopLevelFallback(Akka.Configuration.ConfigurationFactory.ParseString
                "fodex-wrapper-v409 { type = PinnedDispatcher, throughput = 1 }")
            let behavior (mailbox:Actor<obj>) =
                let ctx = ActorLogging.withLogger ctx (Akka.Event.Logging.GetLogger(mailbox.Context))
                let drafts,failures = CD<int,string>(),CD<int,string * exn>()
                let mutable draftNumber = 0
                let pending = LinkedList<WrapperJobV300>()
                let auxiliaries = Dictionary<ReActParticipant,WrapperAuxiliaryV300>()
                let nativeAgents = Dictionary<ReActParticipant,IAgent<string,obj>>()
                // 同一wrapper可能同時擁有舊provider的auxiliary及新main，不能全用currentArguments猜provider。
                let nativeArgumentsByParticipant=Dictionary<ReActParticipant,string>()
                // Native restart owns a separate hold from short model/effort cancellation.
                // A callback that releases the latter cannot accidentally release this one.
                let restarting=HashSet<ReActParticipant>()
                let mutable currentArguments=arguments
                // Final actor termination also ends the resources owned by this incarnation.
                // Explicit Stop/Start still preserves logical participant identities.
                mailbox.Defer(fun () ->
                    // StopAgent is the request/reply path. Final actor teardown must not
                    // Ask siblings during ActorSystem termination; their Defer hooks own
                    // process cleanup. The logical SID is retained in the graph/store.
                    for native in nativeAgents.Values |> Seq.toArray do
                        node.Stop(IAgentFodexFunV200.actorRef native.Instance))
                let held = HashSet<ReActParticipant>()
                // gate 涵蓋 read→interrupt→apply；held 只負責 terminal 邊界，兩者用途不同。
                let controls = HashSet<ReActParticipant>()
                let modelCancellation=Dictionary<ReActParticipant,CancellationTokenSource>()
                let deferredStops=ResizeArray<IActorRef>()
                let stopWaiters=ResizeArray<IActorRef>()
                let mutable stoppingNative=false
                let nativeCompactions = HashSet<ReActParticipant>()
                // 多筆新輸入可共同等待一次取消；不讓每個 PumpMain 重複 interrupt。
                let mutable interruptPending = false
                let mutable currentMain: ReActParticipant option = None
                let mutable active: (ReActParticipant * int64 * WrapperJobV300 * int64 * exn option) option = None
                let mutable orderHub:IActorRef option=None
                let receivedBatches=HashSet<int64>()
                let mutable harnessPending=false
                let seal batch=orderHub |> Option.iter(fun hub -> hubSeal(hub,batch) |> required)
                let mutable started = false
                let mutable starting = false
                let mutable epoch = 0L
                let mutable transition: Guid option = None
                let mutable reportedStatus: (int * bool) option = None

                let graph () = loop.ReadDataFlow session |> required
                let agent participant = loop.ResolveParticipant participant |> required
                let post action = selfSend(OwnerContinuation action)
                let finish callback result =
                    try callback result with ex -> ctx.logger.Error("Wrapper callback failed: " + ex.GetType().Name)
                let asyncResult (work: Task<Result<'T,exn>>) continuation =
                    work.ContinueWith(Action<Task<Result<'T,exn>>>(fun task ->
                        let result = if task.IsCanceled then Error(TaskCanceledException() :> exn)
                                     elif task.IsFaulted then Error(task.Exception :> exn) else task.Result
                        post(fun () -> continuation result)),CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default) |> ignore
                let output cause event = route(endpoint owner,ReActEndpoint.Human,event) |> required |> ignore
                let diagnostic cause text = output cause (StdOut(0L,cause,text))
                let reply cause callback result =
                    let text = match result with Ok value -> value | Error (ex: exn) -> "ERROR: " + ex.Message
                    try diagnostic cause text with ex -> ctx.logger.Error("Control output could not be persisted: " + ex.GetType().Name)
                    callback |> Option.iter(fun call -> finish call result)
                let endHuman cause text = output cause (AgentEnd(0L,cause,Message text))
                let snapshotSid participant =
                    // Native 在 thread/start 或 thread.started 後發佈真 sid；None 是正常啟動狀態。
                    match (graph()).GetLabel(endpoint participant) with
                    | ReActNode.Participant {SessionId=Some(NativeCodexSessionId sid)}
                    | ReActNode.Participant {SessionId=Some(NativeAgentSessionId(_,sid))} -> Some sid
                    | _ -> None
                let observeNative participant status =
                    let native = agent participant
                    let sid = match (graph()).GetLabel(endpoint participant) with ReActNode.Participant info -> info.SessionId | _ -> None
                    let address = Akka.Serialization.Serialization.SerializedActorPath(IAgentFodexFunV200.actorRef native.Instance)
                    observe(participant,sid,Some address,status) |> required
                let main () =
                    let view=graph()
                    ReActTopologyFodexFunV301.main(view,owner) |> required
                let requestSettings participant continuation =
                    match (agent participant).Send(box(ReadNativeSettings(fun result -> post(fun () -> continuation result)))) with
                    | Error ex -> continuation(Error ex)
                    | Ok _ -> ()
                /// 冷恢復也依真正 adapter 解讀舊 alias，不能把 AGY args 當 Codex generic args。
                let settingsFromArguments text =
                    SupervisorArgs.parseText ctx text |> Result.bind(fun parsed ->
                        if parsed.GetResult(SupervisorArgument.Native_Adapter,defaultValue="app-server")="agy" then
                            let read=FodexFunBinding.pin<UniContext*string,NativeAgySettingsV300> node (Some "3.0.3") NativeAgySettingsFodexFunV303.targetFromArguments
                            read(ctx,text) |> Result.map(fun value -> {Model=value.Model;Effort=value.Effort;Fast=false;Memory=false})
                        else NativeSettingsFodexFunV300.fromArguments ctx text)
                let interrupt participant continuation =
                    held.Add participant |> ignore
                    match (agent participant).Send(box(InterruptTurn(fun result -> post(fun () -> continuation result)))) with
                    | Error ex -> held.Remove participant |> ignore; continuation(Error ex)
                    | Ok _ -> ()

                let startReservedNative participant purpose settings =
                    let text=nativeArguments ctx currentArguments purpose settings None
                    let native = native(participant,text) |> required
                    loop.UpsertParticipant(participant,native) |> required
                    nativeAgents[participant] <- native
                    nativeArgumentsByParticipant[participant]<-text
                    native.Start() |> required |> ignore
                    observeNative participant ReActParticipantStatus.Idle
                    participant
                let newNative name purpose role settings =
                    let participant = reserve(owner,name,ReActParticipantKind.Native,role,None) |> required
                    startReservedNative participant purpose settings
                let queue job first =
                    if not(started || starting) then invalidOp "Start the wrapper before submitting prompts"
                    if job.Immediate || first then
                        // 插在現有 immediate 後面，避免 AddFirst 把連續輸入反轉。
                        // 設定變更產生的舊工作續作（first）也排在新 user instruction 後面。
                        let mutable next=pending.First
                        while not(isNull next) && next.Value.Immediate do next<-next.Next
                        if isNull next then pending.AddLast job |> ignore else pending.AddBefore(next,job) |> ignore
                    else pending.AddLast job |> ignore
                    selfSend PumpMain
                let enqueue cause text callback first =
                    queue {Cause=cause;Text=text;Complete=callback;Epoch=epoch;Immediate=false} first
                let enqueueImmediate cause text =
                    queue {Cause=cause;Text=text;Complete=None;Epoch=epoch;Immediate=true} false
                    if active.IsSome then interruptPending<-true
                let completeJob job result =
                    job.Complete |> Option.iter(fun callback -> finish callback result)
                    let text = match result with Ok(_,text) -> text | Error ex -> "Turn failed: " + ex.Message
                    endHuman job.Cause text
                let clearQueue (reason: string) =
                    let jobs = pending |> Seq.toArray
                    pending.Clear()
                    interruptPending<-false
                    for job in jobs do completeJob job (Error(OperationCanceledException reason))
                let abandonActive participant (reason: string) =
                    match active with
                    | Some(target,inputId,job,_,_) when target=participant -> seal inputId;active<-None;completeJob job (Error(OperationCanceledException reason))
                    | _ -> ()
                let pump () =
                    if started && transition.IsNone && pending.Count>0 then
                        let view=graph()
                        let target=ReActTopologyFodexFunV301.main(view,owner) |> required
                        let stopped=match view.GetLabel(endpoint target) with ReActNode.Participant info -> info.Status=ReActParticipantStatus.Stopped | _ -> false
                        if not(stopped || controls.Contains target || held.Contains target || restarting.Contains target) then
                            match active with
                            | Some(running,inputId,_,_,_) when running=target && interruptPending ->
                                controls.Add target |> ignore
                                let requestedEpoch=epoch
                                let requestedAt=Stopwatch.GetTimestamp()
                                ctx.logger.Info(sprintf "FODEX_MAIN_INTERRUPT requested N=%d input=%d" (fst target) inputId)
                                interrupt target (fun result ->
                                    held.Remove target |> ignore
                                    controls.Remove target |> ignore
                                    ctx.logger.Info(sprintf "FODEX_MAIN_INTERRUPT completed N=%d ok=%b elapsedMs=%.3f"
                                                        (fst target) (Result.isOk result) (Stopwatch.GetElapsedTime(requestedAt).TotalMilliseconds))
                                    if requestedEpoch=epoch then
                                        interruptPending<-false
                                        match result with
                                        | Ok _ ->
                                            // held 保留舊 active 直到 native 確認 terminal；下一輪沿用原 participant/sid。
                                            match active with
                                            | Some(current,currentInput,_,_,_) when current=target && currentInput=inputId ->
                                                abandonActive target "Interrupted by new user prompt"
                                                observeNative target ReActParticipantStatus.Idle
                                            | _ -> ()
                                        | Error ex ->
                                            // 不能取消就明確拒絕這批插入；不偷偷等到舊回合結束才執行，也不重試。
                                            let mutable item=pending.First
                                            while not(isNull item) do
                                                let next=item.Next
                                                if item.Value.Immediate then
                                                    let job=item.Value
                                                    pending.Remove item
                                                    reply job.Cause None (Error ex)
                                                    completeJob job (Error ex)
                                                item<-next
                                    selfSend PumpMain)
                            | None ->
                                interruptPending<-false
                                let job=pending.First.Value
                                pending.RemoveFirst()
                                try
                                    (agent target).Start() |> required |> ignore
                                    let input=if harnessPending then (nativeHarness transport |> required)+"\n\n"+job.Text else job.Text
                                    let saved=route(endpoint owner,endpoint target,AgentWork(0L,job.Cause,ParticipantInput(StartTurn,input,Some owner))) |> required
                                    harnessPending<-false
                                    active<-Some(target,ReActJsonV301.streamIdOf saved,job,Stopwatch.GetTimestamp(),None)
                                    observeNative target ReActParticipantStatus.Running
                                with ex -> completeJob job (Error ex);selfSend PumpMain
                            | _ -> ()

                // 每批 compact 都新建 COT sid；不把前一批的上下文堆到同一個 COT session。
                let auxiliary cause name purpose text completed =
                    try
                        let role = if purpose="cot" then Some ReActRelation.Cot else None
                        let participant = newNative name purpose role None
                        match snapshotSid participant,currentMain |> Option.bind snapshotSid with
                        | Some a,Some b when a=b -> invalidOp "Auxiliary participant reused main session"
                        | _ -> ()
                        let saved = route(endpoint owner,endpoint participant,AgentWork(0L,cause,ParticipantInput(StartTurn,text,Some owner))) |> required
                        auxiliaries.Add(participant,{Cause=cause;InputId=ReActJsonV301.streamIdOf saved;Text=text;Purpose=purpose;Epoch=epoch;Completed=completed;Failed=None})
                        observeNative participant ReActParticipantStatus.Running
                        participant
                    with ex -> completed(Error ex);raise ex

                let readParticipantSettings (view:WrappedReActDataFlow<string>) includeParticipant =
                    // wrapper 與其 main 列會指向同一 native；每個 native 只讀一次。
                    // 所有讀取並行、有期限。只傳 ReadNativeSettings，不送 prompt/StartTurn。
                    let reads=Dictionary<ReActParticipant,Task<Result<NativeSettingsV300 * bool,exn>>>()
                    let read target = task {
                        try
                            let work=
                                match view.GetLabel(endpoint target) with
                                | ReActNode.Participant info when info.Kind=ReActParticipantKind.RawExec -> rawSettings target
                                | _ ->
                                    // 恢復的 graph 身分不表示本次程序已 Start 該 sub。
                                    // 查清單採 optional lookup，避免 Resolve 的 FodexFun 先記錄 Error stack。
                                    // 例：歷史 N=6 尚未啟動時保留 N/SID，提示 /start(6)，不建立 actor 或 Codex。
                                    match lookup target with
                                    | Error ex -> Task.FromResult(Error ex)
                                    | Ok None -> Task.FromResult(Error(InvalidOperationException(sprintf "Not started in this process; use /start(%d)" (fst target)) :> exn))
                                    | Ok(Some native) ->
                                        let response=TaskCompletionSource<Result<NativeSettingsV300 * bool,exn>>(TaskCreationOptions.RunContinuationsAsynchronously)
                                        match native.Send(box(ReadNativeSettings(fun result -> response.TrySetResult result |> ignore))) with
                                        | Error ex -> response.TrySetResult(Error ex) |> ignore
                                        | Ok _ -> ()
                                        response.Task
                            return! work.WaitAsync(TimeSpan.FromSeconds 5.)
                        with ex -> return Error ex }
                    let queries=ReActTopologyFodexFunV301.participants view
                                |> Array.filter(fun (p,info) -> info.Status<>ReActParticipantStatus.Retired && includeParticipant p)
                                |> Array.map(fun (participant,_) ->
                        let work=
                            match ReActTopologyFodexFunV301.main(view,participant) with
                            | Error ex -> Task.FromResult(Error ex)
                            | Ok target ->
                                match reads.TryGetValue target with
                                | true,work -> work
                                | _ -> let work=read target in reads.Add(target,work);work
                        task { let! result=work
                               return participant,result })
                    Task.WhenAll queries

                let listParticipants cause callback =
                    let view=graph()
                    asyncResult (task { let! rows=readParticipantSettings view (fun _ -> true)
                                        return renderParticipants(view,rows) }) (reply cause callback)

                let controlTarget selector =
                    let view=graph()
                    let selected = match selector with
                                   | ParticipantSelectorV300.Main -> owner
                                   | ParticipantSelectorV300.Number n -> ReActTopologyFodexFunV301.resolve(view,n) |> required
                                   | _ -> invalidOp "Expand multi-participant selectors before individual control"
                    let leaf = ReActTopologyFodexFunV301.main(view,selected) |> required
                    let parent = ReActTopologyFodexFunV301.relations view |> Array.pick(fun (source,target,role) ->
                        if target=endpoint leaf && role=ReActRelation.Owns then match source with ReActEndpoint.Participant p -> Some p | _ -> None else None)
                    leaf,parent

                let forwardControl cause original callback target parent command =
                    let view=graph()
                    match view.GetLabel(endpoint target) with
                    | ReActNode.Participant info when info.Kind=ReActParticipantKind.RawExec ->
                        asyncResult (rawControl(target,command)) (reply cause callback)
                        true
                    | _ when parent<>owner ->
                        // parent 的 main 是 root 眼中的 sub；轉交 owner 後用其本機 /stop main，避免再展開整張圖。
                        let text=match command with WrapperCommandV300.StopMain -> "/stop main" | _ -> original
                        // 控制轉交不是新的人類輸入；沿用原始 causedBy，巢狀 wrapper 不再新增 HumanInit。
                        (agent parent).Send(box(ForwardedWrapperCommand(cause,text,fun result -> post(fun () -> reply cause callback result)))) |> required |> ignore
                        true
                    | _ -> false

                let beginControl target cause callback =
                    // replacement 與 settings/cancel 都操作舊 main；兩者必須互斥，
                    // 否則 settings 的 continuation 可能在 Main role 已切換後才入列。
                    if (transition.IsNone || target<>main()) && not(restarting.Contains target) && controls.Add target then true else
                    reply cause callback (Error(InvalidOperationException(sprintf "Participant %d control is busy; wait for its acknowledgement" (fst target))))
                    false
                let controlReply target cause callback result =
                    controls.Remove target |> ignore
                    match modelCancellation.TryGetValue target with
                    | true,cancel -> modelCancellation.Remove target |> ignore;cancel.Dispose()
                    | _ -> ()
                    reply cause callback result
                    if controls.Count=0 then
                        for sender in deferredStops do mailbox.Self.Tell(StopAgent,sender)
                        deferredStops.Clear()
                    selfSend PumpMain // 設定／取消期間收到的新 prompt 現在可以繼續處理。

                // 所有設定共用同一取消/套用/續作路徑；model pair只提供已驗證的setter。
                // controls涵蓋read、catalog、SQL、interrupt、apply及續作入列，held只保護terminal邊界。
                let applyNativeChange cause callback target interruptActive (proposed:NativeSettingsV300) setter =
                    let reply=controlReply target
                    let apply (continueJob: WrapperJobV300 option) (continueAuxiliary: WrapperAuxiliaryV300 option) =
                        setter (fun result ->
                            held.Remove target |> ignore
                            match result with
                            | Error ex ->
                                abandonActive target "Settings update failed after interruption"
                                match continueAuxiliary with
                                | Some work -> auxiliaries.Remove target |> ignore;finish work.Completed (Error ex)
                                | None -> ()
                                reply cause callback (Error ex)
                            | Ok () ->
                                match continueJob with
                                | Some job ->
                                    active<-None
                                    let text="請接續此 session 尚未完成的工作；先核對已完成結果，不要重做已完成的工具副作用。\n原始工作目標：\n"+job.Text
                                    enqueue job.Cause text job.Complete true
                                | None -> ()
                                match continueAuxiliary with
                                | Some work ->
                                    (agent target).Start() |> required |> ignore
                                    let text="請接續此 session 尚未完成的工作；先核對已完成結果，不要重做已完成的工具副作用。\n原始工作目標：\n"+work.Text
                                    let saved=route(endpoint owner,endpoint target,AgentWork(0L,work.Cause,ParticipantInput(StartTurn,text,Some owner))) |> required
                                    auxiliaries[target]<-{work with InputId=ReActJsonV301.streamIdOf saved;Text=text;Failed=None}
                                | None -> ()
                                reply cause callback (Ok(sprintf "Settings acknowledged for next turn: participant=%d model=%s effort=%s fast=%b memory=%b" (fst target) proposed.Model proposed.Effort proposed.Fast proposed.Memory)))
                    if interruptActive then
                        if (snapshotSid target).IsNone then reply cause callback (Error(InvalidOperationException "目前回合尚無真實 native SID；保留現有工作，待 SID 出現後再重試")) else
                        let job=active |> Option.bind(fun (participant,_,job,_,_) -> if participant=target then Some job else None)
                        let aux=match auxiliaries.TryGetValue target with true,work -> Some work | _ -> None
                        interrupt target (function
                            | Error error -> held.Remove target |> ignore;reply cause callback (Error error)
                            | Ok _ -> apply job aux)
                    else apply None None

                /// ReActLoop的model API最後回到真正owner；wrapper只操作自己的native，不跨owner偷改。
                let changeOwnedSettings cause callback target proposal interruptActive =
                    let view=graph()
                    let parent=ReActTopologyFodexFunV301.relations view |> Array.tryPick(fun (source,child,relation) ->
                        if child=endpoint target && relation=ReActRelation.Owns then Some source else None)
                    if parent<>Some(endpoint owner) then reply cause callback (Error(InvalidOperationException "Native model change must run on its wrapper owner"))
                    elif beginControl target cause callback then
                        let cancellation=new CancellationTokenSource()
                        modelCancellation[target]<-cancellation
                        // 冷service只有graph Main metadata，不Resolve一個尚不存在的IAgent。
                        // 有live actor時設定由actor回報；無live actor時由已保存argv提供舊設定。
                        let live=match view.GetLabel(endpoint target) with ReActNode.Participant info -> info.ActorAddress.IsSome | _ -> false
                        let readCurrent continuation=
                            if live then requestSettings target continuation
                            else continuation(settingsFromArguments currentArguments |> Result.map(fun settings -> settings,false))
                        readCurrent (function
                            | Error error -> controlReply target cause callback (Error error)
                            | Ok(current,isActive) ->
                                let fallback=match nativeArgumentsByParticipant.TryGetValue target with true,value -> value | _ -> currentArguments
                                let sid=match view.GetLabel(endpoint target) with ReActNode.Participant info -> info.SessionId | _ -> None
                                // SQL load與外部catalog在worker；owner mailbox仍能接收End、list與控制busy回覆。
                                let work=Task.Run(fun () -> task {
                                    try
                                        let previous=loadNativeArguments(cs,session,target) |> required |> Option.defaultValue fallback
                                        let current=if live then current else settingsFromArguments previous |> required
                                        let! prepared=
                                            match proposal with
                                            | Choice1Of2(model,effort) -> FodexFunBinding.invokeAsync prepareModel (node,ctx,previous,sid,isActive,current,model,effort,cancellation.Token)
                                            | Choice2Of2 change -> FodexFunBinding.invokeAsync prepareSetting (node,ctx,previous,sid,isActive,current,change,cancellation.Token)
                                        return prepared |> Result.map(fun (catalog,proposed,updated) -> catalog,proposed,previous,updated)
                                    with error -> return Error error })
                                asyncResult work (function
                                    | Error error -> controlReply target cause callback (Error error)
                                    | Ok(catalog,proposed,previous,updated) ->
                                        let setter respond =
                                            // 先保存重啟時要採用的參數，才套用已驗證的pair；套用失敗還原參數並明確報錯。
                                            asyncResult (Task.Run(fun () -> saveNativeArguments(cs,session,target,updated))) (function
                                                | Error error -> respond(Error error)
                                                | Ok() ->
                                                    let accepted result=
                                                        match result with
                                                        | Ok() ->
                                                            nativeArgumentsByParticipant[target]<-updated
                                                            // 與provider adoption相同：此欄保存有效main native參數。
                                                            // wrapper的hub/subagent選項仍由建構時options/manager持有。
                                                            if currentMain=Some target || ReActTopologyFodexFunV301.main(view,owner)=Ok target then
                                                                currentMain<-Some target
                                                                currentArguments<-updated
                                                            respond(Ok())
                                                        | Error error ->
                                                            asyncResult (Task.Run(fun () -> saveNativeArguments(cs,session,target,previous))) (function
                                                                | Ok() -> respond(Error error)
                                                                | Error rollback -> respond(Error(AggregateException(error,rollback) :> exn)))
                                                    if not live then accepted(Ok()) else
                                                    // Main 的 Fast 仍可只設定下一輪；有中斷需求或 idle 時，
                                                    // 將 Fresh catalog 一併交給既有 native 套用邊界。
                                                    let respond result=post(fun () -> accepted result)
                                                    let message=if isActive && not interruptActive then box(SetNativeSettings(proposed,respond))
                                                                else box(SetValidatedNativePair(catalog,proposed,respond))
                                                    match (agent target).Send message with
                                                    | Ok _ -> ()
                                                    | Error error -> accepted(Error error))
                                        applyNativeChange cause callback target (isActive && interruptActive) proposed setter))

                // ReActLoop.SetNativeModel 的完整 pair 操作與單欄指令共用同一 owner/persist 邊界。
                let changeOwnedModel cause callback target model effort =
                    changeOwnedSettings cause callback target (Choice1Of2(model,effort)) true

                let changeSettings cause original callback selector change =
                    let target,parent=controlTarget selector
                    if parent<>owner then
                        // 遠端／nested 的設定由真正 wrapper owner 讀 argv、查 catalog 及保存。
                        (agent parent).Send(box(ForwardedWrapperCommand(cause,original,fun result -> post(fun () -> reply cause callback result)))) |> required |> ignore
                    else
                        match (graph()).GetLabel(endpoint target) with
                        | ReActNode.Participant info when info.Kind=ReActParticipantKind.RawExec ->
                            asyncResult (rawControl(target,WrapperCommandV300.Settings(selector,change))) (reply cause callback)
                        | _ ->
                            let interruptActive=match change,selector with
                                                | (SettingChangeV300.Model _ | SettingChangeV300.Effort _),_ -> true
                                                | _,ParticipantSelectorV300.Number _ -> true
                                                | _ -> false
                            changeOwnedSettings cause callback target (Choice2Of2 change) interruptActive

                let cancel cause original callback selector clearPending =
                    let target,parent = controlTarget selector
                    let command = if clearPending then WrapperCommandV300.StopMain else WrapperCommandV300.Cancel(ParticipantSelectorV300.Number(fst target))
                    if not(forwardControl cause original callback target parent command) && (nativeCompactions.Contains target || beginControl target cause callback) then
                        let reply = controlReply target
                        if clearPending && target=main() then epoch<-epoch+1L;clearQueue "Stopped before dispatch"
                        interrupt target (fun result ->
                            held.Remove target |> ignore
                            match result with
                            | Error ex -> reply cause callback (Error ex)
                            | Ok _ ->
                                abandonActive target "Cancelled by user"
                                match auxiliaries.TryGetValue target with
                                | true,work -> auxiliaries.Remove target |> ignore;finish work.Completed (Error(OperationCanceledException "Auxiliary cancelled by user"))
                                | _ -> ()
                                // Cancel 不是 Stop：普通取消後，既有待辦仍可繼續；原本已停止的則維持停止。
                                let status=match (graph()).GetLabel(endpoint target) with
                                           | ReActNode.Participant info when info.Status=ReActParticipantStatus.Stopped -> ReActParticipantStatus.Stopped
                                           | _ -> ReActParticipantStatus.Idle
                                observeNative target status
                                reply cause callback (Ok(sprintf "Cancelled participant %d; session retained" (fst target)))
                                selfSend PumpMain)

                let compactNative cause original callback selector =
                    let target,parent=controlTarget selector
                    let command=WrapperCommandV300.NativeCompact selector
                    if not(forwardControl cause original callback target parent command) && beginControl target cause callback then
                        let timer=Diagnostics.Stopwatch.StartNew()
                        ctx.logger.Info(sprintf "FODEX_NATIVE_COMPACT owner begin N=%d cause=%d" (fst target) cause)
                        nativeCompactions.Add target |> ignore
                        let complete result =
                            nativeCompactions.Remove target |> ignore
                            held.Remove target |> ignore
                            ctx.logger.Info(sprintf "FODEX_NATIVE_COMPACT owner completed N=%d cause=%d elapsedMs=%d ok=%b" (fst target) cause timer.ElapsedMilliseconds (Result.isOk result))
                            controlReply target cause callback result
                        interrupt target (function
                            | Error ex -> complete(Error ex)
                            | Ok _ ->
                                ctx.logger.Info(sprintf "FODEX_NATIVE_COMPACT owner interrupted N=%d cause=%d elapsedMs=%d" (fst target) cause timer.ElapsedMilliseconds)
                                abandonActive target "Interrupted for native context compaction"
                                match auxiliaries.TryGetValue target with
                                | true,work -> auxiliaries.Remove target |> ignore;finish work.Completed (Error(OperationCanceledException "Auxiliary interrupted for native compact"))
                                | _ -> ()
                                let finished result=post(fun () ->
                                    complete(result |> Result.map(fun () -> sprintf "N=%d native compact completed; Codex SID retained" (fst target))))
                                match (agent target).Send(box(CompactNative finished)) with
                                | Error ex -> complete(Error ex)
                                | Ok _ -> ())

                let beginReplacement cause compact callback =
                    if transition.IsSome || (currentMain |> Option.exists(fun target -> controls.Contains target || restarting.Contains target)) then invalidOp "Main settings/control or compact/restart is already in progress"
                    let oldMain=main()
                    if controls.Contains oldMain then invalidOp "Main control is busy; wait for its acknowledgement before compact/restart"
                    let token=Guid.NewGuid()
                    transition<-Some token
                    let mutable candidate:ReActParticipant option=None
                    let mutable summaryCoverage:(int64 * int64 array) option=None
                    let fail ex =
                        if transition=Some token then
                            transition<-None
                            held.Remove oldMain |> ignore
                            let cleanup =
                                try
                                    candidate |> Option.iter(fun participant ->
                                        match nativeAgents.TryGetValue participant with
                                        | true,native -> native.Stop() |> required |> ignore
                                        | _ -> ()
                                        auxiliaries.Remove participant |> ignore
                                        observe(participant,None,None,ReActParticipantStatus.Retired) |> required)
                                    ex
                                with cleanupError -> AggregateException("Replacement failed; candidate cleanup also failed",[|ex;cleanupError|]) :> exn
                            reply cause callback (Error cleanup)
                            selfSend PumpMain
                    let replace settings text =
                        if transition=Some token then
                            try
                                // 先保留候選 N，factory/Start 失敗時也能清理；Main role 到 switch 才原子更換。
                                let replacement=reserve(owner,"main",ReActParticipantKind.Native,None,None) |> required
                                candidate<-Some replacement
                                startReservedNative replacement "main" (Some settings) |> ignore
                                let switch () =
                                    observeNative replacement ReActParticipantStatus.Idle
                                    replaceMain(owner,replacement) |> required
                                    currentMain<-Some replacement
                                    transition<-None
                                    (agent oldMain).Stop() |> ignore
                                    let message=sprintf "Main replaced: N=%d sid=%A" (fst replacement) ((agent replacement).GetSessionId() |> required)
                                    // 已切換的 main 不再是失敗候選；checkpoint 失敗只保留原 graph，不能停止新 main。
                                    let result =
                                        match summaryCoverage with
                                        | None -> Ok message
                                        | Some(watermark,covered) ->
                                            pruneGraph(owner,watermark,covered)
                                            |> Result.map(fun removed -> sprintf "%s; graph compacted through %d, removed %d edges" message watermark removed)
                                            |> Result.mapError(fun ex -> InvalidOperationException(message + "; graph checkpoint failed, unpruned graph retained",ex) :> exn)
                                    reply cause callback result
                                    selfSend PumpMain
                                // app-server 已取得新 sid；exec 須跑一次不帶舊歷史的初始化才有真實 sid。
                                match text,snapshotSid replacement with
                                | None,Some _ -> switch()
                                | _ ->
                                    let prompt=defaultArg text "你是新的 main participant；這是初始化，不包含舊對話。請只回覆 READY，然後等待使用者指示。"
                                    let saved=route(endpoint owner,endpoint replacement,AgentWork(0L,cause,ParticipantInput(StartTurn,prompt,Some owner))) |> required
                                    let completed = function
                                        | Ok _ -> if transition=Some token then try switch() with ex -> fail ex
                                        | Error ex -> fail ex
                                    auxiliaries.Add(replacement,{Cause=cause;InputId=ReActJsonV301.streamIdOf saved;Text=prompt;Purpose="main";Epoch=epoch;Failed=None;Completed=completed})
                            with ex -> fail ex
                    requestSettings oldMain (function
                        | Error ex -> fail ex
                        | Ok(settings,_) ->
                            interrupt oldMain (function
                                | Error ex -> fail ex
                                | Ok _ ->
                                    held.Remove oldMain |> ignore
                                    abandonActive oldMain "Main interrupted for replacement"
                                    epoch<-epoch+1L
                                    if not compact then replace settings None else
                                    try
                                        let watermark,view=captureGraph() |> required
                                        let selected=selectContext view |> required
                                        let batches=splitContext selected |> required
                                        summaryCoverage<-Some(watermark,selected |> Array.map(fun message -> message.StreamId))
                                        let summaries=ResizeArray<int * string>()
                                        let rec summarize index =
                                            if transition=Some token then
                                                if index=batches.Length then
                                                    match handover(watermark,summaries.ToArray()) with Ok text -> replace settings (Some text) | Error ex -> fail ex
                                                else
                                                    let prompt=summaryPrompt(index+1,batches.Length,batches[index]) |> required
                                                    auxiliary cause (sprintf "compact-%d" (index+1)) "cot" prompt (function
                                                        | Ok(_,summary) -> summaries.Add((index+1,summary));summarize(index+1)
                                                        | Error ex -> fail ex) |> ignore
                                        summarize 0
                                    with ex -> fail ex))

                /// 範圍/清單先以單一 graph snapshot 決定目標，資源生命週期交給既有 coordinator。
                /// main 的 FIFO/active callback 仍由本 wrapper 收尾，coordinator 不偷持有工作狀態。
                let lifecycle cause callback action selector subOnly =
                    let view=graph()
                    let currentMain=ReActTopologyFodexFunV301.main(view,owner) |> required
                    let selected=selectParticipants(view,owner,selector) |> required
                    let selected=if subOnly && selector=ParticipantSelectorV300.All then selected |> Array.filter(fun p -> p<>owner && p<>currentMain) else selected
                    if subOnly && (selected |> Array.exists(fun p -> p=owner || p=currentMain)) then
                        invalidArg "selector" "Cannot remove root/main or stop main through sub selector; use /stop main or /wrapper_restart"
                    let selected=selected |> Array.map(fun p -> if p=owner then currentMain else p) |> Array.distinct
                    let affected=ParticipantControlFodexFunV300.descendants view selected
                    let hasMain=affected.Contains currentMain
                    if hasMain && (transition.IsSome || controls.Contains currentMain) then invalidOp "Main control is busy"
                    if hasMain then
                        controls.Add currentMain |> ignore
                        if action<>ParticipantLifecycleV300.Start then
                            held.Add currentMain |> ignore
                            epoch<-epoch+1L
                            clearQueue "Main stopped before dispatch"
                    asyncResult (manage(action,selected)) (fun result ->
                        let latest=graph()
                        let unavailable p=match latest.TryGetLabel(endpoint p) with
                                          | Some(ReActNode.Participant info) -> info.Status=ReActParticipantStatus.Stopped || info.Status=ReActParticipantStatus.Retired
                                          | _ -> false
                        if hasMain then
                            controls.Remove currentMain |> ignore
                            held.Remove currentMain |> ignore
                            if unavailable currentMain then abandonActive currentMain "Main stopped"
                        for KeyValue(p,work) in auxiliaries |> Seq.toArray do
                            if affected.Contains p && unavailable p then
                                auxiliaries.Remove p |> ignore
                                finish work.Completed (Error(OperationCanceledException "Auxiliary participant stopped or removed"))
                        if action=ParticipantLifecycleV300.Remove then
                            for p in affected do
                                match latest.TryGetLabel(endpoint p) with
                                | Some(ReActNode.Participant info) when info.Status=ReActParticipantStatus.Retired -> nativeAgents.Remove p |> ignore
                                | _ -> ()
                        reply cause callback result
                        selfSend PumpMain)

                let rec execute cause original callback command =
                    if not started then
                        match command with
                        | WrapperCommandV300.Immediate _ | WrapperCommandV300.Cot _ | WrapperCommandV300.Subagents _ | WrapperCommandV300.SubagentsWithType _
                        | WrapperCommandV300.Compact | WrapperCommandV300.Restart | WrapperCommandV300.SendAll -> invalidOp "Wrapper is stopped; start it before submitting work"
                        | _ -> ()
                    // 一次固定清單並先送齊，再等全部結果。每個 operation 仍經既有 owner/IAgent 控制。
                    let many selector make =
                        let targets=selectNative(graph(),owner,selector) |> required
                        let tasks=targets |> Array.map(fun target ->
                            let completion=TaskCompletionSource<Result<string,exn>>(TaskCreationOptions.RunContinuationsAsynchronously)
                            try
                                let text,one=make(fst target)
                                execute cause text (Some(fun result -> completion.TrySetResult result |> ignore)) one
                            with ex -> completion.TrySetResult(Error ex) |> ignore
                            completion.Task)
                        let combined=task {
                            let! results=Task.WhenAll tasks
                            let text=Array.map2(fun target (result:Result<string,exn>) ->
                                match result with Ok value -> sprintf "N=%d OK %s" (fst target) value | Error ex -> sprintf "N=%d ERROR %s" (fst target) ex.Message) targets results |> String.concat "\n"
                            if Array.exists Result.isError results then return Error(InvalidOperationException text :> exn)
                            else return Ok(if targets.Length=0 then "No native participants selected" else text) }
                        asyncResult combined (reply cause callback)
                    let flag = function None -> "" | Some true -> " on" | Some false -> " off"
                    match command with
                    | WrapperCommandV300.Settings((ParticipantSelectorV300.All | ParticipantSelectorV300.Range _ | ParticipantSelectorV300.Numbers _) as selector,change) ->
                        many selector (fun n ->
                            let name,payload=match change with
                                             | SettingChangeV300.Model value -> "model"," "+value
                                             | SettingChangeV300.Effort value -> "effort"," "+value
                                             | SettingChangeV300.Fast value -> "fast",flag value
                                             | SettingChangeV300.Memory value -> "memory",flag value
                            sprintf "/%s(%d)%s" name n payload,WrapperCommandV300.Settings(ParticipantSelectorV300.Number n,change))
                    | WrapperCommandV300.ShowSettings((ParticipantSelectorV300.All | ParticipantSelectorV300.Range _ | ParticipantSelectorV300.Numbers _) as selector,field) ->
                        many selector (fun n -> sprintf "/%s(%d)%s" field n (if field="fast" || field="memory" then " status" else ""),WrapperCommandV300.ShowSettings(ParticipantSelectorV300.Number n,field))
                    | WrapperCommandV300.ShowOutput((ParticipantSelectorV300.All | ParticipantSelectorV300.Range _ | ParticipantSelectorV300.Numbers _) as selector,enabled) ->
                        many selector (fun n -> sprintf "/show(%d)%s" n (if enabled.IsNone then " status" else flag enabled),WrapperCommandV300.ShowOutput(ParticipantSelectorV300.Number n,enabled))
                    | WrapperCommandV300.Cancel((ParticipantSelectorV300.All | ParticipantSelectorV300.Range _ | ParticipantSelectorV300.Numbers _) as selector) ->
                        many selector (fun n -> sprintf "/cancel(%d)" n,WrapperCommandV300.Cancel(ParticipantSelectorV300.Number n))
                    | WrapperCommandV300.NativeCompact((ParticipantSelectorV300.All | ParticipantSelectorV300.Range _ | ParticipantSelectorV300.Numbers _) as selector) ->
                        many selector (fun n -> sprintf "/native_compact(%d)" n,WrapperCommandV300.NativeCompact(ParticipantSelectorV300.Number n))
                    | WrapperCommandV300.NativeCompact selector -> compactNative cause original callback selector
                    | WrapperCommandV300.ShowOutput(selector,enabled) ->
                        let number=match selector with ParticipantSelectorV300.Main -> None | ParticipantSelectorV300.Number n -> Some n | _ -> invalidOp "Selector was not expanded"
                        reply cause callback (showOutput(owner,number,enabled))
                    | WrapperCommandV300.TraceOutput enabled -> reply cause callback (traceOutput enabled)
                    | WrapperCommandV300.Immediate text ->
                        enqueueImmediate cause text
                        reply cause callback (Ok(if transition.IsSome then "Prompt accepted; waiting for main replacement"
                                                 elif active.IsSome then "Prompt accepted; interrupting current main turn before continuation"
                                                 else "Prompt accepted for main"))
                    | WrapperCommandV300.Append _ | WrapperCommandV300.Update _ | WrapperCommandV300.Delete _
                    | WrapperCommandV300.Preview | WrapperCommandV300.ClearDrafts | WrapperCommandV300.ClearFailures | WrapperCommandV300.ReviewFailures _ ->
                        let next,_,text=draftsOperation(drafts,failures,draftNumber,command) |> required
                        draftNumber<-next
                        reply cause callback (Ok text)
                    | WrapperCommandV300.SendAll ->
                        let _,batch,text=draftsOperation(drafts,failures,draftNumber,command) |> required
                        if batch.Length=0 then reply cause callback (Ok "No pending drafts") else
                        let result =
                            try
                                if not started then invalidOp "Start the wrapper before submitting drafts"
                                // sendAll 是新的 user 工作，不把 draft 操作本身當成模型 prompt。
                                let saved=record(ReActEndpoint.Human,endpoint owner,HumanInit(0L,HumanPrompt("/wrapper_immediate "+text))) |> required
                                enqueue (ReActJsonV301.streamIdOf saved) text None false
                                Ok ()
                            with ex -> Error ex
                        settleDrafts(drafts,failures,batch,result) |> required
                        reply cause callback (result |> Result.map(fun () -> sprintf "Queued %d draft entries" batch.Length))
                    | WrapperCommandV300.ListParticipants -> listParticipants cause callback
                    | WrapperCommandV300.Help -> reply cause callback (usage ())
                    | WrapperCommandV300.Settings(selector,change) -> changeSettings cause original callback selector change
                    | WrapperCommandV300.ShowSettings(selector,_) ->
                        let target,parent=controlTarget selector
                        if not(forwardControl cause original callback target parent command) then
                            requestSettings target (fun result -> reply cause callback (result |> Result.map(fun (settings,busy) -> sprintf "N=%d next=%A active=%b" (fst target) settings busy)))
                    | WrapperCommandV300.Cancel selector -> cancel cause original callback selector false
                    | WrapperCommandV300.StopMain -> lifecycle cause callback ParticipantLifecycleV300.Stop ParticipantSelectorV300.Main false
                    | WrapperCommandV300.StopParticipants selector -> lifecycle cause callback ParticipantLifecycleV300.Stop selector true
                    | WrapperCommandV300.Start selector -> lifecycle cause callback ParticipantLifecycleV300.Start selector false
                    | WrapperCommandV300.Remove selector -> lifecycle cause callback ParticipantLifecycleV300.Remove selector true
                    | WrapperCommandV300.Cot instruction ->
                        let jobEpoch=epoch
                        let context=selectContext(graph()) |> required
                        let prompt=cotPrompt(instruction,context) |> required
                        auxiliary cause "cot" "cot" prompt (function
                            | Ok(_,conclusion) when jobEpoch=epoch ->
                                let text="[wrapper_cot context yyyy]\n"+conclusion+"\n[human instruction xxxxx]\n"+instruction
                                enqueue cause text None false
                                reply cause callback (Ok "COT completed; conclusion queued for main")
                            | Ok _ -> reply cause callback (Error(OperationCanceledException "Main changed; COT result retained without continuation"))
                            | Error ex -> reply cause callback (Error ex)) |> ignore
                    | WrapperCommandV300.Compact -> beginReplacement cause true callback
                    | WrapperCommandV300.Restart -> beginReplacement cause false callback
                    | (WrapperCommandV300.Subagents _ | WrapperCommandV300.SubagentsWithType _) as command ->
                        let count,chosen,instruction=subagentCreation defaultMode command
                        asyncResult (subagents(owner,count,chosen)) (function
                            | Error ex -> reply cause callback (Error ex)
                            | Ok(transport,children) ->
                                let prompt=leadership(transport,children,instruction) |> required
                                enqueue cause prompt None false
                                reply cause callback (Ok(sprintf "Added %d %A sub participants; existing participants retained; leadership prompt queued" children.Length chosen)))

                let accept text callback existingCause =
                    let mutable cause=defaultArg existingCause 0L
                    try
                        let command=parse text |> required
                        if cause=0L then cause<-record(ReActEndpoint.Human,endpoint owner,HumanInit(0L,HumanPrompt text)) |> required |> ReActJsonV301.streamIdOf
                        execute cause text callback command
                    with ex -> reply cause callback (Error ex)

                let receiveStream ((source,_,event) as edge) =
                    match source with
                    | ReActEndpoint.Participant participant ->
                        let cause = match event with AgentWork(_,cause,_) | AgentCot(_,cause,_) | AgentEnd(_,cause,_) | StdOut(_,cause,_) | StdErr(_,cause,_) -> cause | _ -> -1L
                        let current = active |> Option.filter(fun (target,inputId,_,_,_) -> target=participant && inputId=cause)
                        match event,current with
                        | AgentEnd _,Some(_,inputId,_,_,_) -> seal inputId
                        | _ -> ()
                        let auxiliary = match auxiliaries.TryGetValue participant with true,value when value.InputId=cause -> Some value | _ -> None
                        match current,auxiliary,event with
                        | Some(target,inputId,job,start,_),_,StdErr(_,_,text) -> active<-Some(target,inputId,job,start,Some(InvalidOperationException text))
                        | _,Some work,StdErr(_,_,text) -> auxiliaries[participant]<-{work with Failed=Some(InvalidOperationException text)}
                        | _ -> ()
                        match current,auxiliary,event with
                        | Some _,_,(AgentWork(_,_,data) | AgentCot(_,_,data)) -> output cause (AgentWork(0L,ReActJsonV301.streamIdOf edge,data))
                        | _,Some _,AgentCot(_,_,data) -> output cause (AgentCot(0L,ReActJsonV301.streamIdOf edge,data))
                        | _ -> ()
                        match event with
                        | AgentEnd(_,_,Message text) when not(held.Contains participant) && (current.IsSome || auxiliary.IsSome) ->
                            observeNative participant ReActParticipantStatus.Idle
                            let sid=snapshotSid participant |> Option.defaultValue ""
                            match active,current,auxiliary with
                            | Some(_,_,job,start,error),Some _,_ ->
                                active<-None
                                ctx.logger.Info(sprintf "FODEX_TURN completed N=%d cause=%d elapsedMs=%.3f" (fst participant) job.Cause (Stopwatch.GetElapsedTime(start).TotalMilliseconds))
                                // 沒有 SID 本來就不是成功；保留 terminal 的原始理由，不能蓋成 Codex 錯誤。
                                // 不靠訊息前綴判定成功/失敗，避免把模型正常生成的文字當成控制協議。
                                let result=match error with Some ex -> Error ex | None when sid="" -> Error(InvalidOperationException("Native turn ended without a session identity: "+text)) | None -> Ok(sid,text)
                                completeJob job result
                                selfSend PumpMain
                            | _,_,Some work ->
                                auxiliaries.Remove participant |> ignore
                                let result=match work.Failed with Some ex -> Error ex | None when sid="" -> Error(InvalidOperationException("Auxiliary turn ended without a session identity: "+text)) | None -> Ok(sid,text)
                                if work.Purpose="cot" then
                                    (agent participant).Stop() |> ignore
                                    observeNative participant ReActParticipantStatus.Retired
                                finish work.Completed result
                            | _ -> ()
                        | _ -> ()
                    | _ -> ()

                let hub ()=orderHub |> Option.defaultWith(fun () -> invalidOp "This wrapper has no attached order hub")
                let toolCause ()=active |> Option.map(fun (_,inputId,_,_,_) -> inputId)
                                       |> Option.defaultWith(fun () -> invalidOp "MCP orders/control require an active wrapper native turn")
                let hubTask (work:Task<'T>) convert callback =
                    asyncResult (task {
                        try
                            let! value=work
                            return convert value
                        with ex -> return Error ex }) (finish callback)
                let listSubs callback =
                    let view=graph()
                    let groups=SubagentFodexFunV301.groups view owner
                    let isSub p=groups |> Array.exists(fun (_,_,members) -> members.Contains p)
                    // API 與 /list_participant 共用即時 settings 讀取；不查建構參數來假冒目前 model。
                    // 每個 native 只問一次，讀取並行且各有 5 秒期限；不送生成 prompt。
                    asyncResult (task {
                        let status=hubStatus(hub()) |> required
                        let! rows=readParticipantSettings view isSub
                        let! _,_,_,who=status
                        return subListing(view,owner,who |> Array.map(fun (name,_,_) -> name),rows)
                    }) (finish callback)
                let handleHub message =
                    match message with
                    | ForwardedWrapperCommand(cause,text,callback) ->
                        if cause<=0L then invalidArg "causedBy" "Forwarded control requires a recorded cause"
                        accept text (Some callback) (Some cause)
                    | AttachOrderHub(value,callback) ->
                        if orderHub.IsSome then finish callback (Error(InvalidOperationException "Hub already attached")) else
                        orderHub<-Some value
                        harnessPending<-true
                        hubTask (task { do! (hubWatch(value,(fun (cause,results) -> selfSend(HubBatchCompleted(cause,results)))) |> required)
                                        return () }) Ok callback
                    | MainHubOrder(who,text,callback) ->
                        try hubTask (hubOrder(hub(),toolCause(),who,text) |> required) (fun id -> Ok(JsonSerializer.Serialize {|who=who;orderId=id|})) callback
                        with ex -> finish callback (Error ex)
                    | MainHubReceive callback -> hubTask (hubReceive(hub(),CancellationToken.None) |> required) (HubWireV100.results >> Ok) callback
                    | MainHubStatus callback ->
                        hubTask (hubStatus(hub()) |> required) (fun (accepted,completed,failed,participants) ->
                            Ok(JsonSerializer.Serialize {|accepted=accepted;completed=completed;failed=failed;pending=accepted-completed;
                                                         participants=participants |> Array.map(fun (who,count,sids) -> {|who=who;completed=count;sessionIds=sids|})|})) callback
                    | MainHubList callback -> listSubs callback
                    | MainHubControl(text,callback) ->
                        try
                            let command=parse text |> required
                            let cause=toolCause()
                            let saved=record(endpoint(main()),endpoint owner,AgentWork(0L,cause,Message text)) |> required
                            let cause=ReActJsonV301.streamIdOf saved
                            let withSelected selector operation =
                                let selected=subSelection(graph(),owner,selector) |> required |> Array.map fst |> Array.toList
                                if List.isEmpty selected then finish callback (Ok "No subagents selected")
                                else operation(ParticipantSelectorV300.Numbers selected)
                            match command with
                            | WrapperCommandV300.Start selector -> withSelected selector (fun selected -> lifecycle cause (Some callback) ParticipantLifecycleV300.Start selected true)
                            | WrapperCommandV300.StopParticipants selector -> withSelected selector (fun selected -> lifecycle cause (Some callback) ParticipantLifecycleV300.Stop selected true)
                            | WrapperCommandV300.Cancel selector -> withSelected selector (fun selected -> execute cause text (Some callback) (WrapperCommandV300.Cancel selected))
                            | (WrapperCommandV300.Subagents _ | WrapperCommandV300.SubagentsWithType _) as command ->
                                let count,chosen,_=subagentCreation defaultMode command
                                asyncResult (subagents(owner,count,chosen)) (function
                                    | Error ex -> finish callback (Error ex)
                                    | Ok(_,children) ->
                                        finish callback (Ok(JsonSerializer.Serialize {|created=children |> Array.map(fun (who,p) -> {|who=who;n=fst p|})|})))
                            | _ -> invalidArg "command" "Unsupported MCP lifecycle operation"
                        with ex -> finish callback (Error ex)
                    | HubBatchCompleted(cause,results) ->
                        if not(receivedBatches.Contains cause) then
                            let text=resultPrompt(cause,results) |> required
                            let saved=record(endpoint owner,endpoint owner,AgentWork(0L,cause,Message text)) |> required
                            receivedBatches.Add cause |> ignore
                            if started then enqueue (ReActJsonV301.streamIdOf saved) text None false
                            ctx.logger.Info(sprintf "FODEX_HUB_BATCH batch=%d results=%d status=%s" cause results.Length (if started then "queued-for-native" else "saved-wrapper-stopped"))

                let startWrapper () : Result<int,exn> =
                    try
                        if started then Ok 0 else
                        let existing=ReActTopologyFodexFunV301.relations(graph()) |> Array.tryPick(function
                            | source,ReActEndpoint.Participant p,ReActRelation.Main when source=endpoint owner -> Some p
                            | _ -> None)
                        let participant =
                            match existing with
                            | None -> newNative "main" "main" (Some ReActRelation.Main) None
                            | Some p ->
                                match lookup p |> required with
                                | Some native ->
                                    nativeAgents[p]<-native
                                    native.Start() |> required |> ignore
                                | None ->
                                    let sid=match (graph()).GetLabel(endpoint p) with
                                            | ReActNode.Participant {SessionId=Some(NativeCodexSessionId id)}
                                            | ReActNode.Participant {SessionId=Some(NativeAgentSessionId(_,id))} -> Some id
                                            | _ -> None
                                    let text=nativeArguments ctx currentArguments "main" None sid
                                    let native=native(p,text) |> required
                                    loop.UpsertParticipant(p,native) |> required
                                    nativeAgents[p]<-native
                                    nativeArgumentsByParticipant[p]<-text
                                    native.Start() |> required |> ignore
                                    observeNative p ReActParticipantStatus.Idle
                                p
                        currentMain<-Some participant
                        started<-true
                        observe(owner,Some(WrapperSessionId(snd owner)),Some(Akka.Serialization.Serialization.SerializedActorPath mailbox.Self),ReActParticipantStatus.Idle) |> required
                        Ok 1
                    with ex -> Error ex

                let rec receive () = actor {
                    let! message=mailbox.Receive()
                    try
                        match message with
                        | :? NativeModelPairCallV405 as command ->
                            let (SetOwnedNativeModel((participant,model,effort),completion))=command
                            changeOwnedModel 0L (Some(fun result ->
                                let answer=result |> Result.bind(fun _ ->
                                    match (graph()).GetLabel(endpoint participant) with
                                    | ReActNode.Participant info -> Ok info
                                    | _ -> Error(InvalidOperationException "Changed native metadata is missing" :> exn))
                                completion.TrySetResult answer |> ignore)) participant model effort
                        | :? ParticipantOwnerRestartV403 as command ->
                            match command with
                            | HoldNativeForRestart(participant,reply) ->
                                if controls.Contains participant || nativeCompactions.Contains participant then
                                    reply.TrySetResult(Error(InvalidOperationException "Participant settings/control is busy")) |> ignore
                                else
                                    restarting.Add participant |> ignore
                                    reply.TrySetResult(Ok()) |> ignore
                            | AdoptNativeIncarnation(participant,native,text,reply) ->
                                // 舊 generation 的 End 在 barrier 後會被拒絕；不能靠它清除
                                // active slot。只有 Activate 成功後接管時才結束舊 job，避免
                                // preflight/cancel 失敗時先把仍有效的舊工作抹掉。
                                abandonActive participant "Native provider session replaced"
                                nativeAgents[participant]<-native
                                nativeArgumentsByParticipant[participant]<-text
                                if currentMain=Some participant then currentArguments<-text
                                reply.TrySetResult(Ok()) |> ignore
                            | ReleaseNativeAfterRestart(participant,reply) ->
                                restarting.Remove participant |> ignore
                                post(fun () -> pump())
                                reply.TrySetResult(Ok()) |> ignore
                        | :? WrapperHubInputV301 as command ->
                            // 未 attach、已離線等同步錯誤也必須回覆 caller，不能只寫 log 讓 MCP 永久等候。
                            try
                                if stoppingNative then invalidOp "Wrapper native cleanup is still running"
                                handleHub command
                            with ex ->
                                match command with
                                | AttachOrderHub(_,callback) -> finish callback (Error ex)
                                | MainHubOrder(_,_,callback) | MainHubReceive callback | MainHubStatus callback
                                | MainHubList callback | MainHubControl(_,callback) | ForwardedWrapperCommand(_,_,callback) -> finish callback (Error ex)
                                | HubBatchCompleted _ -> ctx.logger.Error("Automatic result delivery failed: "+ex.Message)
                        | :? WrapperStopCompletionV413 as (WrapperStopCompletionV413 result) ->
                            stoppingNative<-false
                            for recipient in stopWaiters do recipient.Tell result
                            stopWaiters.Clear()
                        | :? AgentCall as call ->
                            match call with
                            | StartAgent ->
                                let sender=mailbox.Sender()
                                let answer result=sender.Tell(result:Result<int,exn>)
                                if stoppingNative then answer(Error(InvalidOperationException "Wrapper native cleanup is still running")) else
                                if started || starting then answer(Ok 0) else
                                if controls.Count>0 then answer(Error(InvalidOperationException "Main configuration/control is busy; retry Start after acknowledgement")) else
                                let existing=ReActTopologyFodexFunV301.relations(graph()) |> Array.tryPick(function
                                    | source,ReActEndpoint.Participant p,ReActRelation.Main when source=endpoint owner -> Some p
                                    | _ -> None)
                                match existing with
                                | None -> answer(startWrapper())
                                | Some participant ->
                                    starting<-true
                                    currentMain<-Some participant
                                    let admittedEpoch=epoch
                                    let work=task {
                                        try
                                            let verify=FodexFunBinding.pin<string*ReActParticipantSessionId*ReActParticipant*UniContext,Task<Result<(NativeSessionIdentity*int64) option,exn>>> node (Some "4.0.3") ParticipantConfigurationFodexFunV403.targetVerifyLegacy
                                            return! verify(cs,session,participant,ctx) |> required
                                        with error -> return Error error }
                                    asyncResult work (fun result ->
                                        starting<-false
                                        if admittedEpoch<>epoch then answer(Error(OperationCanceledException "Wrapper start was superseded")) else
                                        match result with
                                        | Error error ->
                                            clearQueue("Native provider verification failed: "+error.Message)
                                            answer(Error error)
                                        | Ok binding ->
                                            let options=SupervisorArgs.parseText ctx currentArguments |> required
                                            let desired=if options.GetResult(SupervisorArgument.Native_Adapter,defaultValue="app-server")="agy" then "agy" else "codex"
                                            let changed=binding |> Option.exists(fun ((provider,_),_) -> provider<>desired)
                                            if not(changed || restarting.Contains participant) then
                                                let result=startWrapper()
                                                answer result
                                                if Result.isOk result then pump() else clearQueue "Native start failed"
                                            else
                                            currentMain<-Some participant
                                            started<-true
                                            restarting.Add participant |> ignore
                                            let text=nativeArguments ctx currentArguments "main" None None
                                            // Wrapper lifecycle is ready to receive; native readiness is the
                                            // retained loop operation. New jobs stay in this wrapper's FIFO.
                                            let restart=loop.RestartParticipant(participant,desired,text)
                                            asyncResult restart (fun completed ->
                                                match completed with
                                                | Ok _ ->
                                                    nativeAgents[participant]<-agent participant
                                                    restarting.Remove participant |> ignore
                                                    pump()
                                                | Error error ->
                                                    started<-false
                                                    clearQueue("Native handover failed: "+error.Message)
                                                    ctx.logger.Error("Native handover failed: "+error.GetType().Name))
                                            answer(Ok 1))
                            | StopAgent when controls.Count>0 ->
                                // 不阻塞mailbox或在model callback之後復活已停止的native。
                                // 先取消catalog等待；既有control收尾後，再用原sender執行同一StopAgent。
                                for cancellation in modelCancellation.Values do cancellation.Cancel()
                                deferredStops.Add(mailbox.Sender())
                            | StopAgent when stoppingNative -> stopWaiters.Add(mailbox.Sender())
                            | StopAgent ->
                                active |> Option.iter(fun (_,inputId,_,_,_) -> seal inputId)
                                started<-false;starting<-false;transition<-None;epoch<-epoch+1L
                                clearQueue "Wrapper stopped"
                                stoppingNative<-true
                                stopWaiters.Add(mailbox.Sender())
                                active |> Option.iter(fun (target,_,_,_,_) -> abandonActive target "Wrapper stopped")
                                let unfinished=auxiliaries.Values |> Seq.toArray
                                auxiliaries.Clear()
                                for work in unfinished do finish work.Completed (Error(OperationCanceledException "Wrapper stopped"))
                                let children=nativeAgents.Values |> Seq.toArray
                                let view=graph()
                                let main=ReActTopologyFodexFunV301.relations view |> Array.tryPick(function
                                    | source,ReActEndpoint.Participant p,ReActRelation.Main when source=endpoint owner -> Some p
                                    | _ -> None)
                                let managed=selectParticipants(view,owner,ParticipantSelectorV300.All) |> required
                                            |> Array.filter(fun p -> p<>owner && Some p<>main && not(nativeAgents.ContainsKey p))
                                task {
                                    let! results=children |> Array.map(fun native -> task {
                                        try return! native.PinStopAsync(node,Some "3.0.1")()
                                        with error -> return Error error }) |> Task.WhenAll
                                    let errors=ResizeArray<exn>(results |> Array.choose(function Error e -> Some e | _ -> None))
                                    if managed.Length>0 then
                                        let! stopped=manage(ParticipantLifecycleV300.Stop,managed)
                                        match stopped with Error error -> errors.Add error | _ -> ()
                                    let result=if errors.Count=0 then Ok 1 else Error(AggregateException(errors.ToArray()) :> exn)
                                    mailbox.Self.Tell(WrapperStopCompletionV413 result)
                                } |> ignore
                            | ReadSessionId -> mailbox.Sender().Tell(Ok(WrapperSessionId(snd owner)) : Result<AgentSessionId,exn>)
                            | AcquireAgent(participant,args) -> mailbox.Sender().Tell(native(participant,args) |> Result.map(fun native -> native.Instance))
                        | :? WrapperInputV300 as input ->
                            match input with
                            | WrapperRequest(text,callback) -> accept text (Some callback) None
                            | OwnerContinuation action -> action()
                            | PumpMain -> pump()
                            | WrapperOrder(text,cause,ct,callback) ->
                                if ct.IsCancellationRequested then finish callback (Error(OperationCanceledException ct)) else
                                  enqueue cause text (Some callback) false
                                // cancellation 只送命令回 owner；不從 token thread 改 queue／active state。
                                  ct.Register(fun () -> post(fun () ->
                                    match active with
                                    | Some(target,_,job,_,_) when job.Cause=cause -> cancel cause (sprintf "/cancel(%d)" (fst target)) None (ParticipantSelectorV300.Number(fst target)) false
                                    | _ ->
                                        let mutable item=pending.First
                                        while not(isNull item) do
                                            let next=item.Next
                                            if item.Value.Cause=cause then
                                                let job=item.Value
                                                pending.Remove item
                                                completeJob job (Error(OperationCanceledException "Order cancelled before dispatch"))
                                            item<-next)) |> ignore
                        | :? AgentInput as input ->
                            match input with
                            | GetCapabilities respond -> respond(Ok [|CanStartTurn;CanInterruptTurn|])
                            | ProcessPrompt(cause,text) -> accept text None (Some cause)
                            | ReceiveStream edge -> receiveStream edge
                            | RunTurn(StartTurn,message,cause,_) -> enqueue cause (string message) None false
                            | InterruptTurn callback -> cancel 0L "/stop main" (Some(fun result -> callback(result |> Result.map(fun _ -> 1)))) ParticipantSelectorV300.Main true
                            | _ -> ()
                        | :? string as text -> accept text None None
                        | _ -> ctx.logger.Warn "Unsupported wrapper V402 message"
                    with ex -> ctx.logger.Error("Wrapper V402 operation failed: " + ex.Message)
                    let status=pending.Count,(transition.IsSome || starting || restarting.Count>0)
                    if reportedStatus<>Some status then
                        match reportStatus(owner,fst status,snd status) with
                        | Ok () -> reportedStatus<-Some status
                        | Error ex -> ctx.logger.Error("Wrapper status report failed: " + ex.GetType().Name)
                    return! receive () }
                receive ()
            let actorRef = spawnOpt node ("wrapper-v409-"+Guid.NewGuid().ToString("N")) behavior [SpawnOption.Dispatcher "fodex-wrapper-v409"]
            let agent=IAgentFodexFunV200.create<string,obj> node (Wrapper actorRef) arguments ctx
            facade<-Some agent
            Ok agent
        with ex -> Error ex

    /// q 本身不綁定 node/loop/SQL；caller 在 Invoke input 才提供目前的資源。
    let quotation : Microsoft.FSharp.Quotations.Expr<WrapperCreationV403 -> FeasibleT<_,IAgent<string,obj>,exn>> =
        <@ fun _ -> fun input -> create input @>

    [<AutoOpen>]
    module Definitions =
        let builtins = [|
            FodexFunRegistry.declare FodexFunRegistrationV410.targetServiceWrapper (System.Version(4,1,3)) quotation
        |]
