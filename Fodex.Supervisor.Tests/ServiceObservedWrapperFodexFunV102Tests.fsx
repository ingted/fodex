#if INTERACTIVE
#load "CompiledFixtureReferences.fsx"
#else
module ServiceObservedWrapperFodexFunV102Tests
#endif
open System
open System.IO
open System.Threading.Tasks
open Microsoft.FSharp.Quotations
open Expecto
open Fodex.Supervisor
open Fodex.Supervisor.Contracts.Concepts
open Fodex.Supervisor.Contracts.CoreMod
open ImplementationTestSupportV300
open ImplementationTestSupportV301
open LineV4CoreTestSupport

let bootstrapThreads=System.Collections.Concurrent.ConcurrentQueue<bool>()
let captureBootstrap (_:FodexAgentCreationV402)=
    bootstrapThreads.Enqueue System.Threading.Thread.CurrentThread.IsThreadPoolThread
    {new FodexAgent<string,obj>() with
        member _.CreateReActLoop(_,_,_)=Error(InvalidOperationException "planned observed bootstrap boundary")
        member _.CreateWrapper(_,_,_)=Error(NotSupportedException "unreachable")
     interface IAsyncDisposable with member _.DisposeAsync()=ValueTask.CompletedTask}

[<Tests>]
let tests = testSequenced <| testList "Observed wrapper V102" [
    testCase "observer hosting does not put synchronous construction on a shared worker" <| fun () -> withDatabase(fun cs -> withNode(fun node ->
        bootstrapThreads.Clear()
        let observed:Expr<FodexAgentCreationV402 -> FeasibleT<_,FodexAgent<string,obj>,exn>> = <@ fun _ -> fun input -> Ok(captureBootstrap input) @>
        FodexFunRegistry.register node FodexAgentFodexFunV415.target (System.Version(4,1,5)) observed
        let options=coreSettings(Path.Combine("E:/deletable/fodex/observed-bootstrap-thread",Guid.NewGuid().ToString("N")))
        let create=evaluated<ServiceObservedWrapperInputV100,Task<Result<ServiceWrapperV107,exn>>> "1.0.2" node ServiceObservedWrapperFodexFunV102.target
        Expect.isError (create((node,ctx,cs,options,(Guid.NewGuid(),[||],ignore)),(fun _ _ -> ()),(fun _ _ -> ())) |> required |> wait) "caller retains the original failure"
        Expect.equal (bootstrapThreads.ToArray()) [|false|] "observer and normal service share the same bootstrap isolation rule"))
    testCase "cold wrapper keeps authoritative sink when observer throws" <| fun () -> withDatabase(fun cs -> withNode(fun node ->
        let folder=Path.Combine("E:/deletable/fodex/v4-tests",Guid.NewGuid().ToString("N"))
        let options=coreSettings folder
        let sid=Guid.NewGuid()
        let mutable routed=0
        let mutable observed=0
        let create=evaluated<ServiceObservedWrapperInputV100,Task<Result<ServiceWrapperV107,exn>>> "1.0.2" node "Service.CreateObservedWrapper"
        let input=(node,ctx,cs,options,(sid,[||],fun _ -> routed<-routed+1))
        let ((_,_,close),loop,session),_=create(input,(fun wrapperId _ -> Expect.equal wrapperId sid "observer identity";observed<-observed+1;failwith "observer failure"),(fun _ _ -> failwith "cold native observer must not run")) |> required |> wait |> required
        try
            let graph=loop.ReadDataFlow session |> required
            let natives=ReActTopologyFodexFunV301.participants graph |> Array.filter(fun (_,info) -> info.Kind<>ReActParticipantKind.Wrapper)
            Expect.equal natives.Length 1 "logical main exists"
            for _,info in natives do
                Expect.isNone info.ActorAddress "native lazy"
                Expect.isNone info.SessionId "native session lazy"
            let before=routed
            loop.RouteReActDataStream(ReActEndpoint.Participant(1L,session),ReActEndpoint.Human,AgentEnd(0L,0L,Message "observer test")) |> required |> ignore
            Expect.isGreaterThan routed before "service sink delivered despite notification failure"
            Expect.isGreaterThan observed 0 "observer actually invoked"
        finally close() |> waitUnit))
]

#if INTERACTIVE
;;
if runTestsWithCLIArgs [] [||] tests<>0 then failwith "ServiceObservedWrapperFodexFunV102Tests failed"
#endif
