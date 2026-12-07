// LINE owns the output format; the native agent only returns ordinary Markdown.
// File reads and media publication run before the existing output transaction.
#if INTERACTIVE
#load "LineV4References.fsx"
#r "SkiaSharp.dll"
#else
module LineV4ImageReply
#endif
open System
open System.IO
open System.Text.Json
open System.Text.RegularExpressions
open System.Threading
open System.Threading.Tasks
open Microsoft.Data.SqlClient
open SkiaSharp
open LineV4Media
module G=PulseTrade.Comm.ResourceNode.Line.LineGeneratorProtocol

exception ImageReplyFailed of string
type ReplyPart = ReplyText of string | ReplyImage of string

/// This directory belongs to one wrapper turn. A native answer cannot publish
/// an arbitrary local file, another participant's artifact, or a network share.
let turnDirectory outputRoot (wrapper:Guid) (batch:Guid) =
    Path.GetFullPath(Path.Combine(outputRoot,"line-images",wrapper.ToString("N"),batch.ToString("N")))

/// Preserve the human instruction. This adds the transport's artifact convention,
/// not a screenshot command or permission to bypass a native tool restriction.
let describe (directory:string) (prompt:string) =
    let envelope=System.Text.Json.Nodes.JsonNode.Parse(prompt).AsObject()
    let instruction=envelope["instruction"].GetValue<string>()
    envelope["outputImageDirectory"]<-System.Text.Json.Nodes.JsonValue.Create directory
    envelope["instruction"]<-System.Text.Json.Nodes.JsonValue.Create(
        instruction+" 如果答案包含你實際產生的圖片，請保存 PNG/JPEG 到 outputImageDirectory，並在完成答案以標準 Markdown 圖片引用 ![說明](<完整檔案路徑>) 回傳；Fodex 會保存圖片並交付到 LINE。不要只描述圖片、不要輸出 base64 或自訂 JSON。仍遵守原有工具權限；工具拒絕或失敗時請如實說明，不繞過限制。")
    envelope.ToJsonString()

/// Example: "請看：![截圖](<C:/.../screen shot.png>)" keeps the caption and
/// produces an image part. Ordinary links and fenced examples remain text.
let split (text:string) =
    let pattern= @"(?m)^```[^\r\n]*[\s\S]*?^```[^\r\n]*$|!\[(?:[^\]\r\n]|\\.)*\]\((?<path><[^>\r\n]+>|[^)\r\n]+)\)"
    // A timeout prevents pathological model output from occupying a worker.
    let matches=Regex.Matches(text,pattern,RegexOptions.None,TimeSpan.FromSeconds 1.)
    let parts=ResizeArray<ReplyPart>()
    let mutable offset=0
    let mutable count=0
    for found:Match in matches do
        if found.Groups["path"].Success then
            if found.Index>offset then parts.Add(ReplyText(text.Substring(offset,found.Index-offset)))
            parts.Add(ReplyImage(found.Groups["path"].Value.Trim().Trim('<','>')))
            offset<-found.Index+found.Length
            count<-count+1
    if count>20 then raise(ImageReplyFailed "單次回答最多可交付 20 張圖片。")
    if offset<text.Length then parts.Add(ReplyText(text.Substring offset))
    parts.ToArray()

let imagePath directory (reference:string) =
    if String.IsNullOrWhiteSpace reference || reference.StartsWith("\\\\",StringComparison.Ordinal) then
        raise(ImageReplyFailed "圖片必須位於本輪輸出目錄。")
    let decoded=Uri.UnescapeDataString reference
    let value=
        if decoded.StartsWith("file:",StringComparison.OrdinalIgnoreCase) then
            let uri=Uri decoded
            if not(String.IsNullOrEmpty uri.Host) && uri.Host<>"localhost" then
                raise(ImageReplyFailed "不接受遠端檔案圖片。")
            uri.LocalPath
        elif Regex.IsMatch(decoded,"^[A-Za-z][A-Za-z0-9+.-]*://") then
            raise(ImageReplyFailed "請回傳本輪產生的 PNG/JPEG 檔案，不接受外部圖片網址。")
        else decoded
    let root=Path.GetFullPath directory
    let path=Path.GetFullPath(value,root)
    let relative=Path.GetRelativePath(root,path)
    if Path.IsPathRooted relative || relative=".." || relative.StartsWith(".."+string Path.DirectorySeparatorChar,StringComparison.Ordinal) then
        raise(ImageReplyFailed "圖片路徑超出本輪輸出目錄。")
    if not(List.contains (Path.GetExtension(path).ToLowerInvariant()) [".png";".jpg";".jpeg"]) then
        raise(ImageReplyFailed "僅支援 PNG 與 JPEG 圖片。")
    let mutable entry=path
    while not(String.IsNullOrEmpty entry) do
        if File.Exists entry || Directory.Exists entry then
            if (File.GetAttributes entry &&& FileAttributes.ReparsePoint)<>enum<FileAttributes> 0 then
                raise(ImageReplyFailed "圖片路徑不可經過 symbolic link 或 junction。")
        entry<-Path.GetDirectoryName entry
    path

/// Use PTC's installed encoder, preserving its pinned Skia version. Both LINE
/// URLs can serve this JPEG: at most 2048px and below the 1 MB preview limit.
/// Oversized noisy images reduce quality; the native source file is unchanged.
let jpeg (bytes:byte[]) =
    if bytes.Length=0 || bytes.Length>originalMaxBytes then raise(ImageReplyFailed "圖片大小超出 10 MB 限制。")
    use encoded=SKData.CreateCopy bytes
    use codec=SKCodec.Create encoded
    if isNull codec || not(List.contains codec.EncodedFormat [SKEncodedImageFormat.Png;SKEncodedImageFormat.Jpeg]) ||
       codec.Info.Width<1 || codec.Info.Height<1 || int64 codec.Info.Width*int64 codec.Info.Height>40_000_000L then
        raise(ImageReplyFailed "圖片不是有效的 PNG/JPEG，或像素數超出限制。")
    let normalized=
        try PulseTrade.Comm.ResourceNode.Line.LineConversationProjection.compressJpeg bytes
        with :? InvalidOperationException as error when error.Message.StartsWith("line-conversation-image-",StringComparison.Ordinal) ->
            // A valid header can still contain an incomplete pixel payload.
            // Report this once; retrying an already completed model cannot fix it.
            raise(ImageReplyFailed "圖片內容損毀，無法轉成 LINE 可用的 JPEG。")
    if normalized.Length<=previewMaxBytes then normalized else
    use bitmap=SKBitmap.Decode normalized
    use image=SKImage.FromBitmap bitmap
    [70;55;40;25;10]
    |> List.tryPick(fun quality ->
        use data=image.Encode(SKEncodedImageFormat.Jpeg,quality)
        if not(isNull data) && data.Size<=int64 previewMaxBytes then Some(data.ToArray()) else None)
    |> Option.defaultWith(fun () -> raise(ImageReplyFailed "圖片無法縮至 LINE 預覽大小限制。"))

let readJpeg directory reference (ct:CancellationToken) = task {
    try
        let path=imagePath directory reference
        use stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true)
        if stream.Length>int64 originalMaxBytes then return raise(ImageReplyFailed "圖片大小超出 10 MB 限制。") else
        let bytes=Array.zeroCreate<byte>(int stream.Length)
        do! stream.ReadExactlyAsync(bytes.AsMemory(),ct)
        return jpeg bytes
    with
    | :? FileNotFoundException | :? DirectoryNotFoundException ->
        return raise(ImageReplyFailed "模型引用的圖片檔案不存在。")
    | :? UnauthorizedAccessException ->
        return raise(ImageReplyFailed "無法讀取模型引用的圖片檔案。")
    | :? ArgumentException | :? NotSupportedException ->
        return raise(ImageReplyFailed "模型引用的圖片路徑無效。") }

/// Persist bytes before granting URLs. Repeated publication reuses content by
/// SHA-256; the final URLs are fixed by the normal immutable C transaction.
/// The callback only publishes already validated JPEG bytes, never a model path.
let publish (connectionString:string) (store:ImageProviderStore) scope (bytes:byte[]) (ct:CancellationToken) = task {
    let digest=sha256Hex bytes
    use connection=new SqlConnection(connectionString)
    do! connection.OpenAsync ct
    use command=new SqlCommand("INSERT dbo.PtcLineMediaV1(MediaId,ContentType,ContentBytes) SELECT @id,'image/jpeg',@bytes WHERE NOT EXISTS(SELECT 1 FROM dbo.PtcLineMediaV1 WITH(UPDLOCK,HOLDLOCK) WHERE MediaId=@id)",connection)
    command.CommandTimeout<-10
    command.Parameters.AddWithValue("@id",digest) |> ignore
    command.Parameters.Add("@bytes",Data.SqlDbType.VarBinary,-1).Value<-bytes
    let! _=command.ExecuteNonQueryAsync ct
    store.RecordImage(digest,bytes,scope)
    return store.PublishImage(digest,scope,DateTimeOffset.UtcNow.AddDays 30.) }

/// Preserve message order and text pagination. Example: text/image/text becomes
/// three LINE messages, not a JSON instruction for the language model.
let prepare directory (publishJpeg:byte[]->CancellationToken->Task<PublishedImage>) text ct = task {
    let messages=ResizeArray<JsonElement>()
    for part in split text do
        match part with
        | ReplyText value when not(String.IsNullOrWhiteSpace value) ->
            for page in LineV4OrderedOutput.textPages G.defaultLimits value do
                use document=JsonDocument.Parse page
                for item in document.RootElement.EnumerateArray() do messages.Add(item.Clone())
        | ReplyImage path ->
            let! bytes=readJpeg directory path ct
            let! urls=publishJpeg bytes ct
            for address in [urls.OriginalUrl;urls.PreviewUrl] do
                let mutable uri=Unchecked.defaultof<Uri>
                if not(Uri.TryCreate(address,UriKind.Absolute,&uri)) || uri.Scheme<>Uri.UriSchemeHttps then
                    invalidOp "line-image-publication-must-be-https"
            messages.Add(G.element {|``type``="image";originalContentUrl=urls.OriginalUrl;previewImageUrl=urls.PreviewUrl|})
        | _ -> ()
    if messages.Count=0 then raise(ImageReplyFailed "回答沒有可交付的文字或圖片。")
    let pages=messages.ToArray() |> Array.chunkBySize G.defaultLimits.MaxMessagesPerUnit
              |> Array.map(fun page -> JsonSerializer.Serialize page |> G.contentBytesWithin G.defaultLimits.MaxOutputUnitBytes G.defaultLimits.MaxMessagesPerUnit |> LineV4OrderedOutput.required)
    if pages.Length>G.defaultLimits.MaxPagesPerOrigin || (pages |> Array.sumBy(fun bytes -> int64 bytes.Length))>G.defaultLimits.MaxResultBytesPerOrigin then
        raise(ImageReplyFailed "回答超出 LINE 分頁限制。")
    return pages }
