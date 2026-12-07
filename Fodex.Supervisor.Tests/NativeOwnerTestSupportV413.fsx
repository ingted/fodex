#if INTERACTIVE
#load "SharedCacheTestSupport.fsx"
#load "NativeAgyFixtureV304.fsx"
#load "NativeExecFixtureV304.fsx"
#else
module NativeOwnerTestSupportV413
#endif
open System
open System.Collections.Concurrent
open System.IO
open System.Text.Json
open System.Threading
open System.Threading.Channels
open System.Threading.Tasks
open Akka.Actor
open Microsoft.FSharp.Quotations
open Expecto
open Fodex.Supervisor
open Fodex.Supervisor.Contracts.CommandMod
open Fodex.Supervisor.Contracts.Concepts
open Fodex.Supervisor.Contracts.CoreMod
open ImplementationTestSupportV300
open ImplementationTestSupportV301
open SharedCacheTestSupport

/// 只替代外部目錄與模型 CLI。owner/loop/SQL/Proc Supervisor 與所有新版本 pin 均為產品程式。
let heldCatalogs=ConcurrentDictionary<string,TaskCompletionSource<Result<NativeModelCatalogSnapshotV100,exn>>>()
let enteredCatalogs=ConcurrentDictionary<string,TaskCompletionSource<unit>>()
let hydrogen effort="gemini-4-hydrogen-"+effort
let freshCatalog()=
    Fresh(DateTimeOffset.UtcNow,Array.append
        [|JsonSerializer.SerializeToElement {|id="test";model="test";supportedReasoningEfforts=[|{|reasoningEffort="low"|};{|reasoningEffort="high"|}|];serviceTiers=[|{|id="priority"|}|]|}|]
        [|for effort in ["low";"medium";"high";"xhigh"] -> JsonSerializer.SerializeToElement {|id=hydrogen effort;model=hydrogen effort|}|])
let query (node:FodexNode)=
    match enteredCatalogs.TryGetValue node.Name with true,entered -> entered.TrySetResult() |> ignore | _ -> ()
    match heldCatalogs.TryGetValue node.Name with true,held -> held.Task | _ -> Task.FromResult(Ok(freshCatalog()))
let catalogQuotation:Expr<NativeModelDirectoryInputV100 -> FeasibleT<_,Task<Result<NativeModelCatalogSnapshotV100,exn>>,exn>> =
    <@ fun _ -> fun (node,_,_,_) -> Ok(query node) @>
let ensureQuotation:Expr<NativeAgyCacheInputV100 -> FeasibleT<_,Task<Result<unit,exn>>,exn>> =
    <@ fun _ -> fun _ -> Ok(Task.FromResult(Ok())) @>
let awaitFile path=task {
    use timeout=new CancellationTokenSource(TimeSpan.FromSeconds 10.)
    while not(File.Exists path) do do! Task.Delay(10,timeout.Token) }
let main (loop:ReActLoop<string,obj>) session=ReActTopologyFodexFunV301.main(loop.ReadDataFlow session |> required,(1L,session)) |> required
let settings (agent:IAgent<string,obj>)=
    let reply=TaskCompletionSource<Result<NativeSettingsV300*bool,exn>>(TaskCreationOptions.RunContinuationsAsynchronously)
    agent.Send(box(ReadNativeSettings(fun result -> reply.TrySetResult result |> ignore))) |> required |> ignore
    reply.Task.WaitAsync(TimeSpan.FromSeconds 5.) |> wait |> required
let command (loop:ReActLoop<string,obj>) owner (wrapper:IAgent<string,obj>) text=
    // 控制命令走同 CLI/service 的 WrapperRequest。WrapperOrder 是 hub 的模型 instruction，
    // 刻意不解讀 /syntax；用它測 /model 會把控制字串當成生成 prompt，造成錯誤的測試。
    let reply=TaskCompletionSource<Result<string,exn>>(TaskCreationOptions.RunContinuationsAsynchronously)
    wrapper.Send(box(WrapperRequest(text,fun result -> reply.TrySetResult result |> ignore))) |> required |> ignore
    reply.Task.WaitAsync(TimeSpan.FromSeconds 20.)

let withOwnerVersion version action=withDatabase(fun cs -> withNode(fun node ->
    FodexFunctions.initialize()
    FodexFunRegistry.register node "NativeModels.List" (System.Version(1,0,0)) catalogQuotation
    FodexFunRegistry.register node "NativeMcpConfiguration.EnsureAgy" (System.Version(1,0,0)) ensureQuotation
    let folder=Path.Combine("E:/deletable/fodex-model-migration-20261207/owner-fixtures",Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory folder |> ignore
    node.Settings.InjectTopLevelFallback(Akka.Configuration.ConfigurationFactory.ParseString("fodex.artifacts.root="+JsonSerializer.Serialize(Path.Combine(folder,"service-artifacts"))))
    let previousAgy=Environment.GetEnvironmentVariable NativeAgyFixtureV304.environmentName
    let previousExec=Environment.GetEnvironmentVariable NativeExecFixtureV304.environmentName
    Environment.SetEnvironmentVariable(NativeAgyFixtureV304.environmentName,folder)
    Environment.SetEnvironmentVariable(NativeExecFixtureV304.environmentName,folder)
    let mutable shutdown=(fun () -> ())
    try
        let session=Guid.NewGuid(),None
        let events=Channel.CreateUnbounded<ReActDataStream<string>>()
        let createLoop=evaluated<LoopCreationV301*string,ReActLoop<string,obj>> "4.0.5" node FodexFunRegistrationV301.targetLoop
        let loop=createLoop((node,cs,session,ctx,(fun edge -> events.Writer.TryWrite edge |> ignore)),"--reactloopsharedcache 4.0.5") |> required
#if INTERACTIVE
#if RELEASE
        let executable=Path.Combine(__SOURCE_DIRECTORY__,"bin/Release/net10.0/win-x64/Fodex.Supervisor.Tests.exe")
#else
        let executable=Path.Combine(__SOURCE_DIRECTORY__,"bin/Debug/net10.0/win-x64/Fodex.Supervisor.Tests.exe")
#endif
#else
        // DLL 被 FSI 載入時，AppContext.BaseDirectory 是 SDK/FSharp，不是測試 assembly。
        // fixture exe 與 FixtureNative 型別同一個 build output，從型別定位才不依賴宿主。
        let executable=Path.Combine(Path.GetDirectoryName(typeof<FixtureNative>.Assembly.Location),"Fodex.Supervisor.Tests.exe")
#endif
        let args=SupervisorArgs.format [SupervisorArgument.Native_Adapter "agy";SupervisorArgument.Mainagent_Type "agy";SupervisorArgument.Model(hydrogen "high");SupervisorArgument.Effort "high";SupervisorArgument.Agy_Exe executable;SupervisorArgument.Codex_Exe executable;SupervisorArgument.Working_Directory folder]+" --hub-url http://127.0.0.1:1 --sub-codex-model test --sub-codex-effort high --sub-agy-model gemini-4-hydrogen-high --sub-agy-effort high"
        let lifetime=evaluated<unit,NativeOwnershipV304> "3.0.4" node NativeProcessFodexFunV304.target () |> required
        let owner=1L,session
        let create=evaluated<WrapperCreationV403,IAgent<string,obj>> version node FodexFunRegistrationV413.targetServiceWrapper
        let wrapper=create((node,loop,cs,ctx,[||],session,owner,args,Mcp),Some lifetime) |> required
        loop.UpsertParticipant(owner,wrapper) |> required
        loop.PinParticipantReservation(Some "3.0.0")(owner,"reserved-not-main",ReActParticipantKind.RawExec,None,None) |> required |> ignore
        let hub=Hub.create node (node,ctx,Map.empty) |> required
        let createManager=evaluated<ParticipantManagerInputV403,IActorRef> "4.0.9" node ParticipantManagerFodexFunV409.target
        let manager=createManager((node,loop,cs,session,args,ctx,[||],Mcp,hub),Some lifetime) |> required
        shutdown<-(fun () ->
            (wrapper.PinStopAsync(node,Some "3.0.1")()).WaitAsync(TimeSpan.FromSeconds 10.) |> wait |> required |> ignore
            let reply=TaskCompletionSource<Result<unit,exn>>(TaskCreationOptions.RunContinuationsAsynchronously)
            manager.Tell(DisposeOwnedParticipants reply,ActorRefs.NoSender)
            reply.Task.WaitAsync(TimeSpan.FromSeconds 10.) |> wait |> required
            lifetime.CloseAsync() |> waitUnit)
        let install=evaluated<ReActLoopFunInput<IActorRef*IActorRef>,Task<Result<unit,exn>>> "4.0.2" node ParticipantOperationsFodexFunV402.targetInstall
        install(node,loop.ReActLoopHandler,(manager,hub)) |> required |> wait |> required
        wrapper.PinStartAsync(node,Some "3.0.1")() |> wait |> required |> ignore
        action node cs loop session owner wrapper args folder events
    finally
        match heldCatalogs.TryRemove node.Name with true,held -> held.TrySetResult(Ok(freshCatalog())) |> ignore | _ -> ()
        enteredCatalogs.TryRemove node.Name |> ignore
        try shutdown()
        finally
            Environment.SetEnvironmentVariable(NativeAgyFixtureV304.environmentName,previousAgy)
            Environment.SetEnvironmentVariable(NativeExecFixtureV304.environmentName,previousExec)))

/// 預設測新版；保留 version 參數用同一 fixture 重現舊 pin 的失敗。
let withOwner action=withOwnerVersion "4.1.3" action
