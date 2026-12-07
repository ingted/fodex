#if INTERACTIVE
#load "SupervisorReferences.fsx"
#endif
namespace Fodex.Supervisor

open System
open Argu
open LoggerUtil
open Microsoft.FSharp.Quotations
open Fodex.Supervisor.Contracts.Concepts

/// CLI/service/v4 共用的新建政策。型別、argv 格式、cache normalize 與舊版本相容。
/// 預設只填未指定項目；有效的明確舊 model 及持久化 args 不被字串 replace。
module ConsolePolicyFodexFunV411 =
    let version=System.Version(4,1,1)
    let targetParse="Console.ParseStartup"
    let parser=ConsolePolicyFodexFunV405.parser
    let required=function Ok value -> value | Error(error:exn) -> raise error
    let defaultCodexModel="gpt-6.2-sol"
    let defaultEffort="high"
    let defaults = $"""
--sql-server localhost --database Fodex
--mainagent-type agy --effort high --fast false --memory true
--subagent-type codex --subagent-mode wrapper
--sub-codex-model {defaultCodexModel} --sub-codex-effort high
--sub-agy-model {NativeAgySettingsFodexFunV303.defaultModel} --sub-agy-effort high
--hub-url http://127.0.0.1:18823 --bind-ip 127.0.0.1 --port 21822
--working-directory . --output-directory ./artifacts/fodex
--shutdown-seconds 10 --interactive true --labels true
--mode console --service-url http://127.0.0.1:18824
"""

    /// PL 對空字串會保留一個空 token；空的 defaults override 在這裡代表沒有選項，
    /// 不是一個位置參數。非空內容仍由既有 PL 與 Argu 處理。
    let tokens ctx (text:string)=
        if String.IsNullOrWhiteSpace text then [||]
        else PL.parseLine ctx [|' '|] (Some '"') None true (text.ReplaceLineEndings(" ").Trim())

    /// Argu 合併 typed results；顯式 adapter 優先於 provider 預設。
    /// 例：main=codex/exec 不會沿用 AGY 預設；明確 6.1-sol/high 原樣保留。
    /// 此處不查目錄、不起動 CLI；首次 turn／管理操作才做 Fresh preflight。
    let parseCommon (ctx:UniContext,text:string,argv:string array) =
        try
            let parse (text:string)=
                parser.ParseCommandLine(tokens ctx text,raiseOnUsage=false)
            let seeded=parse defaults
            let original=parse text
            let original=ParticipantArgumentsFodexFunV402.merge (seeded.GetAllResults()) (original.GetAllResults())
                         |> parser.PrintCommandLineArguments |> fun tokens -> parser.ParseCommandLine(tokens,raiseOnUsage=false)
            let changes=parser.ParseCommandLine(argv,raiseOnUsage=false)
            if changes.IsUsageRequested then Ok changes else
            let merged=ParticipantArgumentsFodexFunV402.merge (original.GetAllResults()) (changes.GetAllResults())
                       |> parser.PrintCommandLineArguments |> fun tokens -> parser.ParseCommandLine(tokens,raiseOnUsage=false)
            let provider name (value:string)=
                let value=value.ToLowerInvariant()
                if value<>"agy" && value<>"codex" then invalidArg name "Use agy or codex"
                value
            let requested=provider "mainagent-type" (merged.GetResult ConsoleArgumentV405.Mainagent_Type)
            let sub=provider "subagent-type" (merged.GetResult ConsoleArgumentV405.Subagent_Type)
            let changedProvider=changes.Contains ConsoleArgumentV405.Mainagent_Type || changes.Contains ConsoleArgumentV405.Native_Adapter
            let adapter=changes.TryGetResult ConsoleArgumentV405.Native_Adapter
                        |> Option.orElseWith(fun () -> if changes.Contains ConsoleArgumentV405.Mainagent_Type then None else original.TryGetResult ConsoleArgumentV405.Native_Adapter)
                        |> Option.defaultValue (if requested="agy" then "agy" else "app-server")
                        |> fun value -> value.ToLowerInvariant()
            if not(List.contains adapter ["agy";"exec";"app-server"]) then invalidArg "native-adapter" "Use app-server, exec or agy"
            let actual=if adapter="agy" then "agy" else "codex"
            let model=changes.TryGetResult ConsoleArgumentV405.Model
                      |> Option.orElseWith(fun () -> if changedProvider then None else original.TryGetResult ConsoleArgumentV405.Model)
                      |> Option.defaultValue (if actual="agy" then NativeAgySettingsFodexFunV303.defaultModel else defaultCodexModel)
            if String.IsNullOrWhiteSpace model then invalidArg "model" "Model cannot be empty"
            let values=ParticipantArgumentsFodexFunV402.merge (merged.GetAllResults())
                           [ConsoleArgumentV405.Mainagent_Type actual;ConsoleArgumentV405.Native_Adapter adapter
                            ConsoleArgumentV405.Model model;ConsoleArgumentV405.Subagent_Type sub]
            let result=parser.ParseCommandLine(parser.PrintCommandLineArguments values,raiseOnUsage=false)
            if not(List.contains (result.GetResult ConsoleArgumentV405.Subagent_Mode) ["wrapper";"wrappers";"raw"]) then invalidArg "subagent-mode" "Use wrapper or raw"
            if result.GetResult ConsoleArgumentV405.Port<0 || result.GetResult ConsoleArgumentV405.Port>65535 then invalidArg "port" "Expected 0..65535"
            if result.GetResult ConsoleArgumentV405.Shutdown_Seconds<1 || result.GetResult ConsoleArgumentV405.Shutdown_Seconds>60 then invalidArg "shutdown-seconds" "Expected 1..60"
            if not(List.contains (result.GetResult ConsoleArgumentV405.Mode) ["console";"supervisor";"mcp"]) then invalidArg "mode" "Use console, supervisor or mcp"
            if result.GetResult ConsoleArgumentV405.Mode="console" && not(result.Contains ConsoleArgumentV405.Action) && not(result.GetResult ConsoleArgumentV405.Interactive) &&
               (result.TryGetResult ConsoleArgumentV405.Prompt |> Option.forall String.IsNullOrWhiteSpace) then
                invalidArg "prompt" "--interactive false requires --prompt"
            Ok result
        with error -> Error error

    /// Cache 仍沿 V410 的 typed normalize／merge，僅改成呼叫本版 common parser。
    /// 兩個 ParseStartup q 的 output signature 不同，registry 的泛型分區可各自 pin 4.1.1。
    let parse (ctx:UniContext,text:string,argv:string array) =
        try
            let cacheParser=ConsolePolicyFodexFunV410.cacheParser
            let initial=cacheParser.ParseCommandLine(tokens ctx text,ignoreUnrecognized=true,raiseOnUsage=false)
            let changes=cacheParser.ParseCommandLine(argv,ignoreUnrecognized=true,raiseOnUsage=false)
            let explicitUrl=changes.TryGetResult CacheArgumentV410.Cache_Url
            let url=explicitUrl |> Option.orElseWith(fun () -> initial.TryGetResult CacheArgumentV410.Cache_Url) |> Option.defaultValue ConsolePolicyFodexFunV410.defaultCacheUrl
            let endpoint=UriBuilder(Uri(url,UriKind.Absolute))
            let requestedPort=changes.TryGetResult CacheArgumentV410.Cacheport
            let selectedPort=requestedPort |> Option.orElseWith(fun () -> if explicitUrl.IsSome then None else initial.TryGetResult CacheArgumentV410.Cacheport)
            selectedPort |> Option.iter(fun port ->
                if port<1 || port>65535 then invalidArg "cacheport" "Expected 1..65535"
                if explicitUrl.IsSome && requestedPort.IsSome && endpoint.Port<>port then invalidArg "cacheport" "--cacheport and --cache-url must specify the same port"
                endpoint.Port<-port)
            let uri=endpoint.Uri
            if not(List.contains uri.Scheme ["http";"https"]) || uri.Port<1 || uri.Port>65535 || uri.UserInfo<>"" || uri.Query<>"" || uri.Fragment<>"" ||
               not(List.contains uri.AbsolutePath ["/";"/mcp"]) then invalidArg "cache-url" "Expected an HTTP(S) cache endpoint without user info, query or fragment"
            endpoint.Path<-"/mcp"
            let seed=PL.parseLine ctx [|' '|] (Some '"') None true (defaults.ReplaceLineEndings(" ").Trim())
            let seedArgs,_=ConsolePolicyFodexFunV407.normalize false "http://127.0.0.1:18824" seed
            let seeded=parser.ParseCommandLine(seedArgs,raiseOnUsage=false)
            let initialArgs,defaultName=ConsolePolicyFodexFunV407.normalize false (seeded.GetResult ConsoleArgumentV405.Service_Url) (ConsolePolicyFodexFunV410.remaining initial)
            let initialOptions=parser.ParseCommandLine(initialArgs,raiseOnUsage=false)
            let combined=ParticipantArgumentsFodexFunV402.merge (seeded.GetAllResults()) (initialOptions.GetAllResults())
            let initialOptions=parser.ParseCommandLine(parser.PrintCommandLineArguments combined,raiseOnUsage=false)
            let changes,name=ConsolePolicyFodexFunV407.normalize true (initialOptions.GetResult ConsoleArgumentV405.Service_Url) (ConsolePolicyFodexFunV410.remaining changes)
            let common=ConsolePolicyFodexFunV403.pinBase<_,ParseResults<ConsoleArgumentV405>> "4.1.1" targetParse
            let options=common(ctx,ConsolePolicyFodexFunV410.quoteTokens(parser.PrintCommandLineArguments(initialOptions.GetAllResults())),changes) |> required
            Ok(options,Option.orElse defaultName name,endpoint.Uri)
        with error -> Error error

    let usage()=ConsolePolicyFodexFunV410.usage()
    let commonQuotation:Expr<UniContext*string*string array -> FeasibleT<_,ParseResults<ConsoleArgumentV405>,exn>> =
        <@ fun _ -> fun input -> parseCommon input @>
    let quotation:Expr<UniContext*string*string array -> FeasibleT<_,ConsoleStartupV410,exn>> =
        <@ fun _ -> fun input -> parse input @>
    [<AutoOpen>]
    module Definitions =
        let builtins=[|FodexFunRegistry.declare targetParse version commonQuotation
                       FodexFunRegistry.declare targetParse version quotation|]
