#if INTERACTIVE
#load "CompiledFixtureReferences.fsx"
#else
module ConsoleHostFodexFunV414Tests
#endif
open System
open System.IO
open System.Threading
open System.Threading.Tasks
open Microsoft.FSharp.Quotations
open Fodex.Supervisor.Contracts.Concepts
open Fodex.Supervisor.Contracts.CoreMod
open Expecto
open Fodex.Supervisor
open ImplementationTestSupportV300
open SharedCacheTestSupport

/// 只在 factory 邊界拒絕建立 native。cache HTTP/tools/SQL owner 必須是產品真正建立的。
let probe (input:FodexAgentCreationV402) : Result<FodexAgent<string,obj>,exn> =
    let node,_,_,_,_,_,_,_=input
    let endpoint=node.Settings.Config.GetString("fodex.shared-cache.url")
    let check=FodexFunBinding.pin<string,Task<Result<unit,exn>>> node (Some "1.0.0") "SharedCache.CheckEndpoint"
    let healthy=FodexFunBinding.invokeAsync check endpoint |> fun work -> work.GetAwaiter().GetResult() |> Result.isOk
    // Receipt 經函數回傳，不用另一份全域 dictionary 猜 callback 的 scope/key。
    Error(InvalidOperationException(sprintf "CONSOLE_CACHE_PROBE node=%s healthy=%b" node.Name healthy) :> exn)
let probeQuotation:Expr<FodexAgentCreationV402 -> FeasibleT<_,FodexAgent<string,obj>,exn>> =
    <@ fun _ -> fun input -> probe input @>

let cacheCase version expected repeats = testCase ("cold cache ownership via "+version) <| fun () ->
    withDatabase(fun cs -> withNode(fun seed ->
        FodexFunctions.initialize()
        // 舊版取414、新版取415；同一個SQL authority與probe，沒有改變被測條件。
        for v in [System.Version(4,1,4);System.Version(4,1,5)] do
            FodexFunRegistry.register seed "FodexAgent.Create" v probeQuotation
        let db=Microsoft.Data.SqlClient.SqlConnectionStringBuilder cs
        let name="fdx-console-cache-"+Guid.NewGuid().ToString("N")
        let folder=Path.Combine("E:/deletable/fodex-model-migration-20261207/console-cache",name)
        let url=ServiceWrapperFodexFunV109.freeUrl()+"/mcp"
        let options,actorName,cache =
            FodexFunctions.pinBase<_,ConsoleStartupV410> "4.1.1" "Console.ParseStartup"
                (ctx,ConsolePolicyFodexFunV411.defaults,[|"--akkaname";name;"--akkaport";"0";"--output-directory";folder;
                    "--sql-server";db.DataSource;"--database";db.InitialCatalog;"--cache-url";url;
                    "--interactive";"false";"--prompt";"/list_participant"|]) |> required
        let previous=Environment.GetEnvironmentVariable "FODEX_SQL_CONNECTION_STRING"
        try
            Environment.SetEnvironmentVariable("FODEX_SQL_CONNECTION_STRING",cs)
            for _ in 1..repeats do
                use input=new StringReader("")
                let run=FodexFunctions.pinBase<ConsoleRunInputV410,Task<Result<int,exn>>> version "Console.Run"
                let result=run((options,actorName,input,TextWriter.Null,TextWriter.Null,CancellationToken.None),cache)
                           |> required |> fun work -> work.WaitAsync(TimeSpan.FromSeconds 30.).GetAwaiter().GetResult()
                match result with
                | Error error ->
                    Expect.stringContains error.Message (sprintf "node=%s" name) "explicit node name reaches factory"
                    Expect.stringContains error.Message (sprintf "healthy=%b" expected) "actual HTTP/tools readiness before factory"
                | Ok _ -> failtest "fixture must reject before model startup"
                // 第二輪相同URL/DB能成功抵達probe，證明第一輪HTTP、actor與SQL lease均已釋放。
        finally
            Environment.SetEnvironmentVariable("FODEX_SQL_CONNECTION_STRING",previous)
            ()))

[<Tests>]
let tests=testSequenced <| testList "Console host V414" [
    cacheCase "4.1.3" false 1
    cacheCase "4.1.4" true 2
    testCase "headless help remains offline and resume retains cache endpoint" <| fun () ->
        FodexFunctions.initialize()
        let name="fdx-console-410-"+Guid.NewGuid().ToString("N")
        let folder=Path.Combine("E:/deletable/fodex/1114-console-410",name)
        let options,actorName,cache=FodexFunctions.pinBase<_,ConsoleStartupV410> "4.1.1" "Console.ParseStartup"
                                     (ctx,ConsolePolicyFodexFunV411.defaults,[|"--akkaname";name;"--akkaport";"0";"--output-directory";folder;"--sql-server";"invalid-server.invalid";"--cache-url";"http://127.0.0.1:18826/mcp";"--interactive";"false";"--prompt";"/help"|]) |> required
        use input={new TextReader() with override _.ReadLine()=failwith "headless cannot read stdin"}
        use output=new StringWriter()
        let work=FodexFunctions.pinBase<ConsoleRunInputV410,Task<Result<int,exn>>> "4.1.4" "Console.Run"
                    ((options,actorName,input,output,TextWriter.Null,CancellationToken.None),cache) |> required
        Expect.equal (work.WaitAsync(TimeSpan.FromSeconds 15.).GetAwaiter().GetResult() |> required) 0 "no database/cache/native required for help"
        let resume=Directory.GetFiles(folder,"resume.ps1",SearchOption.AllDirectories) |> Array.exactlyOne |> File.ReadAllText
        Expect.stringContains resume ("'--akkaname' '"+name+"'") "stable name"
        Expect.stringContains resume "'--cache-url' 'http://127.0.0.1:18826/mcp'" "custom shared endpoint survives restart"
        Expect.isFalse (resume.Contains "--prompt") "no prompt replay"
        Expect.isFalse (output.ToString().Contains "WRAPPER_READY") "help does not provision a wrapper"
]
#if INTERACTIVE
;;
if runTestsWithCLIArgs [] [||] tests<>0 then failwith "ConsoleHostFodexFunV414Tests failed"
#endif
