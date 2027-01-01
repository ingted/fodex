# DevLog

## 2026-12-31：以實際 LINE、服務 ACK 與對話投影分辨接線斷點

`00351.iso` 指定先驗 prod 的 d9System_test2，再處理 test；本輪由 fodex 操作既有 CDP 9222 LINE 與已登入的 PTC `/line`。完整選定畫面與可重做讀取指令見 [驗證紀錄](../artifacts/line-v4/20261231-00351-prod-line/README.md)，機器欄位與圖片 hash 見同目錄 `evidence.json`。

判斷分成四層：客戶端確實送出、後端入站／持久接單、native 產生結果、LINE 與 PTC 顯示回覆。原 Send 工具 exit 0 僅代表提交動作完成；本輪再以 LINE message ID 647388579655319808、NorthPole、2026-12-31T08:16:07.229Z 及綠色泡泡／Read 畫面確認客戶端送出。V4 Service `list` 可回應但 `data=[]`，不能據此建立新 wrapper 或宣稱 native ready。新 marker 尚未形成完整回覆證據，因此歷史圖片與 actor ACK 均不能把新 E2E 案例換成 PASS。

PTC 對話頁最初選 d9System_test、清單為空；改選明確的 d9System_test2 後才看到 NorthPole 歷史。刷新會重設 account，但重新選回後 200 筆已載入資料／最大 ID 8377 仍在，故須區分選擇狀態與資料持久性。四張舊圖的 preview、原圖及關閉已驗；其中兩張是明示的傳輸 fixture，不能擴張成 native 生成截圖驗收。

原圖關閉曾被誤判為 UI 遮罩問題。最小反例顯示 shell 原字串正確、UTF-8 管線對上 FSI stdin codepage 950，中文 selector 被轉壞；僅設定 PowerShell OutputEncoding 沒有修正子程序解碼。改用 ASCII F# Unicode escapes 並先核對碼點後，同一 aria-label、5 秒 action 上限與四張實際圖片均通過，產品未改。維護原則是先驗輸入資料及雙端編碼，再把 locator timeout 歸責於 UI；一般重做應用 UTF-8 腳本檔，避免不明編碼的互動 stdin。

另有 COMM message submit 的 `response-parse / ingress-response-failed / CommitState=indeterminate`。辨識後不重發、不假造 message ID 或繞過正式入口；保留 request ID，將確認送達與待確認回報分開。這與新 LINE 入站缺口是否同根因尚未成立，由 PTC owner 續查。未啟停服務、改 generation、改產品程式或觸碰 test／TA；本輪仍維持 COMM 前景協作，未宣稱全部完成。

後續 checkpoint：00351.iso 在 09:18:56Z 回報同版本／同 PCSL 的 backend reopen；新 ACK 可提交（msg-fsi-c6979c1185f44157aeed95c518bb5594），而原 LINE 訊息之後的 received 仍為 0。這把『新提交可用』與『舊不確定操作是否執行／LINE 是否恢復』分開；沒有重送來換取綠燈，原始根因仍待 PTC owner 查證。

晚到成功的反例：00351.iso 在新的暖機確認（msg-fsi-95af68b5a7d946e9bc9307cc94bfe90e）回報首筆 append 花116秒，SPA最終200晚於GW的indeterminate。故呼叫端逾時／不確定不證明後端未執行，應查原request/receipt，不換ID重送；但這與reopen前17ms的ingress失敗是兩段觀察，不混成同一根因。本方17:27:45只讀原LINE與V4 runtime狀態，仍無received、runtime wrappers=0；持久化映射未因此被判失或重建。

純prepare的反例：用現成wire/serializer接上actor，仍不等於擁有native caller授權。一次未join的remote client得到resource-auth-invalid/not-dispatched；NativeCommand.fs在resolver前查Up member與role，因此不能把這個拒絕投影成真GW的503原因，亦不能據From欄位缺失猜原因。對照原packet與client上下文，再沿真正已授權producer取得code；沒有現成入口就明說缺口。原回覆與source位置已保留在同一驗證紀錄，沒有提交業務。

分層原因收斂：00351.iso用同一已Up/具授權role的client對照，缺少既有ActorArguFCell2StringSerialization時typed-cell逾時、補入後純prepare成功；GW的LineDurableAdmission.actorSystemConfig漏此配置，修正候選正走真TCP回歸及正式publisher。此為協作者回報（msg-fsi-f9803e648478436e9b6e4f3bb327e623），未代簽部署或LINE通過。plain-string健康、typed-cell codec與member/role授權是三個不同門檻；先逐層證明，不能把所有逾時歸成模型慢，也不以建立新primary來掩蓋上游未admit。

## 2026-12-31：用分層時間線取代「模型慢」的總耗時推論

GW補入既有typed-cell codec後，新cold案例已真正進入V4並產生69-byte exact marker，仍因安全reply window過期而沒有LINE交付。Native session公開metadata的task_started→task_complete只有4.678秒；graph HumanInit→MessageCompleted卻是19.217秒，兩者量的是不同階段。V4自己的admission/batch UpdatedAt在09:53:08.636/08.654，PTC Output.CreatedAt是09:53:26.193；不能把外層work時間拿來判V4尾段慢18秒，更不能把53秒全部當模型運算。原native時間、journal After2314/Cause2315及逐byte輸出保存在原case目錄的followup-evidence.json與case2-frozen-output.json。

這改變下一步：先對齊相同Origin、batch/sendRequestId、SID、native turn與不同時鐘，再看真實reply deadline及probe/transport記錄。SQL欄位名稱CommittedAtUtc仍只是statement寫下的值，不是即時觀測到的transaction可見時刻；未取得commit/visibility證據就不指定假sleep。coordinator已撤回缺Wake與V4 worker修改的舊方向，本方沒有改碼或重啟。

只讀也要核機制：native_info的legacy驗證可UPDATE，ConsoleHost connection-string helper可建庫；本輪均避開，改用已核authority的純SELECT。無scope的receive回舊史1.2MB而超出診斷frame，改用實際cursor與空requestId後只回22KB，不靠加frame或timeout換綠。Native metadata篩選另用typed DateTimeOffset cast避免JSON自動DateTime→ToString丟失UTC，保留最初空結果作為診斷誤差而非產品事實。

後續coordinator自行送的warm案例真LINE收發約27秒；fodex在未刷新prod頁面前已看到#8379 received與#8380 accepted的exact echo，並檢視原生截圖。這證明該組prod閉環與UI一致；cold延遲、安全window、左側摘要及刷新帳號選擇觀察仍分開保留，test-folder未在此代簽。重做命令、只讀SQL、限制與選定畫面均放同一case README，沒有把E槽暫存當唯一證據。
## 2026-12-31：test UI可讀與執行路徑隔離分開驗

00351.iso更新test-folder三Host後，本方只用既有9222context讀28880的LINE/Management：帳號資料載入後為兩項，LINE provider form有13個field且可讀；未送平台LINE、Save/Apply或變更prod/V4。既有test1表單卻可見指向已知prod V4 port15979的actor地址及test2 credential ref，因此UI可達不能推出業務執行已隔離。保留這個資料事實交coordinator判斷，不自行修設定或用業務探測掩蓋。原生圖及scope見 [test只讀UI紀錄](../artifacts/line-v4/20261231-00351-test-ui/README.md)；遮罩只用在證據截圖，不更動UI值或宣稱已驗私有prompt內容。

## 2026-12-31：重啟後先分transport、協議與原請求重試

使用者強殺舊V4後，新PID97388仍可join RN、開15979/18825；新actor UID及真DescribeProtocol都回原storage identity，故不能把『沒有重連字樣』或runtime wrapper=[]當作啟動失敗／SID遺失。Host原順序也證明已越過imageReady等待。反例是PTC原head135/136仍NotAdmitted而重試未前進；本方精確Route SELECT尚無V4 admission，協議健康不代替業務恢復。保留原queue/route、console草稿與lazy native設計，不以重啟或新wrapper掩蓋。純讀邊界、原Describe packet與限時Actor client清理已存原prod驗證紀錄，沒有產品碼改動。

## 2027-01-01：接單去重、派工恢復與 route DB 隔離是三個不同契約

00375 的 RN 修復由 00351.iso 負責；V4 支線用隔離 SQL、真 GeneratorActor 和原 Execution 對原假設作反例驗證。刻意丟棄首次 Admit 回應，在 SQL 已接單且實際 fixture native send 一次後終止 ActorSystem，重建 Store/ActorSystem仍回同 Origin；Sending/DispatchStarted 用新 lease epoch 接手時只 receive 原 operation，舊 lease 被 fence。不能用『Admit 被呼叫幾次』替代『batch/native send 發生幾次』。新測試在改產品前已通過，故沒有為修 RN 的誤終局問題改 V4 worker 或加自動 resend。

metadata 是接單前的原始資料 authority，讀取失敗可以早於 SQL 去重；這不是一份合法拒絕或已接單收據。測試分開證明首次失敗的 admission/root/batch=0，以及已接單後重試 metadata 失敗不新增副作用；恢復後沿原 canonical ID 讀回原收據。它不證明 prod 的原始 135 一定是 metadata 失敗，也不代替 RN 對暫時失敗的持久化完成判定。

真正缺口是隔離選庫：V4 的 `--database` 是 provider/native/quotation SQL，LineStore 的 route/settings SQL 另按 catalog credential 的既有規則選 PTCLine。換 actor port、catalog 或 Describe 成功都不能證明 route 讀取到 test DB。現用 Line 0.1.20 已有 `createWithDatabase`，所以 4.0.9 只新增 `--line-route-database` 並讓所有 reader store 共用同一 factory；不升套件、不改 credential/account/settings authority。省略仍維持原預設，兩參數 CLR constructor 保留。真 SQL 加密 route 測試使用新生成 DB/login/key/credential，實際解密與 settings fallback 都指向 explicit DB，unknown route／跨 account 仍拒絕。

完整 V4 67/67、兩檔獨立 FSI 3/3 和 2/2、VSTest discovery 67；scope、指令、權限、正式／隔離參數區分及失敗停止條件見 [00375 隔離紀錄](../artifacts/line-v4/20270101-00375-v4-isolation/README.md)。這是同 process 重建 ActorSystem，加 service Exchange fixture 的 native send 計數，不冒稱跨 process／真 native／LINE E2E。交付沿原 V4 executable 給 PTC owner 做跨 process 整合；本輪只建置 Debug 4.0.9，正式 4.0.8 Release、使用者 console/草稿與正式 DB 均未動。舊三筆忽略決策不由本支線重新送入 V4。

### 同日續交付：library 已更新不代表部署 DB 已 readiness

00351.iso 發布 Line0.1.21 後要求同步 active consumer，V4 續進4.0.10。該版把 operator-ignore 審計表納入 schema readiness；只看 restore/build 成功無法證明部署 DB 具備它。新增測試先在0.1.20的 packaged initializer 得到 archive table不存在的 RED，再於0.1.21驗完整初始化、缺表拒絕及沿原 initializer 修復。全程在生成 DB，沒有讓 reader／V4 startup偷偷跑 migration，也沒有直接修改正式 schema。正式 route DB 必須由 PTC owner 部署，未完成前不切 prod V4。

正式本機 feed 與 restore nupkg hash一致；完整compiled68/68、獨立FSI3/3與3/3、discovery68。新候選與之前4.0.9用同一Debug輸出目錄，必須按本次version/hash辨識，不能把歷史capture當現用binary的證據。命令、限制與原始結果見 [Line0.1.21續交付](../artifacts/line-v4/20270101-00375-line021/README.md)；Release4.0.8仍未變。本項是schema相容性證據，RN端的技術重試／ACK／ignore語意與跨process整合由後續案例另外驗證。

### 同日：Node identity 與 live outbox 觀察不能用較弱 fixture 代替

交給 00351.iso 的單檔整合案例使用真 RN registrar、request-aware SDK、Ingress/Composition/registered G、SQL、原 controller／PCSL，V4 只有可計數 Exchange fixture。單 ActorSystem 混 RN/provider role 會讓 SDK 的 registrar ActorIdentity 保持 local address，過不了與 cluster member address 的比對；改成兩個分離 ActorSystems、同一隔離 cluster 後保留並通過原 gate，沒有放寬 owner 驗證或 timeout。這是同 process 的實 TCP／SDK 測試，不能冒稱部署程序隔離或真 native。

另一反例是 SQL 已 Admitted、consumer ConfirmSent=1/TaskFault=0，而另開 CommHub 的 outbox recovery reader仍 Pending1。它是該 Hub 的 stream snapshot，不是 writer 的 live follower。最小修正先只看原 consumer 自動 ACK，再用原 producer 對同 frozen envelope 的既有 confirmed replay 分支取 AdmissionConfirmed/EventsPersisted0，最後僅一次 fresh reader驗 durable Confirmed。不能靠再發工作喚醒恢復、循環開新 Hub、延 timeout 或改 expected。原 200ms budget過期後仍同 delivery/metadata、prepare1、fixture acceptance1；1/1由本方實跑後交接。00351.iso再重測1/1、High0/Medium0，並在 G repo `a226de33f`提交；正式證據由其維護於 `doc/20261006.REFACTOR/evidence/00373/20270101-line-recovery/`。

### 同日：正常 LINE 驗收先確認語法，區分 protocol／runtime／可見回覆

RN/LineNode切換由 coordinator執行，本方維持原前景 V4 不動，先驗同 UID 的 Describe（原provider/storage/v1/7caps）、Service list與原三 route精確COUNT0。不能把Node native binding或V4 image HTTP provider冒稱ordered endpoint的catalog解析；空runtime清單也不等於歷史消失。

交辦中的 service_list並非目前LINE typed parser的合法控制，未知plain text可能進模型。確認後改用一筆精確 **listagent，不加破壞語法的marker，以新平台ID／時間追蹤。原Source分支為SQL immediate結果，真LINE約4.287秒實收，原生畫面已檢視且composer空白。沒有重送舊三筆、啟新V4或重建legacy root。指令、限制、安全欄位及收發／畫面證據見 [prod只讀與新LINE](../artifacts/line-v4/20270101-00375-prod-readiness/README.md)；PTC projection/carrier等由owner另驗，不以這份畫面代簽。

### 同日：test啟動設定的隔離須追到process外的authority

00351.iso只要求準備test V4、不啟動；完整命令、approval與29個typed option／1個binding的純parse已交付於 [test startup runbook](LineV4.Test.00351.Startup.md)。實際test profile是PulseTradeComm00351Layout109／307xx／RN28999，不能以prodActorSystem名稱或猜測的297xx填入。route DB109B可見，但新provider DB未建，storage identity須由未來新DB初始化後取得，不複製prodGUID或用placeholder冒稱實值。

只分開ports／資料夾仍有漏項：Service.StartOnNode無條件EnsureAgy，固定fodex_cache名稱並在同exe/user作用域檢查URL；異URL會拒絕而不覆寫。未核AGY原生profile機制之前，不以換cwd宣稱全隔離、不把test cache改接prod換綠，也不為填設定私自執行mcp管理。另一條界線是GW ProviderReady的image origin與catalog中既有HTTPS欄位不同：LAN HTTP可準備文字/readiness，但PublishImage仍要求HTTPS，不能把可登記說成圖片交付可用。這些都是現有入口的具體前置，非新增規範／工具；保留缺項交owner協調，不因CLI parse過就啟動。


## 2027-01-01 / 00351 installed RN provider checkpoint

Fodex 4.0.11 source checkpoint, not a deployed release. Explicit encrypted SQL/key plus database are accepted by the CLI; --initialize-database initializes only the selected existing DB and returns its stable ordered-store descriptor without starting native/actors. Installed payload marker requires explicit instance arguments. Non-default cache ports receive distinct MCP aliases; optional client registration failure no longer blocks valid execute work or borrowed-host startup. Invalid model/effort/stale catalog and caller cancellation still fail.

SDK11.0.100 targeting net10/win-x64: V4 tests 71/71 with isolated real SQL; native preflight 10/10; Service on node V102 3/3; previous MCP 5/5. Retained partial-startup recovery test now reserves the actual cache HTTP listener, then releases it and retries the same node, rather than relying on removed mandatory AGY registration. The normal borrowed-host test supplies a failing AGY registrar and proves startup independent of it. No production V4 process was rebuilt or restarted; Release 4.0.8 left intact. RN provider service/shortcut lifecycle and native MSI remain pending in G:/PulseTrade.fs/Libs/PulseTrade.Comm/Installer/README.md. Reproduce via the existing test fsproj and same-name DLL under bin/Debug/net10.0/win-x64; do not substitute source/unit results for live LINE proof.
