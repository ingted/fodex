#if INTERACTIVE
#load "CompiledFixtureReferences.fsx"
#endif
#if !INTERACTIVE
module ServiceHostFodexFunV112Tests
#endif
open System
open System.IO
open System.Net.Http
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open Akka.Actor
open Expecto
open Fodex.Supervisor
open Fodex.Supervisor.Contracts.Concepts
open ImplementationTestSupportV300
open ImplementationTestSupportV301
open SharedCacheTestSupport
open Fodex.Supervisor.Contracts.CommandMod
open Microsoft.FSharp.Quotations

let mutable registrationCalls=0
/// Only global AGY configuration is substituted; cache endpoint verification remains real HTTP.
let isolatedRegistration ((node,_,_,_,url,_):NativeAgyCacheInputV100)=task {
    System.Threading.Interlocked.Increment(&registrationCalls) |> ignore
    if node.Settings.Config.GetString("fodex.shared-cache.url","missing")<>url then
        invalidOp "Native preflight cache URL differs from the service's verified endpoint"
    let check=FodexFunBinding.pin<string,Task<Result<unit,exn>>> node (Some "1.0.0") "SharedCache.CheckEndpoint"
    return! FodexFunBinding.invokeAsync check url }
let isolatedQuotation:Expr<NativeAgyCacheInputV100 -> FeasibleT<_,Task<Result<unit,exn>>,exn>> = <@ fun _ -> fun input -> Ok(isolatedRegistration input) @>

/// 呼叫實際Host quotation，使用獨立SQL資料庫與隨機port；不啟native/LLM。
let checkHost mode=withDatabase(fun cs ->
    FodexFunctions.initialize()
    let registry=FodexFun<NativeAgyCacheInputV100,Task<Result<unit,exn>>,exn>(VersionRegistry<FeasibleFun<NativeAgyCacheInputV100,Task<Result<unit,exn>>,exn>>.BaseCD,NativeMcpConfigurationFodexFunV100.targetAgy)
    let original=registry[System.Version(1,0,0)] |> Option.get
    registry.Register(System.Version(1,0,0),FeasibleFun<_,_,_>(isolatedQuotation))
    let before=registrationCalls
    let db=Microsoft.Data.SqlClient.SqlConnectionStringBuilder cs
    let name="fdx-host110-"+Guid.NewGuid().ToString("N")
    let cacheUrl=ServiceWrapperFodexFunV100.freeUrl()+"/mcp"
    let serviceUrl=ServiceWrapperFodexFunV100.freeUrl()
    let folder=Path.Combine("E:/deletable/fodex/ordered-host-110",name)
    let parse=FodexFunctions.pinBase<_,ConsoleStartupV410> "4.1.1" "Console.ParseStartup"
    let options,actorName,endpoint=parse(ctx,ConsolePolicyFodexFunV411.defaults,[|"--mode";mode;"--akkaname";name;"--akkaport";"0";
          "--sql-server";db.DataSource;"--database";db.InitialCatalog;"--cache-url";cacheUrl;"--service-url";serviceUrl;"--output-directory";folder|]) |> required
    let ready=TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously)
    use writer={new TextWriter() with
                    override _.Encoding=Text.Encoding.UTF8
                    override _.WriteLine(text:string)=
                        if text.StartsWith "SUPERVISOR_ADDRESS=" then ready.TrySetResult(text.Substring("SUPERVISOR_ADDRESS=".Length)) |> ignore}
    use cancel=new CancellationTokenSource()
    let run=FodexFunctions.pinBase<ServiceHostInputV106,Task<Result<int,exn>>> "1.0.12" "Service.Run"
    let work=run((options,actorName,writer,cancel.Token),endpoint) |> required
    let client=RemoteControlFodexFunV301.createNode (name+"-client") "127.0.0.1" 0
    use http=new HttpClient(Timeout=TimeSpan.FromSeconds 10.)
    let mutable primaryError:exn option=None
    try
        Task.WhenAny(ready.Task :> Task,work :> Task).WaitAsync(TimeSpan.FromSeconds 15.) |> wait |> ignore
        if not ready.Task.IsCompletedSuccessfully then failtestf "Host failed before readiness: %A" (work |> wait)
        let actor=client.ActorSelection(ready.Task.Result)
        let ask request=actor.Ask<string>(ServiceProtocolFodexFunV101.encode request,TimeSpan.FromSeconds 10.) |> wait
        use health=JsonDocument.Parse(http.GetStringAsync(Uri(endpoint,"/health")) |> wait)
        Expect.isTrue (health.RootElement.GetProperty("ok").GetBoolean()) "SQL lease, restore and cache MCP ready before service address"
        Expect.equal registrationCalls (before+1) "one AGY cache registration per service lifetime"
        Expect.equal (health.RootElement.GetProperty("scope").GetGuid()) storageId "fixed cache scope"
        use roots=JsonDocument.Parse(ask(ServiceProtocolFodexFunV101.request "list" Guid.Empty))
        Expect.equal (roots.RootElement.GetProperty("data").GetArrayLength()) 0 "service boot does not create wrappers/native"
        let sid=Guid.NewGuid()
        use attached=JsonDocument.Parse(ask {ServiceProtocolFodexFunV101.request "create" sid with args=[|"--mainagent-type";"codex";"--model";"known"|]})
        Expect.equal (attached.RootElement.GetProperty("kind").GetString()) "attached" "cold wrapper ready after journal restore"
        Expect.equal (scalar cs "SELECT COUNT(*) FROM sys.tables WHERE name='FodexServiceOperationV1'") 1 "actual host selected the durable supervisor version"
        use closed=JsonDocument.Parse(ask {ServiceProtocolFodexFunV101.request "close" sid with text="""{"force":true}"""})
        let proof=closed.RootElement.GetProperty("data")
        Expect.isTrue (proof.GetProperty("nativeCleanupConfirmed").GetBoolean()) "host selects verified per-wrapper native lifecycle"
        Expect.equal (proof.GetProperty("nativeCleanupScope").GetString()) "wrapper-owned-windows-job-v303" "not a whole-service process scan"
        let query={ServiceProtocolFodexFunV101.request "cache" Guid.Empty with text=JsonSerializer.Serialize {|action="c";key="host";value="ready"|}}
        use committed=JsonDocument.Parse(ask query)
        Expect.isTrue (committed.RootElement.GetProperty("ok").GetBoolean()) "wire uses the one owner"
        if mode="mcp" then
            use service=JsonDocument.Parse(http.GetStringAsync(serviceUrl+"/health") |> wait)
            Expect.isTrue (service.RootElement.GetProperty("ok").GetBoolean()) "second HTTP endpoint belongs to the root service"
    with error -> primaryError<-Some error
    // 不讓 cleanup 覆蓋真正的 assertion/operation error，也不因 service 失敗跳過 client。
    // Base override 要保留到 service 完成，最後才復原；每個資源各自嘗試清理。
    let cleanupErrors=ResizeArray<exn>()
    try
        try cancel.Cancel() with error -> cleanupErrors.Add error
        try
            let result=work.WaitAsync(TimeSpan.FromSeconds 20.) |> wait
            Expect.equal (result |> required) 130 "graceful cancellation closes owned resources"
        with error -> cleanupErrors.Add error
        try client.Terminate().WaitAsync(TimeSpan.FromSeconds 10.) |> waitUnit
        with error -> cleanupErrors.Add error
    finally registry.Register(System.Version(1,0,0),original)
    match primaryError,cleanupErrors.Count with
    | Some error,0 -> raise error
    | Some error,_ -> raise(AggregateException("Service fixture operation and cleanup failed",Seq.append [error] cleanupErrors))
    | None,0 -> ()
    | None,_ -> raise(AggregateException("Service fixture cleanup failed",cleanupErrors))
    Expect.throws(fun () -> http.GetStringAsync(Uri(endpoint,"/health")) |> wait |> ignore) "cache HTTP has stopped")

[<Tests>]
let tests=testSequenced <| testList "Service host V112" [
    testCase "supervisor owns one cache endpoint without materializing native" (fun () -> checkHost "supervisor")
    testCase "MCP mode owns service and cache endpoints and closes both" (fun () -> checkHost "mcp")
]
#if INTERACTIVE
;;
if runTestsWithCLIArgs [] [||] tests<>0 then failwith "ServiceHostFodexFunV112Tests failed"
#endif
