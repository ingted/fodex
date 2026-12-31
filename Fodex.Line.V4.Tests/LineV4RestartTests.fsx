// Real disposable SQL + the production protocol actor/execution, without LINE or a native CLI.
#if INTERACTIVE
#load "LineV4TestSupport.fsx"
#else
module LineV4RestartTests
#endif
open System
open System.Text.Json
open System.Threading.Tasks
open Akka.Actor
open Expecto
open PersistedConcurrentSortedList.Type
open LineV4TestSupport
open LineV4OrderedOutput
open LineV4OrderedStore
open LineV4OrderedAdmission
open LineV4OrderedWorkStore
open PulseTrade.Comm.ResourceNode.Line.LineGeneratorProtocol
module G=PulseTrade.Comm.ResourceNode.Line.LineGeneratorProtocol

let openStore cs =
    let store=OrderedStore(LineV4StoreAsync.AsyncStore cs,"fodex-line-v3")
    store.InitializeAsync ct |> finish
    store

/// This is the actual fCell wire, not a call around GeneratorActor's metadata/binding checks.
let send (actor:IActorRef) request =
    let wire=G.requestText request |> required
    let reply=actor.Ask<fCell2<string>>((fCell2.S wire:fCell2<string>),TimeSpan.FromSeconds 5.) |> wait
    match reply with
    | fCell2.S text -> G.decodeReplyText text |> required
    | _ -> failtest "Expected string-cell protocol reply"

let endpoint (node:ActorSystem) cs store metadata wake =
    let admission=Admission(store,settings cs,Guid.NewGuid(),"authorized-id")
    let bindings=[|{Account="test";LogicalBindingId="binding";BindingRevision=1L}|]
    node.ActorOf(Props.Create(fun () -> new LineV4OrderedActor.GeneratorActor(store,admission,(fun () -> bindings),metadata,wake)),"ordered")

let count cs table=scalar cs ("SELECT COUNT(*) FROM dbo."+table) |> Convert.ToInt32

[<Tests>]
let tests=testSequenced <| testList "LINE v4 restart boundary" [
    testCase "explicit route database is accepted separately from the provider database" <| fun () ->
        let parsed=LineV4Options.parser.ParseCommandLine [|"--line-route-database";"PTC_00351_Rn109B";"--database";"FodexTestsV300_provider"|]
        let args=LineV4Options.parser.PrintCommandLineArguments(parsed.GetAllResults())
        Expect.contains args "PTC_00351_Rn109B" "route DB is a provider startup option"
        Expect.contains args "FodexTestsV300_provider" "provider event/quotation DB remains independent"
    testCase "lost Admit reply, new actor system and a failed metadata read never duplicate batch or native send" <| fun () -> withDatabase(fun cs ->
        let first=openStore cs
        let h,i,raw=eventRequest first "restart-group" (Some "authorized-id") 1L "one original prompt"
        let committed=TaskCompletionSource<unit>(TaskCreationOptions.RunContinuationsAsynchronously)
        let node1=ActorSystem.Create("v4-before-"+Guid.NewGuid().ToString("N"))
        let mutable alive=true
        try
            let actor=endpoint node1 cs first (fun _ -> Task.FromResult("test",Array.copy raw)) (fun () -> committed.TrySetResult() |> ignore)
            // The caller loses the response: the actor still commits and wakes execution.
            actor.Tell((fCell2.S(G.requestText(G.Request.Admit(h,i)) |> required):fCell2<string>),ActorRefs.Nobody)
            committed.Task |> wait
            let origin=scalar cs "SELECT Origin FROM dbo.LineFodexV3OrderedAdmissions" |> unbox<Guid>
            let work=WorkStore first
            work.InitializeAsync ct |> finish
            scalar cs "UPDATE dbo.LineFodexV3Batches SET DueAtUtc=DATEADD(second,-1,SYSUTCDATETIME()); UPDATE dbo.LineFodexV3OrderedAdmissions SET DueAt=DATEADD(second,-1,SYSUTCDATETIME()); CREATE TABLE dbo.RestartFixtureNativeCalls(OperationId varchar(32) NOT NULL); SELECT 1" |> ignore
            let calls=ResizeArray<string>()
            let native=LineV4OrderedNative.OrderedNative(fun (request,_) ->
                calls.Add request.op
                if request.op="send" then
                    use connection=new Microsoft.Data.SqlClient.SqlConnection(cs)
                    connection.Open()
                    use command=new Microsoft.Data.SqlClient.SqlCommand("INSERT dbo.RestartFixtureNativeCalls VALUES(@id)",connection)
                    command.Parameters.AddWithValue("@id",request.id) |> ignore
                    command.ExecuteNonQuery() |> ignore
                Task.FromResult(if request.op="create" then JsonSerializer.SerializeToElement {|json=true|}
                                else JsonSerializer.SerializeToElement {|requestId=(if request.op="receive" then request.requestId else request.id);state="Accepted"|}))
            let execution=LineV4OrderedExecution.Execution(work,native,(fun _ -> Task.FromResult(Some "materialized original prompt")))
            let lease=work.ClaimAsync(origin,Guid.NewGuid(),ct) |> wait |> Option.get
            execution.BatchAsync(lease,ct) |> finish // seals/materializes, without sending
            execution.BatchAsync(lease,ct) |> finish // saves DispatchStarted, then sends once
            Expect.equal (count cs "RestartFixtureNativeCalls") 1 "a native dispatch actually occurred"
            node1.Terminate().WaitAsync(TimeSpan.FromSeconds 10.) |> finish
            alive<-false

            // New objects/system, same durable DB; no in-memory receipt cache survives.
            let restored=openStore cs
            let mutable failMetadata=true
            use node2=ActorSystem.Create("v4-after-"+Guid.NewGuid().ToString("N"))
            try
                let actor=endpoint node2 cs restored (fun _ ->
                    if failMetadata then Task.FromException<string*byte[]>(InvalidOperationException "fixture-metadata-unavailable")
                    else Task.FromResult("test",Array.copy raw)) ignore
                Expect.throws (fun () -> send actor (G.Request.Admit(h,i)) |> ignore) "metadata failure is not a fabricated receipt"
                Expect.equal (count cs "LineFodexV3OrderedAdmissions",count cs "LineFodexV3Batches",count cs "RestartFixtureNativeCalls") (1,1,1) "failure cannot repeat side effects"
                failMetadata<-false
                for _ in 1..3 do
                    match send actor (G.Request.Admit(h,i)) with
                    | Reply.Admission(_,G.AdmissionReply.AlreadyAdmitted receipt) -> Expect.equal receipt.ReceiptId origin "original Origin returned after lost response"
                    | other -> failtestf "Expected AlreadyAdmitted: %A" other
                match send actor (G.Request.Admit(h,{i with AdmissionSequence=2L})) with
                | Reply.Admission(_,G.AdmissionReply.Conflict _) -> ()
                | other -> failtestf "Changed canonical identity must conflict: %A" other

                // Crash the old fixture lease, then recover its persisted dispatch barrier.
                scalar cs "UPDATE dbo.LineFodexV3OrderedAdmissions SET LeaseUntil=DATEADD(second,-1,SYSUTCDATETIME()),DueAt=DATEADD(second,-1,SYSUTCDATETIME()); SELECT 1" |> ignore
                let recoveredWork=WorkStore restored
                recoveredWork.InitializeAsync ct |> finish
                let next=recoveredWork.ClaimAsync(origin,Guid.NewGuid(),ct) |> wait |> Option.get
                Expect.isGreaterThan next.Row.Epoch lease.Row.Epoch "successor owns a new fence"
                let recovered=LineV4OrderedExecution.Execution(recoveredWork,native,(fun _ -> failtest "must observe saved Sending, not rematerialize"))
                recovered.BatchAsync(next,ct) |> finish
                Expect.equal (calls |> Seq.filter((=) "receive") |> Seq.length) 1 "recovery observes the original operation"
                Expect.throws (fun () -> execution.BatchAsync(lease,ct) |> finish) "old lease cannot execute after recovery"
                Expect.equal (count cs "LineFodexV3OrderedAdmissions",count cs "LineFodexV3Batches",count cs "RestartFixtureNativeCalls") (1,1,1) "one admission, one batch, one actual send"
            finally node2.Terminate().WaitAsync(TimeSpan.FromSeconds 10.) |> finish
        finally if alive then node1.Terminate().WaitAsync(TimeSpan.FromSeconds 10.) |> finish)
    testCase "metadata failure before first Admit persists no receipt, root or batch and same identity can retry" <| fun () -> withDatabase(fun cs ->
        let store=openStore cs
        let h,i,raw=eventRequest store "new-group" (Some "authorized-id") 1L "new prompt"
        let mutable failMetadata=true
        use node=ActorSystem.Create("v4-metadata-"+Guid.NewGuid().ToString("N"))
        try
            let actor=endpoint node cs store (fun _ ->
                if failMetadata then Task.FromException<string*byte[]>(TimeoutException "fixture-route-timeout")
                else Task.FromResult("test",Array.copy raw)) ignore
            Expect.throws (fun () -> send actor (G.Request.Admit(h,i)) |> ignore) "no fake terminal response on missing metadata"
            Expect.equal (count cs "LineFodexV3OrderedAdmissions",count cs "LineFodexV3Sessions",count cs "LineFodexV3Batches") (0,0,0) "no admission side effects before authoritative input"
            failMetadata<-false
            match send actor (G.Request.Admit(h,i)) with
            | Reply.Admission(_,G.AdmissionReply.Admitted _) -> ()
            | other -> failtestf "Same request should recover: %A" other
            Expect.equal (count cs "LineFodexV3OrderedAdmissions",count cs "LineFodexV3Sessions",count cs "LineFodexV3Batches") (1,1,1) "one acceptance after metadata is restored"
        finally node.Terminate().WaitAsync(TimeSpan.FromSeconds 10.) |> finish)
]
#if INTERACTIVE
if runTestsWithCLIArgs [] (fsi.CommandLineArgs |> Array.skip 1) tests<>0 then failwith "LineV4RestartTests failed"
#endif
