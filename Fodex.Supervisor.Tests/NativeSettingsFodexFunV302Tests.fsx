#if INTERACTIVE
#load "SharedCacheTestSupport.fsx"
#else
module NativeSettingsFodexFunV302Tests
#endif

open System
open System.Collections.Generic
open System.Text.Json
open Expecto
open Fodex.Supervisor
open Fodex.Supervisor.Contracts.CommandMod
open ImplementationTestSupportV300
open SharedCacheTestSupport

let model id efforts tiers =
    JsonSerializer.SerializeToElement
        {| id=id; model=id
           supportedReasoningEfforts=efforts |> Array.map(fun effort -> {|reasoningEffort=effort|})
           serviceTiers=tiers |> Array.map(fun tier -> {|id=tier;name="名稱不作 capability 判斷"|}) |}

let models=[|
    model "gpt-6.2-sol" [|"low";"high";"ultra"|] [|"priority"|]
    model "gpt-6.1-sol" [|"low";"high";"ultra"|] [|"fast"|]
    model "gpt-6-luna" [|"low";"high";"max"|] [|"priority"|]
    model "ultrafast-only" [|"high"|] [|"ultrafast"|]
    model "standard-only" [|"high"|] [||] |]

let current:NativeSettingsV300={Model="gpt-6.2-sol";Effort="high";Fast=false;Memory=true}
let pair node=evaluated<JsonElement array*NativeSettingsV300*string*string,NativeSettingsV300> "3.0.2" node "NativeSettings.CheckPair"
let check node=evaluated<JsonElement array*NativeSettingsV300*SettingChangeV300,NativeSettingsV300> "3.0.2" node "NativeSettings.Check"

[<Tests>]
let tests=testList "Codex catalog and payload V302" [
    testCase "priority and fast are both advertised Fast aliases" <| fun () -> withNode(fun node ->
        for name in ["gpt-6.2-sol";"gpt-6.1-sol"] do
            let value=pair node (models,{current with Fast=true},name,"high") |> required
            Expect.equal value {current with Model=name;Fast=true} "only the requested model changes")

    testCase "ultrafast-only and missing tiers cannot authorize Fast" <| fun () -> withNode(fun node ->
        for name in ["ultrafast-only";"standard-only"] do
            Expect.isError (pair node (models,{current with Fast=true},name,"high")) "Fast is not Ultrafast"
        let misleading=JsonSerializer.SerializeToElement {|id="named-fast";model="named-fast";supportedReasoningEfforts=[|{|reasoningEffort="high"|}|];serviceTiers=[|{|id="other";name="Fast"|}|]|}
        Expect.isError (pair node ([|misleading|],{current with Fast=true},"named-fast","high")) "displayName is not a capability")

    testCase "efforts remain model-specific and valid 6.1 is not replaced" <| fun () -> withNode(fun node ->
        Expect.equal (pair node (models,current,"gpt-6.2-sol","ultra") |> required).Effort "ultra" "advertised effort is accepted"
        Expect.isError (pair node (models,current,"gpt-6-luna","ultra")) "no global effort whitelist"
        Expect.equal (pair node (models,current,"gpt-6.1-sol","high") |> required).Model "gpt-6.1-sol" "explicit valid old model stays")

    testCase "empty catalog and unknown model have useful provider/pair diagnostics" <| fun () -> withNode(fun node ->
        for catalog in [models;[||]] do
            match pair node (catalog,current,"not-selectable","high") with
            | Ok _ -> failtest "unadvertised model accepted"
            | Error error ->
                Expect.stringContains error.Message "Codex" "provider"
                Expect.stringContains error.Message "not-selectable" "requested model"
                Expect.stringContains error.Message "high" "requested effort")

    testCase "single changes use the same pair rules and preserve independent settings" <| fun () -> withNode(fun node ->
        let fast=check node (models,current,SettingChangeV300.Fast None) |> required
        Expect.equal fast {current with Fast=true} "Fast only"
        Expect.equal (check node (models,fast,SettingChangeV300.Memory(Some false)) |> required) {fast with Memory=false} "memory only"
        Expect.equal (check node (models,fast,SettingChangeV300.Fast(Some false)) |> required) current "explicit Standard"
        Expect.isError (check node (models,{current with Effort="ultra"},SettingChangeV300.Model "gpt-6-luna")) "do not silently change effort")

    testCase "exec uses canonical priority/default and preserves old argv semantics" <| fun () -> withNode(fun node ->
        let build=evaluated<NativeSettingsV300*string*string option,string list> "3.0.2" node "NativeSettings.ExecArguments"
        let old=evaluated<NativeSettingsV300*string*string option,string list> "3.0.0" node "NativeSettings.ExecArguments"
        for fast in [true;false] do
            let settings={current with Fast=fast;Memory=false}
            let args=build(settings,"danger-full-access",Some "saved-codex-sid") |> required
            let expected=old(settings,"danger-full-access",Some "saved-codex-sid") |> required
                         |> List.map(fun value -> if value="service_tier=\"fast\"" then "service_tier=\"priority\"" else value)
            Expect.equal args expected "only the wire alias changes; resume/memory/model/effort/sandbox remain"
            Expect.contains args (if fast then "service_tier=\"priority\"" else "service_tier=\"default\"") "explicit service tier")

    testCase "turn/start uses the same tier and keeps text as data" <| fun () -> withNode(fun node ->
        let build=evaluated<NativeSettingsV300*string*string,IDictionary<string,obj>> "3.0.2" node "NativeSettings.TurnParameters"
        let prompt="line one\n$(never-execute); \"quoted\""
        for fast in [true;false] do
            let result=build({current with Fast=fast},"existing-thread",prompt) |> required
            Expect.equal (unbox<string> result["serviceTier"]) (if fast then "priority" else "default") "wire tier"
            Expect.equal (unbox<string> result["threadId"]) "existing-thread" "same session"
            Expect.equal (unbox<string> result["model"]) current.Model "model"
            let input=JsonSerializer.SerializeToElement result["input"]
            Expect.equal (input[0].GetProperty("text").GetString()) prompt "not a shell command"
            Expect.isFalse (result.ContainsKey "memory") "process-scoped memory is not an unsupported turn field")

    testCase "old validator pin remains unchanged after new registration" <| fun () -> withNode(fun node ->
        let old=evaluated<JsonElement array*NativeSettingsV300*string*string,NativeSettingsV300> "3.0.1" node "NativeSettings.CheckPair"
        Expect.isError (old(models,{current with Fast=true},current.Model,current.Effort)) "old immutable version reproduces the original defect"
        Expect.isOk (pair node (models,{current with Fast=true},current.Model,current.Effort)) "new version fixes it")
]

#if INTERACTIVE
if runTestsWithCLIArgs [] [||] tests<>0 then failwith "NativeSettingsFodexFunV302Tests failed"
#endif
