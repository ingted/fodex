#if INTERACTIVE
#load "SupervisorReferences.fsx"
#endif
namespace Fodex.Supervisor

open System
open System.Collections.Generic
open System.Text.Json
open Microsoft.FSharp.Quotations
open Fodex.Supervisor.Contracts.CommandMod
open Fodex.Supervisor.Contracts.Concepts

/// Codex settings V302：catalog 的 Fast 可能以 priority 或 fast 表達。
/// capability 只認 ID；wire 統一 priority/default，與 reasoning effort 分開。
/// 舊 V300/V301 保留原語意，已 pin 舊版的 node 不因載入此檔而改行為。
module NativeSettingsFodexFunV302 =
    let version=System.Version(3,0,2)
    let targetCheck="NativeSettings.Check"
    let targetPair="NativeSettings.CheckPair"
    let targetExec="NativeSettings.ExecArguments"
    let targetTurn="NativeSettings.TurnParameters"

    let text (key:string) (item:JsonElement) =
        match item.TryGetProperty key with
        | true,value when value.ValueKind=JsonValueKind.String -> Some(value.GetString())
        | _ -> None

    let isFastTier id = id="priority" || id="fast"
    let wireTier fast = if fast then "priority" else "default"

    /// 例：6.2-sol/ultra 只在該 model advertised efforts 內才有效。
    /// catalog 由 caller 的 Fresh preflight 提供；此純函數不查 CLI、不改 actor/DB。
    /// 回傳整組設定，讓 owner 在成功後一次套用，避免產生不相容的中間態。
    let validate (models:JsonElement array) (proposed:NativeSettingsV300) =
        try
            let available=models |> Array.choose(text "model") |> String.concat ", "
            let found=models |> Array.tryFind(fun item ->
                text "model" item=Some proposed.Model || text "id" item=Some proposed.Model)
            let model=found |> Option.defaultWith(fun () ->
                invalidArg "model" (sprintf "Codex model %s with effort %s is unavailable; selectable models: %s" proposed.Model proposed.Effort available))
            let efforts=model.GetProperty("supportedReasoningEfforts").EnumerateArray()
                        |> Seq.choose(text "reasoningEffort") |> Set.ofSeq
            if not(efforts.Contains proposed.Effort) then
                invalidArg "effort" (sprintf "Codex model %s does not advertise effort %s; supported: %s" proposed.Model proposed.Effort (String.concat ", " efforts))
            if proposed.Fast then
                let supported=
                    match model.TryGetProperty "serviceTiers" with
                    | true,tiers when tiers.ValueKind=JsonValueKind.Array ->
                        tiers.EnumerateArray() |> Seq.exists(fun tier -> text "id" tier |> Option.exists isFastTier)
                    | _ -> false
                if not supported then
                    invalidArg "fast" (sprintf "Codex model %s with effort %s does not advertise Fast (priority/fast)" proposed.Model proposed.Effort)
            Ok proposed
        with error -> Error error

    /// 單欄操作保持其餘欄位；例如 Fast None 是 toggle，不會改 model/effort。
    let check (models,current:NativeSettingsV300,change) =
        let proposed=
            match change with
            | SettingChangeV300.Model value -> {current with Model=value}
            | SettingChangeV300.Effort value -> {current with Effort=value}
            | SettingChangeV300.Fast value -> {current with Fast=Option.defaultValue (not current.Fast) value}
            | SettingChangeV300.Memory value -> {current with Memory=Option.defaultValue (not current.Memory) value}
        validate models proposed

    /// 例：old/low → new/high 驗證最終 pair，不先把 new/low 送進 owner。
    let pair (models,current:NativeSettingsV300,model,effort) =
        validate models {current with Model=model;Effort=effort}

    /// 與 V300 共用既有 memory 與 exec/resume argv builder，只改 tier alias。
    /// argv 交給 Proc Supervisor；prompt 繼續由 stdin 傳輸，不插入 shell 字串。
    let execArguments (settings:NativeSettingsV300,sandbox:string,sid:string option) =
        NativeSettingsFodexFunV300.memoryArguments settings.Memory |> Result.map(fun memory ->
            memory @ ["-c";"service_tier="+JsonSerializer.Serialize(wireTier settings.Fast)]
            @ NativeExecV208.arguments settings.Model settings.Effort sandbox sid)

    /// 這是 turn/start payload；turn/steer 仍由原 transport 只送 input，不使用此 builder。
    /// requested tier 不代表服務實際 served tier；後者僅在 native 明確回報時才能顯示。
    let turnParameters (settings:NativeSettingsV300,sid:string,prompt:string) : Result<IDictionary<string,obj>,exn> =
        Ok(dict ["threadId",box sid;"input",box [|{|``type``="text";text=prompt|}|]
                 "model",box settings.Model;"effort",box settings.Effort
                 "serviceTier",box(wireTier settings.Fast)])

    let quotation:Expr<JsonElement array*NativeSettingsV300*SettingChangeV300 -> FeasibleT<_,NativeSettingsV300,exn>> =
        <@ fun _ -> fun input -> check input @>
    let pairQuotation:Expr<JsonElement array*NativeSettingsV300*string*string -> FeasibleT<_,NativeSettingsV300,exn>> =
        <@ fun _ -> fun input -> pair input @>
    let execQuotation:Expr<NativeSettingsV300*string*string option -> FeasibleT<_,string list,exn>> =
        <@ fun _ -> fun input -> execArguments input @>
    let turnQuotation:Expr<NativeSettingsV300*string*string -> FeasibleT<_,IDictionary<string,obj>,exn>> =
        <@ fun _ -> fun input -> turnParameters input @>

    [<AutoOpen>]
    module Definitions =
        let builtins=[|
            FodexFunRegistry.declare targetCheck version quotation
            FodexFunRegistry.declare targetPair version pairQuotation
            FodexFunRegistry.declare targetExec version execQuotation
            FodexFunRegistry.declare targetTurn version turnQuotation |]
