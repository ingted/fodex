# Fodex.Supervisor v1.0.0 implementations

目前互動入口請看 [M022：同一 Fodex.Supervisor.exe 的互動模式](README.M022.md)；
原有 main/sub、wrapper/raw、agy/codex 組合測試保留於 [M021](README.M021.md)。下方是早期版本說明。

## 2026-12-07 model policy／既有 session migration

Program V417 共用 Console.ParseStartup 4.1.1：main 預設 AGY `gemini-4-hydrogen-high/high`，sub 預設 Codex wrapper/exec `gpt-6.2-sol/high`，Fast=false、memory=true。指定 `--mainagent-type codex` 時 main 預設 app-server；明確 `--native-adapter exec` 優先。新預設不覆蓋明確或持久化的設定；帳戶目錄暫時不可用不代表舊模型已撤除。

- CLI／service／v4 的共用 factory 是 FodexAgent 4.1.5，wrapper/registration 4.1.3、manager 4.0.9、adapters 3.0.7。舊版檔與 registry pin 保留。
- 最新入口為 ProgramV418：Console.Run 4.1.4、Service.Run 1.0.12；LINE v4 使用 Service.StartOnNode 1.0.2。冷建立沿 ServiceWrapper 1.0.10／ObservedWrapper 1.0.2，將同步 factory 與首次 quotation SQL resolve 放到短命專用 thread，讓它等待的 actor／SQL continuation 能使用 shared worker。turn、SID、graph、清理與錯誤協議不改；不是全面把非同步工作搬到獨立 thread。
- Console.Run 4.1.4 在第一個需要 wrapper 的指令才建立同 node 的 dedicated cache loop／MCP host；help／exit 保持離線。退出先收 native/factory，再關 cache HTTP、釋 SQL lease、結束 node，沿用共同 shutdown deadline。configured port 若已有其他 owner，啟動明確失敗並保留既有 owner。無 SID 的 failed turn 保留 native terminal 的原始理由，不再覆蓋成 Codex sid 訊息。
- Codex Settings 3.0.2 按目前 model 的 advertised efforts／serviceTiers 檢查，Fast 的 wire tier 統一 `priority`，Standard 為 `default`；`ultra` effort 與 `ultrafast` tier 不混用。不從「Fast」顯示名稱猜能力。
- AGY Settings 3.0.3 支援帳戶 Fresh 目錄中的 Hydrogen low/medium/high/xhigh canonical pair。單欄 `/effort xhigh` 解析為 xhigh/xhigh；明確的完整 pair 若互相矛盾即拒絕。未知 family/Orchestrator 的 scalar effort 明確 unsupported。
- 管理操作透過 IAgent／ReActLoop owner，先驗 provider/SID、Fresh catalog 與完整設定，才取消／保存／套用。SQL 保存失敗不套用 native；舊 AGY alias 在成功的明確變更時移除，重啟讀回 canonical pair。首次 AGY turn 尚無真 SID 時保留工作並拒絕變更。
- 既有 root 用 service `set_model` 或 LINE `**model <SID或Topic> <model> <effort>`；既有 sub 用 ReActLoop.SetNativeModel／編號命令。先 inventory／dry run，再明確套用失效項目；保留有效選擇、provider、N、WSID、native SID 與名冊，不直接 UPDATE SQL。

實際測試、候選與 migration 進度以 [WBS](../notes/202612/20261207/00035.agent%20更新.fix與migration.WBS.md) 為準；這段使用說明不代表尚未驗收的 LINE／部署已通過。下列 V100/V101 內容繼續作歷史參考。

目前的 M010–M016 腳本、共用 logger 與驗收方式請看 [README.M010-M016.md](README.M010-M016.md)。

目前 FGL-native 核心開發請看 [README.V200.md](README.V200.md)。以下保留 V100/V101 歷史說明；
其不相容來源已列為 `None`，不可把以下舊 MVP 步驟當成目前 V200 的完成狀態。

Contract 保持不變。18 個 function target 分為三類，每個 target 註冊的都是 quotation → `FeasibleFun` → `FodexFun`；相同 input 先準備函數，再交給該函數執行。

- `CliFodexFunV100.fsx`：CliStart、PromptConvert。
- `IAgentFodexFunV100.fsx`：Start、Stop、Send、GetSessionId、AcquireParticipant、ExportReActDataStreamJsonl。
- `ReActLoopFodexFunV100.fsx`：10 個 ReActLoop operations，以及擁有 topology／stream ordering 的 handler。

呼叫路徑為 `wrapper.Send → wrapper actor → ReActLoop member → handler → participant.Send`。Native 回報也走 ReActLoop。除各 façade 的實作外，不直接操作其 actor ref；reply-to 的 Akka request/reply 不屬於其他 Agent 的入口。

Wrapper 與 Native 使用 object-expression IAgent。Wrapper 維護自己的 children；Native 維護自己的 Codex connection。沒有 Application.executeTurn、全域 completion dictionary 或旁路 state store。v1 具體 actors 使用 `IAgent<string,obj>`，讓使用者字串與少量 mailbox DU 共用 Send；Contract 的泛型與其他版本不受限制。

## SQL Server

`FODEX_SQL_CONNECTION_STRING` 指定現有 DB；不要將含密碼的連線字串提交進 Git。`ReActDataStoreV100.initialize()` 建立：

- `dbo.FodexReActEvent`：wrapper session/address + stream id 為 primary key，保存完整 JSON event。
- `dbo.FodexNativeSession`：logical participant 對應可 resume 的 Codex thread id。

ReActLoop handler 序列寫入；INSERT commit 成功後才更新狀態與交給 sink。`Collect` 查 DB；JSONL 僅用於匯出。匯出逐列讀 SQL，不需要活著的 actor，也不需要知道 prompt 泛型：

```fsharp
ReActDataStoreV100.exportJsonl ((wrapperGuid, None), @"F:\new-handoff.jsonl")
```

目的檔必須不存在。`streamId=0` 是 V100 請 handler 配號的慣例；正數為指定編號，必須遞增。每個 handler 維護一個 root session 的完整 graph，所有該 session 的 participant 共用同一 handler。

## Native 與 COT

FAkka.Proc.Supervisor 1.572.3 直接管理 `codex app-server --listen ws://127.0.0.1:PORT`。啟動步驟以 `ProcessSopStep[]` 組合。每個 Native 自己持有連線，沒有中介 worker executable。WebSocket 是本機實驗性 transport，協定依 [官方 App Server 文件](https://learn.chatgpt.com/docs/app-server)。

建立 Native 必須明確指定 `--model`、`--effort`。thread/start 與 turn/start 都傳入 model；turn/start 傳入 effort。V100 支援 start／steer／interrupt／resume；`exec` 尚未提供 adapter，建立時會明確回傳 Error。互動 approval/tool server requests 不在本版 adapter 內，會拒絕；預設為 read-only + never。

`/wrapper_cot` 依照人的指令建立獨立 Native，不能帶入 main 的 resume id。V100 附上最近 200 events、最多 80,000 字元的 persisted context；這是有界輸入政策，**不是精確 20K token 計數**。COT 結論經持久化後送給 main；main 忙碌時 steer，idle 時 start。輔助 participant 完成後停止並移除。

同一 wrapper session 重建會重新綁定 main（V100 logical id = 2）並使用 SQL 保存的 Codex id。Resume 失敗保留 id，可用 GetSessionId 查詢並離線匯出 handoff；不自動換一個 main session。

## Build、測試與 FSI

```powershell
dotnet build Fodex.Supervisor.slnx
dotnet run --project Fodex.Supervisor.Tests
```

Expecto 使用 localhost / Windows integrated authentication，建立本輪唯一 `FodexTests_<guid>` DB，結束後刪除。真實 Codex smoke 為 opt-in：設定 `FODEX_TEST_CODEX=1` 再執行測試；會驗證 wrapper.Send、同 session restart/resume、SQL history 與 offline export。

M001 demo 不再修改。M002 使用獨立輸出資料夾，避免覆蓋正在被 VS FSI 載入的 DLL：

```powershell
dotnet build Fodex.Supervisor/Fodex.Supervisor.fsproj -p:OutDir=F:/fodex/Fodex.Supervisor/bin/M002/
```

開啟 `WrapperIAgentDemo.M002.fsx`，修改完整的 `defaultArgumentsText` 後在 Visual Studio FSI 全選執行。未設定 connection env 時，demo 會建立參數指定的 DB（預設 localhost/Fodex）；它會 Start、顯示兩種 session id、實際 Send 一個 ping，然後留下 `wrapper`、`send`、`getCodexSessionId`、`exportJsonl`、`stop` 可繼續操作。等待只存在 demo／測試，不在 Library 另建協調層。

## M003 / V101：保留 queue 與可讀輸出

M002 與所有 V100 檔案保留原樣；Contract 不變。V100 本來沒有 history queue：handler 直接寫 SQL，`Collect` 直接讀 SQL，不存在「sink 後把 queue 清空」的動作。

V101 的 `ReActLoopFodexFunV101.fsx` 在 handler 內持有 `Queue<ReActDataStream<string>>`。每筆資料先由 SQL commit，成功後才 enqueue，最後才 routing／呼叫 user sink；DB 失敗不會 enqueue 或輸出。所有 stream（包括 HumanInit、NativeToWrapper 等非 user output）都保留，沒有 dequeue／clear／容量淘汰。這是刻意保留的記憶體歷史，長 session 的記憶體用量會持續增加。

handler 重建時從同 session 的 SQL history 補回 queue 與最後 stream id，不把舊歷史重新輸出給 user。DB 仍是 durable authority；`Collect` 保持 SQL 查詢。

唯讀 queue 操作位於 implementation 的 ReActLoop extension，沒有新增 Contract member。它透過 target `ReActLoopReadRetainedHistory` 的 quotation → FeasibleFun → FodexFun 向 handler 要快照；回傳外層 array 與內層 ReActData arrays 的副本，不暴露 Queue 本身。使用時綁定一次以 pin 版本：

```fsharp
let readHistory = reActLoop.PinRetainedHistoryReader(Some "1.0.1")
let snapshot = readHistory sessionId
```

`None` 在綁定當下取最大版本；再次呼叫 `PinRetainedHistoryReader` 才重新 pin。V101 註冊保留原 18 個 targets，並增加這 1 個實作層操作；ReActLoop operations／handler 使用 1.0.1，沒有改動的 IAgent、CLI、Wrapper、Native 沿用 1.0.0。M003 的 `defaultArgumentsText` 明確列出版本選擇。

持久化與呼叫 user sink 都由 **ReActLoop handler** 負責。Wrapper 只將收到的 native stream 轉成 `MainWrapperToHuman`，再透過 `ReActLoop.RouteReActDataStream` 送回 handler；它不直接印字或自行呼叫 DB/user sink。

M002 不換行的直接來源是 demo sink 的 `printf "%s"`：它把 delta 串接，只有整回合結束才自行加換行，不是 Windows CRLF 的錯誤。M003 以 `WrapperOutputV101.createSink` 分隔 `[COT]`／`[Response]`，保留原有換行，處理跨 delta 的 CRLF，回合結束留空行。預設 `--output-width 100`，每 100 個 Unicode scalar 做顯示用折行；不是終端機 cell 寬度。設為 0 可關閉折行。這些格式化不會改動 DB／queue 內的原文。

```powershell
dotnet build Fodex.Supervisor/Fodex.Supervisor.fsproj -p:OutDir=F:/fodex/Fodex.Supervisor/bin/M003/
```

開啟 `WrapperIAgentDemo.M003.fsx`，修改 `defaultArgumentsText` 後在 VS FSI 全選執行。使用新的 FSI session 可避免與已載入的 M002 DLL 混用。demo 同樣會實際 Send 初始 prompt，之後可執行：

```fsharp
send "請分析這段程式碼"
showHis () // 原始 ReActDataStream DU，包含內層 ReActData；不是 SQL query
showHis () // 不會清掉 queue，可以重複讀
stop ()
```

`showHis : unit -> unit` 放在 M003 最末端；可在生成途中或回合結束後呼叫。`stop ()` 會終止 ActorSystem，之後不再能讀該 handler 的記憶體；以同一 wrapper session 重建 M003 時會從 SQL 還原。`wrapper.Stop()` 本身不清除 handler 的 queue。
