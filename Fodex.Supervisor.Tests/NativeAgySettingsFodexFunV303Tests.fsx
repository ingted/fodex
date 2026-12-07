#if INTERACTIVE
#load "SharedCacheTestSupport.fsx"
#else
module NativeAgySettingsFodexFunV303Tests
#endif

open System
open System.Text.Json
open Expecto
open Fodex.Supervisor
open Fodex.Supervisor.Contracts.CommandMod
open LoggerUtil
open ImplementationTestSupportV300
open SharedCacheTestSupport

let variants=[|"low";"medium";"high";"xhigh"|]
let id effort="gemini-4-hydrogen-"+effort
let models=variants |> Array.map(fun effort -> JsonSerializer.SerializeToElement {|id=id effort;model=id effort;displayName="not used as capability"|})
let current:NativeAgySettingsV300={Model=id "high";Effort="high"}
let pair node=evaluated<JsonElement array*NativeAgySettingsV300*string*string,NativeAgySettingsV300> "3.0.3" node "NativeAgySettings.CheckPair"
let check node=evaluated<JsonElement array*NativeAgySettingsV300*SettingChangeV300,NativeAgySettingsV300> "3.0.3" node "NativeAgySettings.Check"

[<Tests>]
let tests=testList "AGY Hydrogen pair V303" [
    testCase "all four advertised canonical pairs are accepted" <| fun () -> withNode(fun node ->
        for effort in variants do
            Expect.equal (pair node (models,current,id effort,effort) |> required) {Model=id effort;Effort=effort} "full-token preset")

    testCase "strict pair rejects medium-high xhigh-max and unsupported values" <| fun () -> withNode(fun node ->
        for model,effort in [id "medium","high";id "xhigh","max";id "high","xhigh";id "low","medium";id "xhigh","invented"] do
            Expect.isError (pair node (models,current,model,effort)) "caller supplied two explicit conflicting values"
        Expect.equal current {Model=id "high";Effort="high"} "immutable current remains unchanged")

    testCase "single Model change resolves the complete matching pair" <| fun () -> withNode(fun node ->
        let medium=check node (models,current,SettingChangeV300.Model(id "medium")) |> required
        Expect.equal medium {Model=id "medium";Effort="medium"} "not medium/high"
        let xhigh=check node (models,current,SettingChangeV300.Model(id "xhigh")) |> required
        Expect.equal xhigh {Model=id "xhigh";Effort="xhigh"} "xhigh is never parsed as high")

    testCase "single Effort change selects only a catalog-backed sibling" <| fun () -> withNode(fun node ->
        Expect.equal (check node (models,current,SettingChangeV300.Effort "xhigh") |> required) {Model=id "xhigh";Effort="xhigh"} "complete proposal"
        let withoutXhigh=models |> Array.filter(fun item -> item.GetProperty("id").GetString()<>id "xhigh")
        Expect.isError (check node (withoutXhigh,current,SettingChangeV300.Effort "xhigh")) "never invent an unavailable model"
        Expect.isError (check node (models,current,SettingChangeV300.Effort "max")) "CLI-wide max is not a Hydrogen capability")

    testCase "empty or missing catalog entry is distinct from unsupported family policy" <| fun () -> withNode(fun node ->
        Expect.isError (pair node ([||],current,current.Model,current.Effort)) "Fresh empty catalog cannot approve"
        match pair node (models,current,"gemini-3.8-flash-high","high") with
        | Ok _ -> failtest "removed default accepted"
        | Error error ->
            Expect.stringContains error.Message "AGY" "provider"
            Expect.stringContains error.Message "gemini-3.8-flash-high" "requested model"
            Expect.stringContains error.Message "high" "requested effort"
        for unknown in ["future-family-high";"orchestrator"] do
            let catalog=[|JsonSerializer.SerializeToElement {|id=unknown;model=unknown;displayName="Hydrogen High"|}|]
            match pair node (catalog,current,unknown,"high") with
            | Ok _ -> failtest "unknown effort rules must not be guessed"
            | Error error -> Expect.isTrue (error :? NotSupportedException) "available ID, unsupported policy")

    testCase "FromArguments uses new fallback while preserving explicit and legacy values" <| fun () -> withNode(fun node ->
        let parse=evaluated<UniContext*string,NativeAgySettingsV300> "3.0.3" node "NativeAgySettings.FromArguments"
        Expect.equal (parse(ctx,"--native-adapter agy") |> required) current "new default"
        Expect.equal (parse(ctx,"--native-adapter agy --model gemini-4-hydrogen-medium --effort medium") |> required) {Model=id "medium";Effort="medium"} "explicit pair"
        let old="--native-adapter agy --native-agy-model gemini-3.8-flash-high --native-agy-effort high --model gemini-4-hydrogen-medium --effort medium"
        Expect.equal (parse(ctx,old) |> required) {Model="gemini-3.8-flash-high";Effort="high"} "no silent migration; explicit pair operation must remove legacy aliases")

    testCase "canonical output still uses the existing AGY argv quotation and resume SID" <| fun () -> withNode(fun node ->
        let canonical=check node (models,current,SettingChangeV300.Model(id "medium")) |> required
        let args=evaluated<NativeAgySettingsV300*string*string option,string list> "3.0.1" node "NativeAgySettings.Arguments"
        let prompt="do not execute: $(x);\nquoted \"text\""
        let result=args(canonical,prompt,Some "agy-sid") |> required
        Expect.sequenceEqual (result |> List.pairwise |> List.filter(fun (key,_) -> List.contains key ["--model";"--effort";"--conversation";"-p"]))
            ["-p",prompt;"--model",id "medium";"--effort","medium";"--conversation","agy-sid"] "prompt and typed SID remain separate argv values")

    testCase "old V302 pin keeps original semantics while V303 closes the gap" <| fun () -> withNode(fun node ->
        let old=evaluated<JsonElement array*NativeAgySettingsV300*string*string,NativeAgySettingsV300> "3.0.2" node "NativeAgySettings.CheckPair"
        Expect.isOk (old(models,current,id "medium","high")) "immutable old reproduction"
        Expect.isError (pair node (models,current,id "medium","high")) "new strict policy")
]

#if INTERACTIVE
if runTestsWithCLIArgs [] [||] tests<>0 then failwith "NativeAgySettingsFodexFunV303Tests failed"
#endif
