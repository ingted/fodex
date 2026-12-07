#if INTERACTIVE
#load "CompiledFixtureReferences.fsx"
#else
module ParticipantManagerFodexFunV409Tests
#endif
open System
open System.IO
open System.Threading
open System.Threading.Tasks
open Expecto
open Akka.Actor
open Fodex.Supervisor
open Fodex.Supervisor.Contracts.CommandMod
open Fodex.Supervisor.Contracts.Concepts
open Fodex.Supervisor.Contracts.CoreMod
open ImplementationTestSupportV300
open ImplementationTestSupportV301
open SharedCacheTestSupport
open NativeOwnerTestSupportV413

let raw (loop:ReActLoop<string,obj>) owner adapter model=loop.CreateParticipants(owner,1,ReActParticipantKind.RawExec,"--native-adapter "+adapter+" --model "+model+" --effort high") |> wait |> required |> Array.exactlyOne
let rawSettings (loop:ReActLoop<string,obj>) participant=loop.PinManagedParticipantSettings(Some "4.0.2") participant |> wait |> required |> fst
let saved node cs session participant=evaluated<string*ReActParticipantSessionId*ReActParticipant,string option> "4.0.2" node ParticipantConfigurationFodexFunV402.targetLoad (cs,session,participant) |> required |> Option.get

[<Tests>]
let tests=testSequenced <| testList "Participant manager model V409" [
    testCase "AGY raw scalar changes persist the canonical sibling and leave main independent" <| fun () -> withOwner(fun node cs loop session owner wrapper _ folder _ ->
        let participant=raw loop owner "agy" (hydrogen "high")
        command loop owner wrapper (sprintf "/effort(%d) xhigh" (fst participant)) |> wait |> required |> ignore
        let value=rawSettings loop participant
        Expect.equal (value.Model,value.Effort) (hydrogen "xhigh","xhigh") "raw owner uses the same policy"
        let parsed=SupervisorArgs.parseText ctx (saved node cs session participant) |> required
        Expect.equal (parsed.GetResult SupervisorArgument.Model) value.Model "persisted model"
        Expect.equal (parsed.GetResult SupervisorArgument.Effort) value.Effort "persisted effort"
        Expect.equal ((settings(loop.ResolveParticipant(main loop session) |> required) |> fst).Model) (hydrogen "high") "root not changed"
        Expect.isFalse (File.Exists(Path.Combine(folder,"started.ready"))) "no native generation")
    testCase "Codex raw Fast validates priority and survives serialized arguments" <| fun () -> withOwner(fun node cs loop session owner wrapper _ _ _ ->
        let participant=raw loop owner "exec" "test"
        command loop owner wrapper (sprintf "/fast(%d)" (fst participant)) |> wait |> required |> ignore
        Expect.isTrue (rawSettings loop participant).Fast "actual native settings"
        Expect.isTrue (NativeSettingsFodexFunV300.fromArguments ctx (saved node cs session participant) |> required).Fast "saved speed")
    testCase "raw invalid AGY pair leaves arguments unchanged and does not invoke CLI" <| fun () -> withOwner(fun node cs loop session owner _ _ folder _ ->
        let participant=raw loop owner "agy" (hydrogen "high")
        let before=saved node cs session participant
        Expect.isError (loop.SetNativeModel(participant,hydrogen "medium","high") |> required |> wait) "strict explicit pair"
        Expect.equal (saved node cs session participant) before "no persistence mutation"
        Expect.isFalse (File.Exists(Path.Combine(folder,"started.ready"))) "no native process")
]
#if INTERACTIVE
;;
if runTestsWithCLIArgs [] [||] tests<>0 then failwith "ParticipantManagerFodexFunV409Tests failed"
#endif
