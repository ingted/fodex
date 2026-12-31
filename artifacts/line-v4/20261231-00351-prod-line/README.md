# 00351.iso：prod LINE 與對話頁驗證（2026-12-31）

本次由 `fodex` 支援 `00351.iso`，只驗 prod；test、TA、服務重啟及 generation 變更不在本次操作內。**新 LINE 收發閉環尚未通過**。本目錄保存已成立的分層證據，不能以歷史圖片或 supervisor 回應代替新訊息抵達 native 與回覆 LINE。

## 本次唯一正常訊息

- 收件好友：`d9System_test2`，LINE 客戶端顯示發話者 `NorthPole`。
- 內容：`接線驗證，請只回覆：FDX00351_PROD_LINE_20261231_161540_92dd8a24`。
- LINE message ID：`647388579655319808`；客戶端時間 `2026-12-31T08:16:07.229Z`。
- 只提交一次。`line-sent.png` 實際顯示綠色送出泡泡、Read 與 4:16 PM；因此送出證據不只來自工具 exit 0。
- 本輪讀回只見這筆 sent，未觀察到 received。`00351.iso` 當時回報 SQL 尚無此次新 route；這是協作者的時點觀察，不是本文件自行驗過所有後端。

## 分層結果

| 層次 | 結果與限制 |
|---|---|
| V4 程序 | 本輪觀察 PID 90292、FileVersion 4.0.8.0；歷史 PID 只作此時點證據，不作後續停止指令。 |
| V4 actor | 既有 ServiceProtocol V101 的 `list` 回 `ok=true`、`kind=wrappers`、`data=[]`；request ID `80b6938250e649f2ac6f8b71be9678d1`。沒有 create、attach 或額外 send；診斷 client ActorSystem 已終止。這不證明 native ready。 |
| PTC 對話頁 | 同一個 CDP 9222 Chrome，由人類完成登入後驗 `https://my-ai.co.in:81/line`；畫面版本 PTC.SPA 0.3.20、已連線。 |
| 歷史資料 | 選 `d9System_test2` → `NorthPole`，刷新前後各有 200 個已載入訊息 ID，最大為 8377；本次 marker 未出現。 |
| 刷新選擇 | 刷新立即把帳號篩選重設為 `d9System_test`；重新選回 test2/NorthPole 後歷史仍在。這是選擇狀態改變，不能宣稱資料遺失。 |
| 圖片 | 8307、8309、8362、8369 的預覽及原圖視窗均實際解碼顯示；原圖 URL 的路徑種類為 `/original`，其餘三張也核對與 preview source 不同。四次關閉均完成 hidden postcondition。 |
| 新訊息 E2E | 未完成：尚無新 marker 在 PTC 對話頁、V4 turn 或 LINE 回覆的成立證據。 |
| COMM 回報 | 出現 `FabricSubmitFailed`，request `gw-durable-ce3914d4c3e64ad69899c286f933cb6b`，stage `response-parse`、reason `ingress-response-failed`、commit `indeterminate`。辨識此狀態後停止重發，不能標為已送達。 |

圖片自然尺寸依序為 1600×837、1281×745、640×320、640×320。8362/8369 是歷史傳輸 fixture，畫面明寫 `NOT A DESKTOP SCREENSHOT`，不能作為本次 native 真實截圖生成證據。各檔案 hash 與觀察欄位見 `evidence.json`。

## 人類可重做的讀取與判讀

位置：本機 Windows，沿用已登入 LINE 的 CDP 9222 Chrome；不要另起 Chrome 或切換 profile。以下是 automation 用法，Visual Studio FSI 使用者可改原腳本 `defaultArgumentsText`。

```powershell
dotnet fsi G:\PulseTrade.fs\misc\Read-Chrome-Line.fsx -- --port 9222 --sendTo "d9System_test2" --limit 10 --after 647388579655319808 --direction received --max-chars 1200 --json true
```

這只查目前已載入的 LINE 訊息；空陣列不能單獨證明所有後端都沒有資料。若只是好友資料頁，先確認唯一的 test2 好友，再按綠色 Chat 進入對話；保留任何未送草稿。原共用導航在本次首次聯絡情境停在資料頁，這項工具行為沒有在本輪改碼修復。

瀏覽器驗證：登入 `/line`，以 account option 的 value `d9System_test2` 選定帳號，再點 NorthPole。標籤實際使用全形括號 `（enabled）`，自動化不應假設 ASCII 括號。刷新後先核對帳號，再判讀訊息是否消失。點圖片應開原圖視窗，確認可讀、自然尺寸及關閉可用。不要重送上述歷史 marker；新一輪發送需先與 coordinator 對齊。

## 本輪診斷誤差的原因與修正

第一次原圖關閉探查失敗，原因是 PowerShell → `dotnet fsi` stdin 編碼不一致：PowerShell 原字串碼點正確，管線為 UTF-8/65001，但子 FSI 的 `Console.InputEncoding.CodePage` 是 950。中文定位文字變成其他碼點，關閉鈕未匹配，後續點圖才被殘留遮罩攔截。只改 PowerShell `$OutputEncoding` 仍不足。

本輪以 ASCII F# 原始碼中的 `"\u95dc\u9589\u5716\u7247"` 建立同一個「關閉圖片」字串，先驗碼點 `[38364;38281;22294;29255]`，再驗關閉與其他三張原圖。沒有改產品、expected、圖片資料或延長 5 秒 action/hidden 上限。這份結果撤回「可能是產品關閉失效」的推論；失敗 raw 仍保留於當時 E 槽診斷資料。

後續可重做腳本應保存為明確 UTF-8 檔後交給 `dotnet fsi --exec`，或同時核實管線兩端編碼；不要只看 shell 端設定。E 槽原始診斷可清空，重要結論與選定畫面已保存在本目錄。

## Backend reopen 後的只讀 checkpoint

00351.iso 於 2026-12-31T09:18:56.9757994Z 通知原版本 SPA／原 PCSL 已完成 backend reopen。fodex 的新狀態 ACK 獲 status=ok、messageId=msg-fsi-c6979c1185f44157aeed95c518bb5594。其後只讀原 LINE message ID 之後的 received，仍為 0；沒有追加 LINE 輸入或重發舊 indeterminate。此為新 COMM 提交恢復的證據，不能推論 LINE 閉環或最早故障根因已修復。時間與欄位追加在 evidence.json 的 afterBackendReopen。

## 暖機確認與兩種 indeterminate 時序

00351.iso 的訊息 msg-fsi-95af68b5a7d946e9bc9307cc94bfe90e 回報：同址 reopen 後，首筆新 append 花 116 秒，SPA 最終在 17:18:57 回 200，GW 已先回 indeterminate。這是協作者的後端觀察，並非本輪自行量測；不能拿它改寫 reopen 前 ce3914 只花約 17ms 的 ingress-response-failed。兩個階段都保留。

fodex 於 17:27:45+08:00 再做唯讀確認：原 LINE message 之後 received 仍為 0；V4 PID90292 未變，新的 list request56cc3d52253a42fd89a67f1198e4575a 仍 ok=true/data=[]。回報已以新的 COMM message msg-fsi-83bfb13435da49ac94088e07b6959def 成功提交。空 runtime 清單不等於持久映射遺失，沒有為取得 ready 而 create/attach。

## 純 prepare 的 caller 授權邊界

依 00351.iso 的交辦（msg-fsi-f65f43eba02e48bf825ced9f7461b26b），沿現場 prod LineNode executables 的既有 ResourceNativeCommand codec 與 ActorArguFCell2StringSerialization 呼叫 19779/user/rn-operation-prepare。operation=line.webhook.admit、payload={}，request/correlation=7448fc20b448484893523d9c1ceec515。只有一個短命 remote 診斷 ActorSystem，沒有 join cluster、admit、native turn 或 LINE send。

回覆原文另存 pure-prepare-denied.reply.json（SHA256 ED732C04E08463A9317FFC7F4EDE107BE0EDA2DAC9F08A9734B10EC2D3D66996）：resource-auth-invalid / not-dispatched，現成 parser 驗回原 operation/request/correlation。此碼只證明這個診斷 caller 被拒，**不是原 GW HTTP503 的根因證明**。

對照 G:/PulseTrade.fs/Libs/PulseTrade.Comm/src/PulseTrade.Comm.ResourceNode.Host/NativeCommand.fs:38-43、70-71，native actor 先查 sender.Address 是否為 cluster Up member，且具 ProviderRole，或 prepareOnly/line.webhook.admit 的 ptc-gw-line-producer；之後才走 Program.fs:1498 起的 authorize/ResolveResourceOperationV2。診斷 client 未加入，不能因 COMM participant 已online就視為取得此權限，也不能把 FromParticipantId=None 當成已證實的原因。source gate 說明解讀邊界，不代替核對現場 GW/RN binary。

目前 V4 Service 的既有對外 list 入口能查狀態，但沒有找到可在既有已授權 member 中執行這個 prepare 的入口；已回報 coordinator 沿真 GW producer 的現成入口取得下一層code。沒有為凑結果另建平台或變更member拓撲。prod client材料為Line.Host0.1.5／DP0.2.29／Core0.1.7；沒有拿test instance或改套件。

## GW typed-cell 修正候選（coordinator 回報，尚待部署）

00351.iso 的 msg-fsi-f9803e648478436e9b6e4f3bb327e623 提供受控對照：同一個已Up、具ptc-gw-line-producer角色的client，缺少ActorArguFCell2StringSerialization時typed request timeout；補入同RN的既有serializer後得到status=ok/isBindingOnly=true。它已在GW LineDurableAdmission.actorSystemConfig補入既有config，正在驗真TCP回歸及原publisher發布；本節不把尚未完成的發布或新LINE閉環標通過。fodex停止額外client/primary操作，等明確的新正常marker時點。

這修正了診斷順序：plain-string Service list可達，只證明內建string路徑；fCell2<string>交換需兩端專用codec/identifier57302，caller Up/role又是另一個獨立gate。不能因為同port可連線就略過型別互通，也不能為了讓list非空去建立wrapper。

## 後續 cold/warm 證據：不要把不同案例換綠

本節新增 `followup-evidence.json`、69-byte原文 `case2-frozen-output.json`、`case2-line.png` 與 `warm-ui.png`。舊的首個失敗案例及所有不確定操作仍保留。

### GW修補後的 cold case

新marker為 FDX00351_PROD_FIX_20261231_175212_a058f138，只由fodex發一次；LINE message 647398283748574104，平台時間09:52:31.483Z。GW已入站、route=da959ed2a0d948ddafb8e178f66efe9d，origin=de7c0f70316e445184924f6c4e1fdb67。V4為同一PID90292/4.0.8，沒有改程式或重啟。

| 時點（2026-12-31 UTC） | 層次／證據 |
|---|---|
| 09:52:32.7746562 | PTC received，coordinator查原route |
| 09:52:33.700 / 36.700 | V4 batch FirstAt / DueAt，保留3秒合批 |
| 09:52:33.7777393 | V4 admission CreatedAt |
| 09:52:48.9247217 | graph HumanInit stream2315記錄時間 |
| 09:53:03.233 | 既有Codex session task_started |
| 09:53:04.448 | turn_context：gpt-6.1-sol / high |
| 09:53:07.911 | task_complete，exact marker，task跨度4.678秒 |
| 09:53:08.1413488 / 08.1884536 | graph MessageCompleted / 最後AgentEnd記錄時間 |
| 09:53:08.5663587 | Service journal UpdatedAt，Completed / After2314 / Cause2315 |
| 09:53:08.6358510 | V4 admission UpdatedAt，Terminal / DispatchStarted，epoch4/attempts0 |
| 09:53:08.6541479 | V4 batch UpdatedAt，Completed / epoch1 / generation1 |
| 09:53:26.1927487 | PTC Output.CreatedAt，coordinator查原資料 |
| 09:53:26.3650888 | carrier NeverAttempted / line-reply-window-expired；結果AvailableForNext |

batch/sendRequestId=6e7dec0a878d4eda9ebde73d7ff125ce，wrapper=83ef32b4-52de-4dad-b407-ff552c6b5c85；原accepted cursor是2314，先前也以資料導出的2311成功做限定範圍公開讀取（completed=true/cursor2359/21 events/22,638 bytes）。不再用after0搬整段歷史，也沒有增加frame上限。

凍結輸出逐byte讀回是 `[{"text":"FDX00351_PROD_FIX_20261231_175212_a058f138","type":"text"}]`，69 bytes；native與V4結果成功，LINE交付沒有通過。原137秒checkpoint未收到reply，不能冒稱精確在第60秒採樣。新入站已在PTC對話頁顯示為#8378；早先畫面max8377不能推成沒入DB。

時間解讀必須按層：HumanInit到MessageCompleted的19.217秒不是純模型時間，native task只有4.678秒；PTC的Work/Output時間也不能代替V4自己的admission/batch時間。V4批次記錄到PTC Output約17.539秒仍需原trace細分。SQL UpdatedAt與名為CommittedAtUtc的欄位都是儲存的statement時間，不是當時即時量到的transaction可見時刻；不要據此憑空判某個sleep或commit阻塞。coordinator已確認PTC Output到carrier檢查只約0.172秒，先前「Ready後delivery睡30秒」假設撤回。

本輪只做SELECT。`native_info`的legacy分支會呼叫VerifyLegacyProvider並可能UPDATE AgentType，因此沒有用它冒充只讀status。ConsoleHost的connection-string helper也有建庫路徑，未呼叫；已確認V4無argv覆寫，從執行中binary的defaults得到localhost/FodexM018，再用Windows驗證直接SELECT指定SID、Origin與時間窗。

### coordinator的 warm case與本方UI驗證

00351.iso自行發一個新的正常marker ISO00351_PROD_WARM_20261231_183300，不是重送舊prompt。route=8c9c511155c247c79439f6710d1fdc9e，origin=439f3c5f4ab44e56b4b72b1de659bcf4。它確認Received10:30:51.8757776Z、V4 C10:31:14.4715163Z、PTC Output10:31:18.5371366Z及carrier Accepted/line-200；原LINE讀取見message647402188511380077於10:31:18.895Z收到exact marker。約27秒的起點是RN received，不能從marker字樣183300推時鐘。

fodex只補驗同一9222的prod PTC /line：未刷新前就出現完整一組新卡片，#8379/in/received（NorthPole 10:30:50.8866667Z）與#8380/out/accepted（test2 10:31:18.7419255Z），out文字exact marker。原生畫面 `warm-ui.png` 已人工視覺核對，兩卡可讀、無遮罩。右側訊息有更新；左側NorthPole摘要當時仍是前一個FDX文字，保留為獨立UI觀察，不推成資料遺失。

這組確認prod真收發及對應UI；不追溯宣稱cold首輪通過、不代表test-folder或人類最後簽收。依coordinator最新指示，先前V4 worker的修改方向已撤回；V4沒有任何程式、generation、TTL或process變更。

### 可重做的最小只讀查詢

先核對當前程序的實際argv/defaults與DB authority；下列是本次localhost/FodexM018、Windows驗證、指定歷史Origin的只讀示例，不是建庫或修復指令。可在SSMS或既有SQLCMD執行：

```sql
SELECT Kind,State,WorkStage,CreatedAt,UpdatedAt,Epoch,Attempts,
       JSON_VALUE(IntentJson,'$.batchId') AS BatchId
FROM dbo.LineFodexV3OrderedAdmissions
WHERE Origin='de7c0f70-316e-4451-8492-4f6c4e1fdb67';

SELECT WrapperId,Generation,FirstAtUtc,DueAtUtc,State,SendRequestId,UpdatedAtUtc
FROM dbo.LineFodexV3Batches
WHERE BatchId='6e7dec0a-878d-4eda-9ebd-e73d7ff125ce';
```

Native時間只取該SID既有session尾端的event_msg task_started/task_complete與turn_context metadata，不輸出reasoning或response_item。PowerShell ConvertFrom-Json可能已把ISO字串轉成DateTime；應用 `[DateTimeOffset]$row.timestamp` 保留其UTC Kind，不要再Parse隱式ToString後丟掉時區。session_meta的CLI版本是歷史建立值，不能當目前binary版本。查不到或權限不足就保留未知，不呼叫初始化、VerifyLegacy或修改schema來湊結果。
## 使用者強制結束再啟動V4後的只讀分界

00351.iso回報使用者終止原V4，再無argv啟同一exe。本方沒有重啟、create/attach、Save/Apply、Admit或LINE，也沒有碰使用者console輸入。`restart-checkpoint.json` 保存此時點PID97388、22:17:14啟動與端點證據；歷史PID不能當往後的停止命令。

V4的新15979/18825均屬97388；NLog已見RN19779 Welcome。Actor Identify回新ordered endpoint UID471391672，Service list也ok/data=[]。再沿現成codec對同一ordered actor做Configuration test2、原logicalBindingId/rev1的DescribeProtocol，確實回Protocol、原provider/storage identity、v1與7項capability；原回覆另存，不只是TCP或Identify成功。

由既有Host順序，ordered actor在await image ProviderReady之後建立，所以此時已越過imageReady等待。這版是V4加入RN、提供固定actor，再由LineNode依binding呼叫；沒有另一個專用V4主動撥LineNode socket的步驟。runtime wrapper空清單也符合首次輸入前lazy設計，不能推出持久SID遺失。

業務仍另查：coordinator看到原head135/136停在NotAdmitted的retry/pending；本方只SELECT FodexM018精確兩Route，未見已提交V4 admission。這不授權繞過原queue/去重協議重送。協議可達不等於原請求已恢復，PTC owner繼續查AdmissionDispatch/DeliveryDeferred，Fodex source沒有根據而未修改。