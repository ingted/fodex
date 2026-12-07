#if INTERACTIVE
#load "SupervisorReferences.fsx"
#endif
namespace Fodex.Supervisor

open System
open System.IO
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open Microsoft.FSharp.Quotations
open Fodex.Supervisor.Contracts.CommandMod
open Fodex.Supervisor.Contracts.Concepts
open Fodex.Supervisor.Contracts.CoreMod

/// 與 pair 準備相同的 invocation resources，最後一個設定輸入改為單欄 change。
/// implementation alias，不擴充 Contract，也不在資源外保存第二份 participant 狀態。
type NativeSettingChangeInputV101=FodexNode*LoggerUtil.UniContext*string*AgentSessionId option*bool*NativeSettingsV300*SettingChangeV300*CancellationToken

/// 明確 model pair 操作的唯一準備邊界；準備成功仍不代表 owner 已取消／套用／保存。
/// V101 排除會蓋回新值的 AGY 舊 alias，並先驗證序列化後的 canonical pair。
module NativeModelChangeFodexFunV101 =
    let version=System.Version(1,0,1)
    let target="NativeModel.PrepareChange"
    let targetSetting="NativeModel.PrepareSettingChange"
    let required=function Ok value -> value | Error(error:exn) -> raise error

    /// 例：舊 args 的 Native_Agy_Model=Flash，明確切 Hydrogen-medium/medium 後，
    /// 只保留 Model/Effort 一組設定；重啟時不會因舊 alias 優先而讀回 Flash。
    /// SID/provider/permission/version args 不變，失敗無 cancel/start/save 副作用。
    let prepare ((node,ctx,arguments,sid,busy,current,model,effort,ct):NativeModelChangeInputV100)=task {
        try
            ct.ThrowIfCancellationRequested()
            let options=SupervisorArgs.parseText ctx arguments |> required
            let provider,executable=
                match options.GetResult(SupervisorArgument.Native_Adapter,defaultValue="app-server") with
                | "agy" -> "agy",options.GetResult(SupervisorArgument.Agy_Exe,defaultValue=NativeAgyModelCatalogFodexFunV300.defaultExecutable())
                | "exec" | "app-server" | "codex" -> "codex",options.GetResult(SupervisorArgument.Codex_Exe,defaultValue=NativeAgentV200.executable())
                | _ -> invalidArg "arguments" "Participant arguments contain an unknown native adapter"
            let checkSession=FodexFunBinding.pin<NativeModelSessionCheckInputV100,unit> node (Some "1.0.0") NativePreflightFodexFunV100.targetSession
            checkSession(provider,sid,busy) |> required
            let proposed={current with Model=model;Effort=effort}
            let directory=options.GetResult(SupervisorArgument.Working_Directory,defaultValue=Environment.CurrentDirectory) |> Path.GetFullPath
            let query=FodexFunBinding.pin<NativePreflightInputV100,Task<Result<JsonElement array,exn>>> node (Some "1.0.1") NativePreflightFodexFunV101.target
            let! result=FodexFunBinding.invokeAsync query (node,ctx,(provider,executable,directory),proposed,false,ct)
            let catalog=result |> required
            let native=options.GetAllResults() |> List.filter(function
                | SupervisorArgument.Model _ | SupervisorArgument.Effort _
                | SupervisorArgument.Native_Agy_Model _ | SupervisorArgument.Native_Agy_Effort _ -> false
                | _ -> true)
            let versions=FodexCommanddHelper.ParseStr ctx arguments
            let versionText=FodexCommanddHelper.Parser.PrintCommandLineArguments(versions.GetAllResults())
                            |> Array.map JsonSerializer.Serialize<string> |> String.concat " "
            let updated=SupervisorArgs.format(native@[SupervisorArgument.Model model;SupervisorArgument.Effort effort])+
                        sprintf " --fast %b --memory %b " proposed.Fast proposed.Memory+versionText
            if provider="agy" then
                let parse=FodexFunBinding.pin<LoggerUtil.UniContext*string,NativeAgySettingsV300> node (Some "3.0.3") NativeAgySettingsFodexFunV303.targetFromArguments
                let restored=parse(ctx,updated) |> required
                if restored.Model<>model || restored.Effort<>effort then invalidOp "Canonical AGY arguments did not preserve the validated pair"
            else
                let restored=NativeSettingsFodexFunV300.fromArguments ctx updated |> required
                if restored<>proposed then invalidOp "Canonical Codex arguments did not preserve the validated settings"
            return Ok(catalog,proposed,updated)
        with error -> return Error error }

    /// 單欄命令必須先由真正 provider 解成完整設定，才進 strict pair 準備。
    /// 例：AGY high/high + Effort xhigh → xhigh/xhigh；Codex Fast true 保留 model/effort。
    /// 兩次讀取共用既有 Fresh cache/single-flight；沒有額外生成或新的 cache。
    let prepareSetting ((node,ctx,arguments,sid,busy,current,change,ct):NativeSettingChangeInputV101)=task {
        try
            ct.ThrowIfCancellationRequested()
            let options=SupervisorArgs.parseText ctx arguments |> required
            let provider,executable=
                match options.GetResult(SupervisorArgument.Native_Adapter,defaultValue="app-server") with
                | "agy" -> "agy",options.GetResult(SupervisorArgument.Agy_Exe,defaultValue=NativeAgyModelCatalogFodexFunV300.defaultExecutable())
                | "exec" | "app-server" | "codex" -> "codex",options.GetResult(SupervisorArgument.Codex_Exe,defaultValue=NativeAgentV200.executable())
                | _ -> invalidArg "arguments" "Participant arguments contain an unknown native adapter"
            let checkSession=FodexFunBinding.pin<NativeModelSessionCheckInputV100,unit> node (Some "1.0.0") NativePreflightFodexFunV100.targetSession
            checkSession(provider,sid,busy) |> required
            if provider="agy" then
                match change with
                | SettingChangeV300.Fast _ | SettingChangeV300.Memory _ ->
                    raise(NotSupportedException "AGY does not expose Codex Fast/memory controls")
                | _ -> ()
            let scope=FodexFunBinding.pin<NativeModelScopeInputV100,NativeModelDirectoryScopeV100> node (Some "1.0.0") NativeModelDirectoryFodexFunV100.targetScope
            let directory=options.GetResult(SupervisorArgument.Working_Directory,defaultValue=Environment.CurrentDirectory) |> Path.GetFullPath
            let key=scope(node,provider,executable,directory) |> required
            let query=FodexFunBinding.pin<NativeModelDirectoryInputV100,Task<Result<NativeModelCatalogSnapshotV100,exn>>> node (Some "1.0.0") NativeModelDirectoryFodexFunV100.target
            let! snapshot=(FodexFunBinding.invokeAsync query (node,ctx,key,false)).WaitAsync ct
            let models=match snapshot with
                       | Ok(Fresh(_,items)) -> items
                       | Ok(Stale(_,_,error)) | Error error -> raise(InvalidOperationException("模型清單暫時無法取得",error))
            let proposed=
                if provider="agy" then
                    let check=FodexFunBinding.pin<JsonElement array*NativeAgySettingsV300*SettingChangeV300,NativeAgySettingsV300> node (Some "3.0.3") NativeAgySettingsFodexFunV303.targetCheck
                    let next=check(models,{Model=current.Model;Effort=current.Effort},change) |> required
                    {current with Model=next.Model;Effort=next.Effort}
                else
                    let check=FodexFunBinding.pin<JsonElement array*NativeSettingsV300*SettingChangeV300,NativeSettingsV300> node (Some "3.0.2") NativeSettingsFodexFunV302.targetCheck
                    check(models,current,change) |> required
            let preparePair=FodexFunBinding.pin<NativeModelChangeInputV100,Task<Result<NativeModelChangeOutputV100,exn>>> node (Some "1.0.1") target
            return! FodexFunBinding.invokeAsync preparePair (node,ctx,arguments,sid,busy,proposed,proposed.Model,proposed.Effort,ct)
        with error -> return Error error }

    let quotation:Expr<NativeModelChangeInputV100 -> FeasibleT<_,Task<Result<NativeModelChangeOutputV100,exn>>,exn>> =
        <@ fun _ -> fun input -> Ok(prepare input) @>
    let settingQuotation:Expr<NativeSettingChangeInputV101 -> FeasibleT<_,Task<Result<NativeModelChangeOutputV100,exn>>,exn>> =
        <@ fun _ -> fun input -> Ok(prepareSetting input) @>
    [<AutoOpen>]
    module Definitions =
        let builtins=[|FodexFunRegistry.declare target version quotation
                       FodexFunRegistry.declare targetSetting version settingQuotation|]
