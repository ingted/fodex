// Real native matrix using the existing M021 fixture and the built v4 runtime closure.
// Automation: dotnet fsi --define:LINE_V4_CLOSURE --exec LineV4LiveTests.fsx -- --execute-live
// This tests Core V414 main/sub backfeed; LINE/CLI delivery has separate live evidence.
#if !LINE_V4_CLOSURE
#error "Run with --define:LINE_V4_CLOSURE to select the v4 runtime references."
#endif
#load "../Fodex.Supervisor.Tests/SharedCacheTestSupport.fsx"
#load "../Fodex.Supervisor.Tests/M021MixedAgentTests.fsx"
open Argu
open System
open System.Threading.Tasks
open Akka.Actor
open Expecto
open Fodex.Supervisor
open Fodex.Supervisor.Contracts.Concepts
open Fodex.Supervisor.Contracts.CoreMod
open ImplementationTestSupportV300
open ImplementationTestSupportV301
open SharedCacheTestSupport
open M021MixedAgentTests

// Edit this complete text in FSI. Actual model work requires --execute-live.
let defaultArgumentsText="""
--sql-server localhost --database FodexM021Automation
--working-directory F:/fodex
--output-directory E:/deletable/fodex-model-migration-20261207/native-matrix
--codex-model gpt-6.2-sol --codex-effort high
--agy-model gemini-4-hydrogen-high --agy-effort high
--main-provider codex --main-provider agy --hub-port 18841 --timeout-seconds 300
--fodex-version 4.1.4
"""
let defaults=parser.ParseCommandLine(PL.parseLine [|' '|] (Some '"') None true (defaultArgumentsText.ReplaceLineEndings(" "))).GetAllResults()
let overrides=parser.ParseCommandLine(fsi.CommandLineArgs |> Array.skip 1 |> Array.filter((<>) "--")).GetAllResults()
let caseTag value=(Microsoft.FSharp.Reflection.FSharpValue.GetUnionFields(value,typeof<MatrixArgument>) |> fst).Tag
let replaced=overrides |> Seq.map caseTag |> Set.ofSeq
let effective=(defaults |> List.filter(fun item -> not(replaced.Contains(caseTag item))))@overrides
let options=parser.ParseCommandLine(parser.PrintCommandLineArguments effective)
if options.Contains Execute_Live then
    // 真生成 fixture 使用實際 cache MCP，不啟動 RN，也不假造 cache validation。
    // cache SQL 是本次測試自己的 disposable scope；M021 自己的 root/graph DB 維持原選項。
    // 本檔是 opt-in integration test host，不是會自動 spawn 外部服務的 demo client。
    withDatabase(fun cs -> withNode(fun node ->
        let create=evaluated<LoopCreationV301*string,ReActLoop<string,obj>> "4.0.5" node FodexFunRegistrationV301.targetLoop
        let cache=create((node,cs,(SharedCacheFodexFunV100.storageId,None),ctx,ignore),"--reactloopsharedcache 4.0.5") |> required
        let start=evaluated<SharedCacheMcpStartInputV100,Task<Result<IAsyncDisposable,exn>>> "1.0.0" node SharedCacheMcpFodexFunV100.target
        let host=start(node,ctx,"http://127.0.0.1:18825",cache) |> required |> fun task -> task.GetAwaiter().GetResult() |> required
        try
            let code=runTestsWithCLIArgs [] [|"--sequenced"|] (createTests options)
            if code<>0 then failwithf "V4 real native matrix failed (%d); retain its evidence." code
        finally
            host.DisposeAsync().AsTask().GetAwaiter().GetResult()
            let request=SharedCacheFodexFunV100.request "shutdown" Guid.Empty None
            cache.ReActLoopHandler.Ask<string>(SharedCacheFodexFunV100.encode request,TimeSpan.FromSeconds 15.).GetAwaiter().GetResult()
            |> SharedCacheFodexFunV100.decodeReply request |> required |> ignore))
else
    printfn "SKIPPED: real native matrix requires --execute-live; no model work started."
