#if INTERACTIVE
#load "CompiledFixtureReferences.fsx"
#else
module FodexAgentFodexFunV415Tests
#endif
open System
open System.Threading.Tasks
open System.Text.Json
open Microsoft.FSharp.Quotations
open Expecto
open Fodex.Supervisor
open Fodex.Supervisor.Contracts.Concepts
open Fodex.Supervisor.Contracts.CoreMod
open ImplementationTestSupportV300
open ImplementationTestSupportV301
open SharedCacheTestSupport

let refusedWrapper:Expr<WrapperCreationV403 -> FeasibleT<_,IAgent<string,obj>,exn>> =
    <@ fun _ -> fun _ -> Error(InvalidOperationException "V413_WRAPPER_RECEIPT" :> exn) @>

[<Tests>]
let tests=testSequenced <| testList "FodexAgent shared entry V415" [
    testCase "factory wrapper creation honors the explicit 4.1.3 registry override" <| fun () -> withDatabase(fun cs -> withNode(fun node ->
        FodexFunctions.initialize()
        FodexFunRegistry.register node FodexFunRegistrationV413.targetServiceWrapper (System.Version(4,1,3)) refusedWrapper
        let create=evaluated<FodexAgentCreationV402,FodexAgent<string,obj>> "4.1.5" node FodexAgentFodexFunV415.target
        let factory=create(node,cs,(Guid.NewGuid(),None),[||],Mcp,ServiceWrapperFodexFunV109.freeUrl(),ignore,ignore) |> required
        try
            match factory.CreateWrapper(node,"--native-adapter agy --model gemini-4-hydrogen-high --effort high",ctx) with
            | Error error -> Expect.stringContains error.Message "V413_WRAPPER_RECEIPT" "not a direct old module call"
            | Ok _ -> failtest "constructor override bypassed"
        finally (box factory :?> IAsyncDisposable).DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds 20.) |> waitUnit))
    testCase "shared factory creates one cold wrapper and releases its own graph after cleanup" <| fun () -> withDatabase(fun cs -> withNode(fun node ->
        let session=Guid.NewGuid(),None
        let create=evaluated<FodexAgentCreationV402,FodexAgent<string,obj>> "4.1.5" node FodexAgentFodexFunV415.target
        let factory=create(node,cs,session,[||],Mcp,ServiceWrapperFodexFunV109.freeUrl(),ignore,ignore) |> required
        let args="--native-adapter agy --model gemini-4-hydrogen-high --effort high"
        let loop=factory.CreateReActLoop(node,args,ctx) |> required
        try
            let wrapper=factory.CreateWrapper(node,args,ctx) |> required
            Expect.equal (wrapper.GetSessionId() |> required) (WrapperSessionId session) "returns the implementation wrapper"
            let rows=ReActTopologyFodexFunV301.participants(loop.ReadDataFlow session |> required)
            Expect.equal (rows |> Array.filter(fun (_,info) -> info.Kind=ReActParticipantKind.Wrapper) |> Array.length) 1 "one root"
            for _,info in rows do
                if info.Kind<>ReActParticipantKind.Wrapper then
                    Expect.isNone info.ActorAddress "lazy native"
                    Expect.isNone info.SessionId "no native SID created"
        finally (box factory :?> IAsyncDisposable).DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds 20.) |> waitUnit
        Expect.isFalse node.WhenTerminated.IsCompleted "borrowed node remains alive"))
]
#if INTERACTIVE
;;
if runTestsWithCLIArgs [] [||] tests<>0 then failwith "FodexAgentFodexFunV415Tests failed"
#endif
