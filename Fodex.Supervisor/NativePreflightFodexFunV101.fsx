#if INTERACTIVE
#load "SupervisorReferences.fsx"
#endif
namespace Fodex.Supervisor

open System
open System.Text.Json
open System.Threading.Tasks
open Microsoft.FSharp.Quotations
open Fodex.Supervisor.Contracts.Concepts

/// V101 保留既有 scope/cache/MCP/cancellation 次序，只更新 provider 的 pair policy pin。
/// SessionReady 沒有改語意，仍使用 V100 的 1.0.0，避免無理由產生第二個版本。
module NativePreflightFodexFunV101 =
    let version=System.Version(1,0,1)
    let target="Native.PrepareTurn"
    let required=function Ok value -> value | Error(error:exn) -> raise error

    /// 例：Codex priority Fast 可以通過；AGY medium/high 在 MCP 或生成 process 前拒絕。
    /// catalog Stale/Error 與不存在的 model 分開，不能以失敗查詢的舊資料核准設定。
    /// q 不捕捉 node，管理查詢仍經既有 single-flight，caller token 只取消本次等待。
    let prepare ((node,ctx,(provider,executable,directory),settings,ensureMcp,ct):NativePreflightInputV100)=task {
        try
            ct.ThrowIfCancellationRequested()
            let scope=FodexFunBinding.pin<NativeModelScopeInputV100,NativeModelDirectoryScopeV100> node (Some "1.0.0") NativeModelDirectoryFodexFunV100.targetScope
            let key=scope(node,provider,executable,directory) |> required
            let query=FodexFunBinding.pin<NativeModelDirectoryInputV100,Task<Result<NativeModelCatalogSnapshotV100,exn>>> node (Some "1.0.0") NativeModelDirectoryFodexFunV100.target
            let! snapshot=(FodexFunBinding.invokeAsync query (node,ctx,key,false)).WaitAsync ct
            let models=
                match snapshot with
                | Ok(Fresh(_,items)) -> items
                | Ok(Stale(_,_,error)) | Error error -> raise(InvalidOperationException("模型清單暫時無法取得",error))
            if provider="agy" then
                let check=FodexFunBinding.pin<JsonElement array*NativeAgySettingsV300*string*string,NativeAgySettingsV300> node (Some "3.0.3") NativeAgySettingsFodexFunV303.targetPair
                check(models,{Model=settings.Model;Effort=settings.Effort},settings.Model,settings.Effort) |> required |> ignore
            else
                let check=FodexFunBinding.pin<JsonElement array*NativeSettingsV300*string*string,NativeSettingsV300> node (Some "3.0.2") NativeSettingsFodexFunV302.targetPair
                check(models,settings,settings.Model,settings.Effort) |> required |> ignore
            ct.ThrowIfCancellationRequested()
            if provider="agy" && ensureMcp then
                let ensure=FodexFunBinding.pin<NativeAgyCacheInputV100,Task<Result<unit,exn>>> node (Some "1.0.0") NativeMcpConfigurationFodexFunV100.targetAgy
                let url=node.Settings.Config.GetString("fodex.shared-cache.url","http://127.0.0.1:18825/mcp")
                let! registered=FodexFunBinding.invokeAsync ensure (node,ctx,executable,directory,url,ct)
                match registered with
                | Ok () -> ()
                | Error _ when ct.IsCancellationRequested -> ct.ThrowIfCancellationRequested()
                | Error error ->
                    NLog.LogManager.GetLogger("Fodex.Native.MCP").Warn("Cache MCP registration unavailable; ordinary native execution continues. Error type: {0}",error.GetType().Name)
            return Ok models
        with error -> return Error error }

    let quotation:Expr<NativePreflightInputV100 -> FeasibleT<_,Task<Result<JsonElement array,exn>>,exn>> =
        <@ fun _ -> fun input -> Ok(prepare input) @>
    [<AutoOpen>]
    module Definitions =
        let builtins=[|FodexFunRegistry.declare target version quotation|]
