// Regression: a completed native answer containing an image must become a LINE
// image message. Printing its Markdown path is not successful image delivery.
#if INTERACTIVE
#load "LineV4DeliveryTestSupport.fsx"
#r "SkiaSharp.dll"
#else
module LineV4ImageReplyTests
#endif
open System
open System.IO
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open Expecto
open SkiaSharp
open Microsoft.Data.SqlClient
open PulseTrade.Comm.ResourceNode.Dynamic
open LineV4ImageReply
module G=PulseTrade.Comm.ResourceNode.Line.LineGeneratorProtocol

let withImages action =
    let directory=Path.Combine(Path.GetTempPath(),"fodex-line-image-tests",Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory directory |> ignore
    try
        use bitmap=new SKBitmap(240,120)
        use canvas=new SKCanvas(bitmap)
        canvas.Clear SKColors.CornflowerBlue
        use image=SKImage.FromBitmap bitmap
        use data=image.Encode(SKEncodedImageFormat.Png,100)
        File.WriteAllBytes(Path.Combine(directory,"shot.png"),data.ToArray())
        action directory
    finally Directory.Delete(directory,true)

let publishFixture (count:int ref) (bytes:byte[]) (_:CancellationToken) =
    count.Value<-count.Value+1
    use data=SKData.CreateCopy bytes
    use codec=SKCodec.Create data
    Expect.equal codec.EncodedFormat SKEncodedImageFormat.Jpeg "publisher receives decoded/re-encoded JPEG"
    Expect.isLessThanOrEqual bytes.Length LineV4Media.previewMaxBytes "both URLs satisfy preview byte limit"
    Task.FromResult({OriginalUrl="https://example.invalid/original";PreviewUrl="https://example.invalid/preview"}:LineV4Media.PublishedImage)

let run directory count text = prepare directory (publishFixture count) text CancellationToken.None |> LineV4TestSupport.wait

let messageTypes (pages:byte[][]) =
    pages |> Array.collect(fun bytes ->
        use document=JsonDocument.Parse(bytes)
        document.RootElement.EnumerateArray()
        |> Seq.map(fun item -> item.GetProperty("type").GetString())
        |> Seq.toArray)

[<Tests>]
let tests=testSequenced <| testList "LINE v4 outgoing image regression" [
    testCase "artifact instruction preserves input and isolates wrapper turns" <| fun () ->
        let wrapper,batch=Guid.NewGuid(),Guid.NewGuid()
        let directory=turnDirectory (Path.GetTempPath()) wrapper batch
        Expect.notEqual directory (turnDirectory (Path.GetTempPath()) wrapper (Guid.NewGuid())) "another turn owns another directory"
        use result=JsonDocument.Parse(describe directory "{\"instruction\":\"人類的原始要求\",\"items\":[{\"text\":\"給我一張畫面截圖\"}]}")
        let item=result.RootElement.GetProperty("items").[0]
        Expect.equal (item.GetProperty("text").GetString()) "給我一張畫面截圖" "input data is not rewritten"
        Expect.stringStarts (result.RootElement.GetProperty("instruction").GetString()) "人類的原始要求" "instruction is retained"
        Expect.equal (result.RootElement.GetProperty("outputImageDirectory").GetString()) directory "artifact convention has an exact turn directory"
    testCase "native image reference is delivered as an image, not a path" <| fun () ->
        withImages(fun directory ->
            let published=ref 0
            let pages=run directory published "![畫面截圖](shot.png)"
            Expect.equal (messageTypes pages) [|"image"|] "LINE needs an image message, not Markdown text"
            use document=JsonDocument.Parse(pages[0])
            Expect.equal (document.RootElement[0].GetProperty("originalContentUrl").GetString()) "https://example.invalid/original" "publisher URL is used"
            Expect.equal published.Value 1 "one image publication")
    testCase "text and images preserve order and multiline Chinese" <| fun () ->
        withImages(fun directory ->
            let pages=run directory (ref 0) "說明\n![畫面](<shot.png>)\n完成"
            Expect.equal (messageTypes pages) [|"text";"image";"text"|] "mixed reply retains order"
            use document=JsonDocument.Parse(pages[0])
            Expect.equal (document.RootElement[0].GetProperty("text").GetString()) "說明\n" "text is not rephrased")
    testCase "plain answers retain the existing text pagination bytes" <| fun () ->
        let text=String.replicate 5001 "中"
        let expected=LineV4OrderedOutput.textPages G.defaultLimits text
        let actual=run (Path.GetTempPath()) (ref 0) text
        Expect.equal actual expected "no image means no output format change"
    testCase "fenced Markdown examples are not published" <| fun () ->
        let published=ref 0
        let pages=run (Path.GetTempPath()) published "例子：\n```markdown\n![例](does-not-exist.png)\n```\n"
        Expect.equal published.Value 0 "example is text"
        Expect.equal (messageTypes pages) [|"text"|] "fenced code remains readable"
    testCase "outside path and external URL are rejected before publication" <| fun () ->
        withImages(fun directory ->
            for reference in ["../secret.png";"https://example.invalid/secret.png";"file://another-host/secret.png"] do
                let published=ref 0
                Expect.throws (fun () -> run directory published ("![x]("+reference+")") |> ignore) "unowned input cannot be read or fetched"
                Expect.equal published.Value 0 "no publication on rejected reference")
    testCase "missing and corrupt image produce a visible failure" <| fun () ->
        withImages(fun directory ->
            File.WriteAllText(Path.Combine(directory,"invalid.png"),"not an image")
            File.WriteAllBytes(Path.Combine(directory,"truncated.png"),File.ReadAllBytes(Path.Combine(directory,"shot.png"))[0..32])
            for name in ["missing.png";"invalid.png";"truncated.png"] do
                let published=ref 0
                Expect.throwsT<ImageReplyFailed> (fun () -> run directory published ("![x]("+name+")") |> ignore) "permanent invalid input completes as failure rather than retrying forever"
                Expect.equal published.Value 0 "invalid image is never published")
    testCase "SQL media and capability survive publisher disposal" <| fun () ->
        // Only the two media tables are needed. These columns/constraints mirror
        // PTCLine.Conversation.Schema.sql; no production catalog is modified.
        LineV4TestSupport.withDatabase(fun cs -> withImages(fun directory ->
            use connection=new SqlConnection(cs)
            connection.Open()
            use schema=new SqlCommand("""
CREATE TABLE dbo.PtcLineMediaV1 (
 MediaId char(64) COLLATE Latin1_General_100_BIN2 NOT NULL PRIMARY KEY,
 ContentType varchar(64) NOT NULL, ContentBytes varbinary(max) NOT NULL,
 ByteLength AS DATALENGTH(ContentBytes) PERSISTED,
 CreatedAtUtc datetime2(7) NOT NULL DEFAULT SYSUTCDATETIME(),
 CHECK(MediaId NOT LIKE '%[^0-9a-f]%'), CHECK(DATALENGTH(ContentBytes)>0 AND DATALENGTH(ContentBytes)<=10000000));
CREATE TABLE dbo.PtcLineMediaCapabilityV1 (
 CapabilityHash binary(32) NOT NULL PRIMARY KEY, MediaId char(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
 ExpiresAtUtc datetime2(7) NOT NULL, RevokedAtUtc datetime2(7) NULL,
 FOREIGN KEY(MediaId) REFERENCES dbo.PtcLineMediaV1(MediaId));
""",connection)
            schema.ExecuteNonQuery() |> ignore
            let bytes=readJpeg directory "shot.png" CancellationToken.None |> LineV4TestSupport.wait
            let ready:ProviderReady=
                {Identity={ProviderId="fodex.line-v3-image";IncarnationId="fixture";Revision=1L}
                 CatalogIncarnationId="fixture";CatalogRevision=1L
                 Routes=[{SpecId=LineV4Media.dynamicImageSpecId;ExternalOrigin="https://example.invalid";EffectivePathTemplate=LineV4Media.dynamicImagePathTemplate}]}
            let urls=
                use original=new LineV4Media.ImageProviderStore(LineV4Media.createDbImageStorage cs)
                original.SetRegistrationState ready
                let result=publish cs original "test-turn" bytes CancellationToken.None |> LineV4TestSupport.wait
                publish cs original "test-turn" bytes CancellationToken.None |> LineV4TestSupport.wait |> ignore
                Expect.equal (Convert.ToInt32(LineV4TestSupport.scalar cs "SELECT COUNT(*) FROM dbo.PtcLineMediaV1")) 1 "content reuse by digest"
                result
            // New store has no RecordImage cache. It must load both the URL's
            // capability and its JPEG bytes from SQL.
            use restored=new LineV4Media.ImageProviderStore(LineV4Media.createDbImageStorage cs)
            Expect.equal (restored.OpenImage("before-ready","unused","original",false)).StatusCode 503 "restart must register before serving"
            restored.SetRegistrationState ready
            let capability=(Uri urls.OriginalUrl).Segments |> Array.map(fun part -> part.Trim('/')) |> Array.find(fun part -> part.Length=43)
            for variant in ["original";"preview"] do
                let response=restored.OpenImage(variant,capability,variant,false)
                Expect.equal response.StatusCode 200 "published capability survives restart"
                let read={RouteHandle={Value="fixture"};Provider={ProviderId="fodex.line-v3-image";IncarnationId="fixture";Revision=1L}
                          RequestId=variant;StreamId=Option.get response.BodyHandle;Offset=0L;MaxBytes=65536
                          DeadlineUnixMilliseconds=DateTimeOffset.UtcNow.AddMinutes(1.).ToUnixTimeMilliseconds()}
                let chunk=restored.BodyChannel.ReadChunkAsync CancellationToken.None read |> LineV4TestSupport.wait |> Result.defaultWith failwith
                Expect.equal chunk.Bytes bytes "restored HTTP body bytes match the originally published JPEG"
                Expect.isTrue chunk.Eof "fixture is completely read"))
    testCase "six images are paged within the protocol bound" <| fun () ->
        withImages(fun directory ->
            let pages=run directory (ref 0) (String.replicate 6 "![shot](shot.png)\n")
            Expect.equal pages.Length 2 "five messages per LINE reply unit"
            Expect.equal (messageTypes pages) (Array.create 6 "image") "no image is truncated")
    testCase "prepared image output remains byte-identical through chunk replay" <| fun () ->
        withImages(fun directory ->
            let bytes=(run directory (ref 0) "![shot](shot.png)")[0]
            let reference:G.ResultRef={GeneratorProviderId="fixture";StorageIdentity="fixture-storage";OriginRef=G.OriginRef.Receipt(Guid.NewGuid());OutputOrdinal=0;ResultVersion=1L}
            let scope:G.DisplayScope={ConversationKeyHash=String.replicate 64 "a";Root=None;PageScope=Some "query"}
            let saved=LineV4OrderedOutput.output reference scope G.WorkOutcome.Succeeded G.ResultDisposition.Reply bytes
            let chunk=LineV4OrderedOutput.chunk G.defaultLimits 0L bytes.Length saved
            Expect.equal chunk.Bytes bytes "later /next must not rebuild a different image URL"
            Expect.equal chunk.ContentDigest (G.sha256 bytes) "digest describes the exact published image message")
    testCase "worker publishes a completed image or a permanent failure without resending native work" <| fun () ->
        for missing in [false;true] do
            LineV4TestSupport.withDatabase(fun cs -> withImages(fun directory ->
                let ct=CancellationToken.None
                let store,admission=LineV4DeliveryTestSupport.setup cs
                let h,identity,raw=LineV4TestSupport.eventRequest store "group-a" (Some "authorized-id") 2L "給我一張畫面截圖"
                let receipt=
                    match admission.AcceptAsync(h,identity,"test",raw,ct) |> LineV4TestSupport.wait with
                    | G.AdmissionReply.Admitted value -> value
                    | other -> failtestf "Expected admission: %A" other
                let work=LineV4OrderedWorkStore.WorkStore store
                work.InitializeAsync ct |> LineV4TestSupport.finish
                use connection=new SqlConnection(cs)
                connection.Open()
                use due=new SqlCommand("UPDATE dbo.LineFodexV3Batches SET DueAtUtc=DATEADD(second,-1,SYSUTCDATETIME());UPDATE dbo.LineFodexV3OrderedAdmissions SET DueAt=DATEADD(second,-1,SYSUTCDATETIME()) WHERE Kind='BatchMember'",connection)
                due.ExecuteNonQuery() |> ignore
                let origin=LineV4TestSupport.scalar cs "SELECT Origin FROM dbo.LineFodexV3OrderedAdmissions WHERE Kind='BatchMember'" |> unbox<Guid>
                let lease=work.ClaimAsync(origin,Guid.NewGuid(),ct) |> LineV4TestSupport.wait |> Option.get
                let target=LineV4DeliveryTestSupport.root store
                let text=if missing then "![畫面](missing.png)" else "![畫面](shot.png)"
                let event=JsonSerializer.Serialize {|format="Fodex.ReActEdge";schemaVersion=5;
                                                    edge={|value={|Item1={|Case="Participant";Item={|Item1=1L;Item2={|Item1=target.Mapping.WrapperId|}|}|}
                                                                   Item2={|Case="Human"|};Item3={|Case="AgentEnd";streamId=9L;causedBy=1L;data={|Case="Message";msg=text|}|}|}|}|}
                let calls=ResizeArray<string>()
                let native=LineV4OrderedNative.OrderedNative(fun (request,_) ->
                    calls.Add request.op
                    let data=
                        match request.op with
                        | "create" -> JsonSerializer.SerializeToElement {|json=true|}
                        | "send" -> JsonSerializer.SerializeToElement {|requestId=request.id;state="Accepted"|}
                        | "receive" -> JsonSerializer.SerializeToElement {|requestId=request.requestId;completed=true;timedOut=false;cursor=9L;events=[|{|streamId=9L;text=event|}|]|}
                        | other -> failtestf "Unexpected native operation: %s" other
                    Task.FromResult data)
                let materialize:LineV4OrderedExecution.MaterializeBatch=fun _ -> Task.FromResult(Some "fixture prompt")
                let prepareReply:LineV4OrderedExecution.PrepareReply=fun (_,reply,token) -> prepare directory (publishFixture(ref 0)) reply.Text token
                let execution=LineV4OrderedExecution.Execution(work,native,materialize,prepareReply=prepareReply)
                for _ in 1..3 do execution.BatchAsync(lease,ct) |> LineV4TestSupport.finish
                Expect.equal (calls.ToArray()) [|"create";"send";"receive"|] "completion only observes the original operation"
                Expect.isNone (work.ClaimAsync(origin,Guid.NewGuid(),ct) |> LineV4TestSupport.wait) "both outcomes are terminal, not retries"
                let result=store.ReadResultAsync(h,{RequestOriginRef=lease.Row.Origin;BindingDigest=Some receipt.BindingDigest},ct) |> LineV4TestSupport.wait
                match result with
                | G.ResultReply.Ready ready ->
                    let expected=if missing then G.WorkOutcome.Failed else G.WorkOutcome.Succeeded
                    Expect.equal ready.Output.Outcome expected "missing image is a visible failed result"
                    match ready.Content with
                    | Some(G.OutputContent.InlineMessages content) ->
                        Expect.equal (messageTypes [|G.strictUtf8.GetBytes content|]) [|if missing then "text" else "image"|] "worker commits prepared image pages"
                    | _ -> failtest "fixture should produce one inline output"
                | other -> failtestf "Expected terminal output: %A" other))
    testCase "real SQL restart and next retain the unattempted image reference" <| fun () ->
        // Real isolated SQL persistence; URLs come from a fixture publisher.
        // This is a protocol/recovery test, not a claim of LINE HTTP delivery.
        LineV4TestSupport.withDatabase(fun cs -> withImages(fun directory ->
            let store,admission=LineV4DeliveryTestSupport.setup cs
            let h0,r0=LineV4DeliveryTestSupport.next store admission 2L
            LineV4DeliveryTestSupport.acknowledge store h0 r0 G.SubjectState.Accepted 1L
            let h,identity,raw=LineV4TestSupport.eventRequest store "group-a" (Some "authorized-id") 3L "給我一張畫面截圖"
            admission.AcceptAsync(h,identity,"test",raw,LineV4TestSupport.ct) |> LineV4TestSupport.wait |> ignore
            let saved=store.UseTransactionAsync(LineV4TestSupport.ct,fun db -> LineV4OrderedStore.findAdmission db LineV4TestSupport.ct h) |> LineV4TestSupport.wait |> Option.get
            let pages=run directory (ref 0) "![畫面](shot.png)"
            let outputs=LineV4OrderedExecution.outputsFromPages saved G.WorkOutcome.Succeeded (Some pages)
            store.CompleteAsync(saved,outputs,(fun _ -> Task.FromResult()),LineV4TestSupport.ct) |> LineV4TestSupport.finish
            let metadata,bytes=outputs[0]
            let claim=Guid.NewGuid()
            let outcome:G.DeliveryOutcome=
                {OutcomeId=Guid.NewGuid()
                 Carrier={RequestOriginRef=saved.Origin;CarrierRoute=h.RequestRoute;CarrierRevision=1L;Decision=G.CarrierDecision.OutputReply metadata.OutputRef
                          ClaimId=Some claim;DeliveryGeneration=Some 1L;ReplyObservation=G.ReplyObservation.NeverAttempted}
                 Subject=Some {OutputRef=metadata.OutputRef;SubjectRevision=1L;CurrentDeliveryGeneration=1L;CurrentClaimId=Some claim;State=G.SubjectState.AvailableForNext}}
            store.RecordOutcomeAsync(h,outcome,LineV4TestSupport.ct) |> LineV4TestSupport.wait |> ignore
            let restored=LineV4OrderedStore.OrderedStore(LineV4StoreAsync.AsyncStore cs,"fodex-line-v3")
            restored.InitializeAsync LineV4TestSupport.ct |> LineV4TestSupport.finish
            let resumed=LineV4OrderedAdmission.Admission(restored,LineV4TestSupport.settings cs,Guid.NewGuid(),"authorized-id")
            let _,next=LineV4DeliveryTestSupport.next restored resumed 4L
            Expect.equal next.Output.OutputRef metadata.OutputRef "next selects the existing image output"
            Expect.equal next.Output.ContentDigest (G.sha256 bytes) "restart does not rebuild publication URLs"
            match next.Content with
            | Some(G.OutputContent.InlineMessages content) ->
                Expect.equal (G.strictUtf8.GetBytes content) bytes "exact persisted image message"
            | _ -> failtest "small image message should be inline"))
]

#if INTERACTIVE
if runTestsWithCLIArgs [] [||] tests<>0 then failwith "LineV4ImageReplyTests failed"
#endif
