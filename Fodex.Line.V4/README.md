# Fodex LINE v4

V4 的本體是 CLI wrapper，本身也提供 CLI 操作。為接入 RN，它另外 expose Akka actor，讓外部系統透過 actor 使用同一套能力，取代 STDIO 入口；Console 與 actor 共用同一 node、Service bridge、WSID、wrapper 與 native session。LINE domain/SQL/worker 仍由獨立的 `PulseTrade.Comm.ResourceNode.Line.Host` 提供。施工與驗收狀態見 [LineV4.Implementation.md](../doc/LineV4.Implementation.md)；正式切換仍須完成其中未結驗收。

## 建置與設定

```powershell
dotnet build Fodex.Line.V4/Fodex.Line.V4.fsproj -c Debug
dotnet test Fodex.Line.V4.Tests/Fodex.Line.V4.Tests.fsproj
dotnet build Fodex.Line.V4/Fodex.Line.V4.fsproj -c Release
```

Evaluator 固定 2.2.2、FCS 固定 43.12.403、v4 的 FSharp.Core 固定 10.1.403；既有 Core／Contract pins 保留。v4 沒有 ImageSharp 或 SkiaSharp 直接套件依賴；4.0.5 的發圖功能沿用 PTC 已固定版本的 JPEG encoder。PTC 原本的收圖／JPEG storage 處理保留。

執行目錄為 `bin/<configuration>/net10.0/win-x64/`。`--help` 可離線顯示全部 Argu options，不建立 node、不讀 LINE 設定或啟動 native。預設值集中在 [LineV4Options.fsx](LineV4Options.fsx) 的 `defaultArgumentsText`。編譯時使用本機既有 `$HOME/.codex/lib/ParseLine.fsx`；執行時沒有 runtime FSI。

4.0.6 起的新建政策與 CLI/service 共用 Console.ParseStartup 4.1.1：main 預設 AGY `gemini-4-hydrogen-high/high`，sub 預設 Codex wrapper/exec `gpt-6.2-sol/high`；Fast=false、memory=true。`--mainagent-type codex` 預設 app-server，明確 `--native-adapter exec` 優先。這些只補未指定項目，不覆蓋已保存的設定或把有效的 `gpt-6.1-sol` 自動換掉。

4.0.7 將同步 wrapper bootstrap 與其首次 quotation SQL resolve 放到專用短命 thread，避免它占住正在等待的 actor/SQL worker；Core console 亦補齊既有 shared-cache MCP 的生命週期，保留沒有 native SID 時的原始錯誤。當前新增的 32 案在 Debug／Release 依各案最後結果全數通過，保留初輪失敗與逾時，不稱一次整套全綠。4.0.7 Release v4 62/62，以及同一 Release Core 的實際 CLI（Codex／AGY 各一輪）、遠端 actor service（各兩輪同 SID）已通過。這些是本機入口證據；RN 仍依使用者要求停止，正式 LINE migration／LINE／PTCS 沒有驗收。完整命令、hash、獨立 FSI 與候選位置見上述 WBS。

先以 `**model list agy`／`**model list codex` 查目前帳戶的 Fresh 目錄。既有 wrapper 用 `**model <SID或Topic> <model> <effort>` 明確修改完整 pair；例如 Hydrogen-medium 必須搭配 medium，不是 high。CLI `/model gemini-4-hydrogen-medium` 或 `/effort medium` 是單欄操作，Core 會解成完整的 medium/medium 並保存，重啟不會被舊 Native_Agy_* alias 蓋回。sub 用同樣的編號命令，由實際 owner 處理。失效設定不默默換模型；目錄暫時不可用亦不視為模型已撤除。執行中 AGY 尚無真正 SID 時先拒絕變更、保留工作。版本與 migration／實際驗收進度見 [WBS](../notes/202612/20261207/00035.agent%20更新.fix與migration.WBS.md)。

4.0.1 啟動第一行顯示版號；`--json` 的版號寫 stderr，維持 stdout 的 event JSONL。RN 使用既有 Akka→NLog backend，`NLog.LineV4.config` 將診斷寫到 `--output-directory/logs/diagnostics.YYYY-MM-DD.log`，沒有 Console target；wrapper IO trace 保留獨立檔案。`/show` 仍只控制 native raw I/O，即時輸出標示 `[native I/O]`，不控制正式答案。一般 LINE 輸入只顯示原文及 `[圖片]`，不印 model envelope；`--json` 保留原有 `input_observed.prompt`。V406 完成訊息將 label 與正文放在同一行，`/labels off` 可隱藏 label。

4.0.2 的 LINE 輸入格式為 `[LINE][發話者] 原文`，群組為 `[LINE][群組][發話者] 原文`；名稱與原文取自該 account／route 的正式 inbound projection，每個 batch item 分別顯示，圖片仍以 `[圖片]` 表示。名稱查詢在背景進行，完成後先印輸入再釋放該 wrapper 的回答；查不到名稱時明示未知，不猜 NorthPole，也不將 metadata 加入 model envelope。

直接雙擊 exe 即使用完整 `defaultArgumentsText`；state／output／bindings 預設為 shared-cli-line 的正式絕對路徑，不需另外帶參數、載入 launch.json 或經過啟動 wrapper。automation argv 只覆寫明確指定的個別選項，其他預設保留。4.0.1 的舊相對預設會在無參數時誤讀 release 自己的目錄，可能形成 `approvedBindings=0`；本版已修正預設 argstring 本身。

CLI 自身資訊使用 `/cliinfo(<Participant>) <種類> on|off`。例如 `/cliinfo(ALL) accepted off` 只關閉接單提示；`/cliinfo(ALL) ALL off` 關閉所有 CLI 資訊，亦接受原本的 `/cliinfo(ALL) off` 簡寫。種類為 `accepted`（Prompt accepted 與 CLI Accepted receipt）、`wrapper`（其他 wrapper StdOut）、`command`（CLI 指令結果）、`status`（focus 狀態）、`ALL`。預設開啟；規則以最後一次符合者為準，ALL／ALL 會重設舊覆寫。Participant 沿用既有 ALL／N／range／list parser；ALL 為整個 CLI，數字選擇只作用於當前 focus 的 wrapper，以事件來源 N 判斷，wrapper 提示是 N=1。設定指令本身的確認、錯誤與未確認操作警示保留。正式回答、LINE 輸入、`/show` raw output、`/labels` metadata 與 JSON typed events 不受此開關影響。

啟動前由部署流程準備 `config/ordered-bindings.json`。檔案只接受正式 readback 的 account、logicalBindingId、bindingRevision；不從收到的 Header 自動學習授權。空清單拒絕全部 binding。不得把 RN 設定 revision 與 protocol bindingRevision 混用。

預設 account 為 `d9System_test2`、Akka port 15979、endpoint 為 `/user/line-fodex-v4-ordered`；持久 provider id 保留 `fodex-line-v3`，StorageIdentity 由既有 SQL authority 讀取。RN catalog 沿既有正式 `line-catalog.json`。相對 data／bindings／output 路徑以 executable 目錄解析；native working directory 由 `--working-directory` 獨立指定。

同 data directory 以 `owner.lock` 排他開啟。占用中的 port 會使啟動失敗並留下原 listener。2026-11-19 已由正式停止流程結案 v3／舊 Fodex，並切換至 v4 的 15979；部署入口與回復見 `G:/PulseTrade.fs/doc/LineFodexV4.Deployment.20261119.md`。不要再啟動已停用的 `LineFodexV3` task 與 v4 搶同一 port。

## 使用 CLI 與 LINE

4.0.3 的互動 editor 在每次讀取 prompt、按鍵編輯與背景輸出重畫後，確保系統游標可見且維持 15% 高度的底線；不只在啟動時設定。沿用原 V405 的輸入、insert／replace、多行與畫面排版，由 `Console.CreateInteractive` 4.0.7 與 `Console.RunFrontend` 1.0.1 接入。一般模式保留原本的 Console.Out，讓既有 editor 正確辨識鍵盤 console；重新導向的輸入輸出不操作實體游標。退出或啟動失敗時恢復原 stdout、游標大小與可見性。

4.0.4 支援 CLI prompt 歷史：↑ 取上一個（較舊）、↓ 取下一個（較新），兩端循環；第一次 ↑ 從最新開始，第一次 ↓ 從最舊開始。取回的是整份已用 `;;` 提交的輸入，包含多行與 CLI 指令，能繼續編輯，仍須在獨立一行輸入 `;;` 才送出；取回本身不會呼叫模型。Enter／Shift+Enter 可新增一行，尚未送出的整份內容會保留在 editor。

歷史保存於 executable 同一層的 `prompt-history.json`（UTF-8 JSON，Version=1、Prompts 為字串陣列），重新啟動會載入；`;;` 分隔符、空白輸入與 EOF／取消時的半成品不記錄。這是整個本機 CLI 的輸入歷史，跨目前選取的 wrappers 共用，不混入 LINE 輸入或模型回覆。檔案以同目錄 temporary＋atomic replace 保存；讀取損毀或寫入失敗會明示錯誤並保留記憶體操作，損毀原檔不覆蓋。此檔為使用者的可變資料，不屬於 immutable publish manifest，也不進 Git；升版或退役舊 release 前須保留並複製至新版 exe 同一層。

一般事件的來源前綴使用 `[account][WSID 前八碼]`，例如 `[d9System_test2][83ef32b4]`。

`/line_context` 列出該 account 的正式 conversation；`/line_context(ID)` 明確選定。啟動時先使用 `--line-conversation ID`，否則恢復有效持久焦點，或採唯一有效名冊；多個 group 時保留未選定。普通 LINE 訊息不搶走 CLI 焦點；成功的 LINE `**setagent` 於提交後通知焦點更新。

每次 CLI submission 由 Focus actor 取得不可變 target snapshot。`**setagent`、`**setdefault`、`**newagent`、`**dropagent`、`**whoami`、`**listagent` 與 `**[Topic 或 SID] prompt` 都限定在該 conversation 的名冊，與 LINE 共用 registry transaction。lifecycle 沿既有 physical root lease／generation；普通 send 與本機 cancel 不等待 LINE 整輪 lease。

普通 CLI 文字與 wrapper 指令走既有 parser／Service journal。CLI 回覆的 Accepted 只代表取得相同 operationId 的 service ACK，完整回答由背景事件顯示。Queued／DispatchStarted／Indeterminate 保留 operationId 並顯示尚未確認，不重送 prompt。`--json` 將事件送 stdout，診斷與 ACK 送 stderr。

LINE 先驗證 account／conversation／fingerprint，再檢查穩定 sender userId。非授權 sender 保存 success＋empty-content＋no-root 的 Ignore，不建立 root、focus、media 或 model work。顯示名稱不作授權依據。

LINE 收圖後，v4 沿既有 RN media authority 讀取已保存 JPEG，提供 local image asset 給同一 wrapper；這條路徑不產生縮圖。既有圖片 capability／original endpoint 保留。`tryPreviewJpeg` 是未來縮圖擴充點，目前只允許不超過 1,000,000 bytes 的既有 JPEG 原樣通過；較大的 preview 請求回 501，且不建立 body stream。`PublishImage` 不會為這種大圖簽發不符合限制的 preview URL。

executable 從明確的 data-directory 推導 `native-images`，在 process 範圍設定既有 service 使用的非機密 `FODEX_LINE_IMAGE_ROOT`；與繼承設定衝突時在 hosting 前失敗，結束時恢復原值。圖片 materialization 持有既有 physical root lease，避免另一個處理程序同時操作相同 route 暫存檔。

LINE 的 [Image message 規格](https://developers.line.biz/en/reference/messaging-api/nojs/#image-message) 要求機器人發送圖片時提供 HTTPS original／preview URL，預覽上限 1 MB。4.0.5 新增的發圖流程先將圖片正規化成符合此限制的 JPEG，再使用既有 media provider；不改上述收圖流程與 `tryPreviewJpeg` 的原始行為。

### 模型回傳圖片（4.0.5）

LINE batch 的 model envelope 會增加 `outputImageDirectory`，值為 `--output-directory/line-images/<WSID>/<batch ID>`。模型實際產生 PNG/JPEG 後，使用一般 Markdown 圖片引用，例如 `![畫面截圖](<完整檔案路徑>)`；v4 將圖片存入既有 `PtcLineMediaV1`，透過既有 Dynamic provider 核發 original／preview HTTPS URL，再組成 LINE `image` message。純文字回答仍沿用原分頁；圖文混合保留順序。Markdown 程式碼區塊中的範例不會發布成圖片。

僅接受本輪目錄內的實體 PNG/JPEG，拒絕外部 URL、跨目錄與 symbolic link／junction。來源上限 10,000,000 bytes／4,000 萬 pixels；沿用 PTC encoder 將最長邊縮至 2048，必要時降低 JPEG quality，使送出的原圖／預覽共用不超過 1,000,000 bytes 的 JPEG。來源檔案不改寫。capability 有效期 30 天，圖片與 capability 都存 SQL；Ready output 一旦提交就保留原 URL／digest，恢復與 `/next` 不會重新生成或重新核發 URL。

圖片不存在或損毀會明示交付失敗，不再呼叫 native 生成。這是**圖片交付能力**，不會替模型執行截圖，也不繞過 native 工具的拒絕。工作超過原 LINE reply window 時，仍依既有 `/next` 取結果，不使用 LINE Push。程式、SQL、FSI、adapter 與真 LINE 驗收分別記於 [圖片交付紀錄](../doc/LineV4.ImageReply.20261127.md)。

## Transcript 與恢復

CLI 原始 submission、實際 service text、operationId、凍結 WSID／generation 與 cause 存於 `LineFodexV4CliTurns`。Core typed projection 從 SQL 恢復 root→Human 的完整公開訊息，排除 delta、raw stdout/stderr、subagent 內部與 COT。完成早於 ACK 也由 service journal 證明關聯；cause=0 不猜配對。較晚回灌的公開回覆依 ancestry 回到原 CLI operation。

舊版因圖片來源目錄不符而留下的 asset_import Indeterminate，只能經 `Service.ReconcileAssetImport` 1.0.0 恢復：驗原 operationId／不可變 payload／非生成操作／原失敗原因，再執行具檔案雜湊驗證的冪等匯入；同一 SQL transaction 保存完成 receipt 與獨立 audit。保留原 owner／epoch／失敗細節，不重設 journal、不換 ID，也不恢復其他種類的 Unknown。

`LineFodexV4CliReplyItems` 保留完整分頁。真正 `/next` 或後續 LINE 回覆在原 B／C transaction 中凍結 bytes、digest 與 claim；一般回答保留空間，超量片段留待後續 carrier。只有 RN Accepted outcome 才標 Delivered；Unknown 保持原 immutable claim。PTC 僅由真正 carrier 投影為官方 outbound，CLI 不假造 inbound。

`/exit` 與其他 editor submission 一樣以 `;;` 提交；EOF 或第一次 Ctrl+C 亦進入有界 cleanup。第二次 Ctrl+C 或逾期只結束本 executable 的 own tree。borrowed service library disposal 不終止 caller node；app 最後才關自己建立的 node。停止不刪 SQL、不換 WSID、不清空 transcript。

真實 native 矩陣的 opt-in 入口是 `Fodex.Line.V4.Tests/LineV4LiveTests.fsx`，沿用 M021 fixture，選該次建置的 v4 closure 與 FodexAgent 4.1.5；未傳 `--execute-live` 不啟模型。預設使用可重用的 FodexM021Automation，避免把矩陣測試寫進正式 LINE DB。automation 以 `dotnet fsi --define:LINE_V4_CLOSURE --exec Fodex.Line.V4.Tests/LineV4LiveTests.fsx -- --execute-live` 執行；也可在 FSI 修改完整 defaultArgumentsText。此項驗 Core main/sub 回灌，CLI／LINE／PTCS 仍以另外的真實收發證據驗收。

回退 v3 前先保存 v4 pending／claimed／Unknown／Delivered 數量與輸出指紋。v3 不認得新 CLI transcript tables，未交付片段須在交付紀錄中列出；不能藉改回 Pending、換 resultRef 或重新發送模型補救。舊 authority、roster、default／selected、SID、argv、output cursor 與 immutable output 均須保留。

## 4.0.8 候選：接回重構後的RN

V4改用exact RN dependencies：Line0.1.20、Dynamic0.1.18、DurableProxy0.2.29。bootstrap預設使用 `http://127.0.0.1:8799/resource-node/bootstrap` 的小型契約；SDK仍對回應設定1MiB的application-level上限，這不是Akka.Remote的封包規範。啟動ActorSystem時採bootstrap回傳的明確system name，與seed一致，不再固定為舊常數；test cluster可以使用不同名稱及port。

`PulseTrade.Comm.ResourceNode.Line.Host`是獨立LINE domain/SQL/worker Node；本exe則是Fodex execution provider Node。LINE業務路徑需要兩者：V4讀取已配置的LINE domain/SQL事件、註冊自己的generation endpoint，並經既有carrier/receipt交付結果。RN Host本身在線不能證明V4正在執行，V4的cluster Up也不能代替LINE實際回覆。

正式起動入口仍是本exe，於 `F:/fodex` 執行 `./Fodex.Line.V4/bin/Release/net10.0/win-x64/Fodex.Line.V4.exe`；它需要目前設定的SQL、本機加密LINE catalog、shared-cache MCP及可用15979 port。CLI各option稀疏覆寫既有defaults；另選RN時可明傳 `--bootstrap-health-url http://127.0.0.1:<RN_HTTP_PORT>/resource-node/bootstrap` 及 `--akkaport <未占用port>`，同時必須提供該環境自己的LINE catalog、data-directory、bindings、database與output-directory，不能只改port就借用正式authority。關閉以 `/exit;;`、EOF或第一次Ctrl+C走有界cleanup，不刪DB/state或改binding revision。

本節為候選設定說明；build/tests、獨立Node啟動與LINE/native實測結果分開補記。既有state路徑名稱含dev，或logicalBindingId保留歷史字樣，都不是目前部署環境/執行版本的判定依據；以實際啟動參數、bootstrap、assembly metadata與已核准binding為準。

4.0.8候選驗證補記：Release build及原V4 suite62/62通過，TRX核executed62／passed62／failed0／skipped0。這是建置與測試層，live provider與LINE/native收發仍待本輪驗證；詳見上述Implementation紀錄及G:/PulseTrade.fs/doc/20261006.REFACTOR/evidence/00351/20261226-sdui-v2/fodex-v408-candidate.json。
