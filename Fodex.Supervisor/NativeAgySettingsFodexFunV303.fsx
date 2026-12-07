#if INTERACTIVE
#load "SupervisorReferences.fsx"
#endif
namespace Fodex.Supervisor

open System
open System.Text.Json
open Microsoft.FSharp.Quotations
open LoggerUtil
open Fodex.Supervisor.Contracts.CommandMod
open Fodex.Supervisor.Contracts.Concepts
open Fodex.Supervisor.Contracts.CoreMod

/// AGY 的 model ID 已含 effort preset，不能把 CLI help 的所有 effort 套到每個 ID。
/// 本版只對已查證的 Hydrogen family 提供 scalar effort policy；未知 family 明確拒絕。
module NativeAgySettingsFodexFunV303 =
    let version=System.Version(3,0,3)
    let targetCheck="NativeAgySettings.Check"
    let targetPair="NativeAgySettings.CheckPair"
    let targetFromArguments="NativeAgySettings.FromArguments"
    let hydrogenPrefix="gemini-4-hydrogen-"
    let defaultModel=hydrogenPrefix+"high"
    let defaultEffort="high"

    /// 完整 token 比對：xhigh 不可被 high suffix 規則吃掉。
    /// 例：Hydrogen-medium → Some medium；任意 unknown-high → None。
    let hydrogenPreset (model:string) =
        if model.StartsWith(hydrogenPrefix,StringComparison.Ordinal) then
            match model.Substring(hydrogenPrefix.Length) with
            | ("low" | "medium" | "high" | "xhigh") as effort -> Some effort
            | _ -> None
        else None

    let identifiers (model:JsonElement) =
        ["model";"id"] |> List.choose(fun key ->
            match model.TryGetProperty key with
            | true,value when value.ValueKind=JsonValueKind.String -> Some(value.GetString())
            | _ -> None)

    /// strict pair 不猜使用者希望 model 還是 effort 優先。
    /// 例：medium/high → Error；medium/medium → Ok。只回傳提案，不寫 DB 或取消工作。
    let validate (models:JsonElement array) (proposed:NativeAgySettingsV300) =
        try
            if not(models |> Array.exists(fun item -> identifiers item |> List.contains proposed.Model)) then
                let available=models |> Array.collect(identifiers >> List.toArray) |> Array.distinct |> String.concat ", "
                invalidArg "model" (sprintf "AGY model %s with effort %s is unavailable; selectable models: %s" proposed.Model proposed.Effort available)
            match hydrogenPreset proposed.Model with
            | Some effort when effort=proposed.Effort -> Ok proposed
            | Some effort ->
                invalidArg "effort" (sprintf "AGY model %s requires effort %s; requested %s" proposed.Model effort proposed.Effort)
            | None ->
                raise(NotSupportedException(sprintf "AGY model %s is available, but no verified scalar effort policy exists for requested effort %s; Orchestrator scalar effort is unsupported" proposed.Model proposed.Effort))
        with error -> Error error

    /// 單欄操作先解析完整 pair，再使用與 strict pair 相同的驗證。
    /// 例：high/high + Effort xhigh → xhigh/xhigh，前提是 sibling 真正在此 catalog。
    /// 如果缺 variant 或要求 max，validate 會 Error，current 不被修改。
    let check (models,current:NativeAgySettingsV300,change) =
        try
            let proposed=
                match change with
                | SettingChangeV300.Model value ->
                    {Model=value;Effort=hydrogenPreset value |> Option.defaultValue current.Effort}
                | SettingChangeV300.Effort value ->
                    match hydrogenPreset current.Model with
                    | Some _ -> {Model=hydrogenPrefix+value;Effort=value}
                    | None -> raise(NotSupportedException(sprintf "AGY model %s has no verified sibling-model effort policy" current.Model))
                | _ -> current
            validate models proposed
        with error -> Error error

    let pair (models,current:NativeAgySettingsV300,model,effort) =
        validate models {current with Model=model;Effort=effort}

    /// 僅更新未指定設定的 fallback，不在啟動時暗中 migration。
    /// 舊 Native_Agy_* 的優先權保留到明確 pair change：PrepareChange V101 會移除舊 alias。
    /// 例：沒有 model/effort → Hydrogen-high/high；明確舊 Flash → 原值，由 preflight 診斷。
    let fromArguments (ctx:UniContext) (text:string) : Result<NativeAgySettingsV300,exn> =
        SupervisorArgs.parseText ctx text |> Result.bind(fun options ->
            try
                let model=options.TryGetResult SupervisorArgument.Native_Agy_Model
                          |> Option.orElseWith(fun () -> options.TryGetResult SupervisorArgument.Model)
                          |> Option.defaultValue defaultModel
                let effort=options.TryGetResult SupervisorArgument.Native_Agy_Effort
                           |> Option.orElseWith(fun () -> options.TryGetResult SupervisorArgument.Effort)
                           |> Option.defaultValue defaultEffort
                Ok {Model=model;Effort=effort}
            with error -> Error error)

    let quotation:Expr<JsonElement array*NativeAgySettingsV300*SettingChangeV300 -> FeasibleT<_,NativeAgySettingsV300,exn>> =
        <@ fun _ -> fun input -> check input @>
    let pairQuotation:Expr<JsonElement array*NativeAgySettingsV300*string*string -> FeasibleT<_,NativeAgySettingsV300,exn>> =
        <@ fun _ -> fun input -> pair input @>
    let fromArgumentsQuotation:Expr<UniContext*string -> FeasibleT<_,NativeAgySettingsV300,exn>> =
        <@ fun _ -> fun (ctx,text) -> fromArguments ctx text @>

    [<AutoOpen>]
    module Definitions =
        let builtins=[|
            FodexFunRegistry.declare targetCheck version quotation
            FodexFunRegistry.declare targetPair version pairQuotation
            FodexFunRegistry.declare targetFromArguments version fromArgumentsQuotation |]
