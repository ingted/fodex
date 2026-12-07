#if INTERACTIVE
#load "SharedCacheTestSupport.fsx"
#else
module ModelPolicySqlV101Tests
#endif
open System
open System.Text.Json
open Microsoft.FSharp.Quotations
open Expecto
open Fodex.Supervisor
open Fodex.Supervisor.Contracts.Concepts
open ImplementationTestSupportV300
open SharedCacheTestSupport

type CodexPolicyInput=JsonElement array*NativeSettingsV300*SettingChangeV300
let overlay:Expr<CodexPolicyInput -> FeasibleT<_,NativeSettingsV300,exn>> =
    <@ fun _ -> fun _ -> Error(InvalidOperationException "MODEL_POLICY_SQL_OVERLAY" :> exn) @>
let input:CodexPolicyInput=
    [|JsonSerializer.SerializeToElement {|id="catalog-model";model="catalog-model";supportedReasoningEfforts=[|{|reasoningEffort="high"|}|];serviceTiers=[|{|id="priority"|}|]|}|],
    {Model="catalog-model";Effort="high";Fast=false;Memory=true},SettingChangeV300.Fast(Some true)

[<Tests>]
let tests=testSequenced <| testList "Model policy SQL V101" [
    testCase "new Codex quotation supports SQL override tombstone and isolated BaseCD fallback" <| fun () -> withDatabase(fun _ ->
        withNode(fun writer ->
            FodexFunctions.initialize()
            FodexFunRegistry.register writer NativeSettingsFodexFunV302.targetCheck (System.Version(3,0,2)) overlay
            withNode(fun reader ->
                let loaded=evaluated<CodexPolicyInput,NativeSettingsV300> "3.0.2" reader NativeSettingsFodexFunV302.targetCheck
                match loaded input with
                | Error error -> Expect.equal error.Message "MODEL_POLICY_SQL_OVERLAY" "serialized q loaded in a different node"
                | Ok _ -> failtest "SQL overlay ignored")
            let registry=VersionRegistry<FeasibleFun<CodexPolicyInput,NativeSettingsV300,exn>>(writer)
            registry.CleanVersioned(NativeSettingsFodexFunV302.targetCheck,fun () -> [|System.Version(3,0,2)|])
            withNode(fun restored ->
                let absent=FodexFun<CodexPolicyInput,NativeSettingsV300,exn>(restored,NativeSettingsFodexFunV302.targetCheck) |> FodexFun.pin(Some "3.0.2")
                Expect.isNone absent "durable tombstone does not revive BaseCD"))
        withDatabase(fun _ -> withNode(fun independent ->
            let fallback=evaluated<CodexPolicyInput,NativeSettingsV300> "3.0.2" independent NativeSettingsFodexFunV302.targetCheck
            Expect.isTrue (fallback input |> required).Fast "another SQL authority still has the builtin q")))
]
#if INTERACTIVE
if runTestsWithCLIArgs [] [||] tests<>0 then failwith "ModelPolicySqlV101Tests failed"
#endif
