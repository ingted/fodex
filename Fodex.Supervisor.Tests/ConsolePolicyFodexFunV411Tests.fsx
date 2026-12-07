#if INTERACTIVE
#load "SharedCacheTestSupport.fsx"
#else
module ConsolePolicyFodexFunV411Tests
#endif
open System
open Argu
open Expecto
open Fodex.Supervisor
open LoggerUtil
open ImplementationTestSupportV300
open SharedCacheTestSupport

let common node=evaluated<UniContext*string*string array,ParseResults<ConsoleArgumentV405>> "4.1.1" node "Console.ParseStartup"
let startup node=evaluated<UniContext*string*string array,ConsoleStartupV410> "4.1.1" node "Console.ParseStartup"

[<Tests>]
let tests=testList "Console policy V411" [
    testCase "shared common defaults are AGY main and Codex wrapper sub with high effort" <| fun () -> withNode(fun node ->
        let options=common node (ctx,"",[||]) |> required
        Expect.equal (options.GetResult ConsoleArgumentV405.Mainagent_Type) "agy" "main is still a wrapper"
        Expect.equal (options.GetResult ConsoleArgumentV405.Model) "gemini-4-hydrogen-high" "account-supported default"
        Expect.equal (options.GetResult ConsoleArgumentV405.Sub_Codex_Model) "gpt-6.2-sol" "new Codex default"
        Expect.equal (options.GetResult ConsoleArgumentV405.Sub_Agy_Model) "gemini-4-hydrogen-high" "same AGY policy"
        Expect.equal (options.GetResult ConsoleArgumentV405.Effort) "high" "Fodex preference retained"
        Expect.isFalse (options.GetResult ConsoleArgumentV405.Fast) "not automatically enabling paid speed"
        Expect.isTrue (options.GetResult ConsoleArgumentV405.Memory) "default memory")
    testCase "explicit Codex main defaults to app-server and explicit exec takes precedence" <| fun () -> withNode(fun node ->
        for argv,adapter in [[|"--mainagent-type";"codex"|],"app-server";[|"--mainagent-type";"agy";"--native-adapter";"exec"|],"exec"] do
            let options=common node (ctx,"",argv) |> required
            Expect.equal (options.GetResult ConsoleArgumentV405.Model) "gpt-6.2-sol" "provider default"
            Expect.equal (options.GetResult ConsoleArgumentV405.Native_Adapter) adapter "explicit adapter"
            Expect.equal (options.GetResult ConsoleArgumentV405.Mainagent_Type) "codex" "effective provider")
    testCase "explicit valid old model and effort are not globally replaced" <| fun () -> withNode(fun node ->
        let options=common node (ctx,"",[|"--mainagent-type";"codex";"--model";"gpt-6.1-sol";"--effort";"low";"--memory";"false"|]) |> required
        Expect.equal (options.GetResult ConsoleArgumentV405.Model) "gpt-6.1-sol" "still selectable"
        Expect.equal (options.GetResult ConsoleArgumentV405.Effort) "low" "explicit effort"
        Expect.isFalse (options.GetResult ConsoleArgumentV405.Memory) "explicit memory")
    testCase "sub provider and raw-wrapper mode remain independent of main" <| fun () -> withNode(fun node ->
        for main in ["codex";"agy"] do
            for sub in ["codex";"agy"] do
                for mode in ["raw";"wrapper"] do
                    let options=common node (ctx,"",[|"--mainagent-type";main;"--subagent-type";sub;"--subagent-mode";mode|]) |> required
                    Expect.equal (options.GetResult ConsoleArgumentV405.Subagent_Type) sub "not inferred from main"
                    Expect.equal (options.GetResult ConsoleArgumentV405.Subagent_Mode) mode "mode preserved"
                    let args=evaluated<ParseResults<ConsoleArgumentV405>,string> "4.0.5" node "Console.NativeArguments" options |> required
                    Expect.stringContains args "gpt-6.2-sol" "sub default forwarded"
                    Expect.stringContains args "gemini-4-hydrogen-high" "AGY default forwarded")
    testCase "startup signature reuses common policy while preserving cache and node options" <| fun () -> withNode(fun node ->
        let options,name,cache=startup node (ctx,"",[|"--mainagent-type";"codex";"--mode";"supervisor";"--akkaport";"21824";"--akkaname";"migration-test";"--cacheport";"18829"|]) |> required
        Expect.equal (options.GetResult ConsoleArgumentV405.Model) "gpt-6.2-sol" "common 4.1.1"
        Expect.equal (options.GetResult ConsoleArgumentV405.Port) 21824 "node port"
        Expect.equal name (Some "migration-test") "node name"
        Expect.equal cache.Port 18829 "cache port"
        Expect.isError (startup node (ctx,"",[|"--cacheport";"0"|])) "same port validation")
    testCase "old common pin keeps the old defaults and does not collide with the new output signature" <| fun () -> withNode(fun node ->
        let old=evaluated<UniContext*string*string array,ParseResults<ConsoleArgumentV405>> "4.0.5" node "Console.ParseStartup"
        let original=old(ctx,ConsolePolicyFodexFunV405.defaults,[||]) |> required
        Expect.equal (original.GetResult ConsoleArgumentV405.Model) "gemini-3.8-flash-high" "old version is immutable"
        Expect.equal ((common node (ctx,"",[||]) |> required).GetResult ConsoleArgumentV405.Model) "gemini-4-hydrogen-high" "new version is separate")
]
#if INTERACTIVE
if runTestsWithCLIArgs [] [||] tests<>0 then failwith "ConsolePolicyFodexFunV411Tests failed"
#endif
