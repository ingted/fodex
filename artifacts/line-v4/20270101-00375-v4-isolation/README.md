# 00375：V4 接單重啟與 route DB 隔離候選

日期：2027-01-01，執行機器：本機 Windows / SQL Server localhost。

候選 V4 **4.0.9**。完整 V4 Expecto **67 executed / 67 passed / 0 ignored / 0 failed / 0 errored**；新增兩個 `.fsx` 獨立 FSI 分別 **3/3、2/2**。VSTest discovery **67**，包含新增五項，沿現有 Test Explorer adapter，沒有新測試專案。

## 改了什麼、為何只改這裡

`Fodex.Line.V4/LineV4Options.fsx` 新增 `--line-route-database`。`LineV4Host.fsx` 將 optional DB 傳給 `LineV4Platform.RouteEventReader`，後者所有 account store 共用現有 `LineStore.createWithDatabase` factory。原先只傳不同 catalog，仍可能按 LineStore 的既有規則選到 PTCLine；只換 provider 的 `--database` 也不能解決 route 選庫。

省略新參數時仍傳 `None`，保留 PTCLine 預設及 `PTCLineTest_<32hex>` 的既有例外。原兩參數 constructor 及 CLR signature 保留，新增三參數 constructor 吃 `string option`；不替換 account、credential reference、金鑰或 settings authority。Line 套件仍精確 **0.1.20**，它已有所需 API，沒有重造選庫／解密工具或改 PTC source。

`--database` 是 Fodex provider/native graph/quotation 的 SQL；`--line-route-database` 是 LINE route/settings/conversation/media 的 SQL。兩者必須分清，且不能單憑 actor/Describe 可達宣稱 test 已隔離。

未改 OrderedActor、Admission、Store、Execution、worker 的產品語意。新增測試證明原去重與 DispatchStarted 恢復規則在下列邊界已成立，沒有為了 00375 改成自動重送。

## 已實測與限制

| 測試 | 實際通過的斷言 |
|---|---|
| 新 route option | 原 4.0.8 Argu 拒絕新 flag，取得 RED；4.0.9 接受且保留獨立 provider database 值 |
| 回應丟失／actor 重建 | 真 GeneratorActor 收原 fCell Admit，刻意不交付第一次 reply；SQL 已提交、Execution 實際呼叫 fixture native send 一次後終止舊 ActorSystem。新 Store/ActorSystem 讀同 SQL，同 canonical request 三次均回原 Origin |
| metadata 失敗／恢復 | 已有接單時 metadata 失敗回 exception，不偽造收據；首次接單前失敗的 admission/root/batch 都為 0。原身分可重試 |
| 派工恢復與 fence | 同一 SQL 保留 Sending / DispatchStarted；新 lease epoch 接手後只 receive 原 operation，不 rematerialize/send；舊 lease 被拒絕。最後 admission=1、batch=1、實際 fixture native send=1 |
| canonical conflict | 已有 route 改 sequence 被 Conflict 拒絕，原收據及副作用不變 |
| 真 SQL route | 本次生成 SQL DB/login、測試金鑰／加密 credential，實際 encrypt/insert/read/decrypt 原 route；settings 無該帳號時 fallback 仍沿同 explicit DB，MediaConnectionString 回相同 DB；unknown route／跨 account 仍拒絕 |

這是 **真 SQL + 真 production actor/Execution + 可計數 Exchange fixture**，不是模型生成、OS native process、跨 process transport 或真 LINE E2E 驗收。重啟案例在同一 test process 內完整終止並重建 ActorSystem，SQL 是跨實例 authority。conversation/image 其餘讀路徑的同 factory 接線經 source review；沒有在本輪宣稱其 LINE 圖片 E2E。

正式 PID97388 console、草稿、V4 4.0.8 Release、PTC 服務、正式 DB 與 LINE 均未異動；沒有另起 prod wrapper。prod 135/136/137 的處置由 00351.iso 負責，不補送到 V4。

## 可重做的既有驗證入口

在 `F:/fodex`，使用本機 .NET SDK、SQL localhost Windows 驗證（須有建立／刪除本次隔離 DB/login 的權限）。fixture 僅建立 `FodexTestsV300_<guid>`／既有 quotation fixture DB；SQL DB、專用 login 與測試 credential 檔在 finally 清理。正式 catalog/credentials 不會被讀取。重做會建立新的隔離資源，不指定既有正式 DB。

```powershell
dotnet build Fodex.Line.V4.Tests/Fodex.Line.V4.Tests.fsproj -c Debug --no-restore -m:1 -p:BuildInParallel=false -v:quiet -clp:ErrorsOnly
dotnet Fodex.Line.V4.Tests/bin/Debug/net10.0/win-x64/Fodex.Line.V4.Tests.dll --summary
dotnet test Fodex.Line.V4.Tests/Fodex.Line.V4.Tests.fsproj -c Debug --no-build --no-restore --list-tests -v:quiet
dotnet fsi --parallelcompilation- --exec Fodex.Line.V4.Tests/LineV4RestartTests.fsx
dotnet fsi --parallelcompilation- --exec Fodex.Line.V4.Tests/LineV4RouteDatabaseTests.fsx
```

只跑特定 suite 可在 test executable 後使用既有 Expecto `--filter-test-list 'restart boundary'` 或 `'route database'`。兩個 FSI 檔也把 framework argv 交給 Expecto；無參數即執行完整該檔案例。`--parallelcompilation-` 是本機既有 FSI 編譯等待問題的測試用選項，本輪會印 FS0075；沒有把它加入產品 CLI。另有既有 TestSupport FS3886 提示；未改 assertion 或其行為。

本輪實際 SDK **11.0.100**、target **net10.0/win-x64**；建置/測試宿主與編譯子程序使用一般優先權、logical CPU mask=1。原相依有 NU1903 等 warning，沒有順手升包。

## 交給跨 process 整合的產品入口

本機候選：`F:/fodex/Fodex.Line.V4/bin/Debug/net10.0/win-x64/Fodex.Line.V4.exe`。正式 Release 路徑仍是 4.0.8，不覆蓋／替換。binary/source hashes、版本與父 commit 見 `evidence.json`；候選在提交前建置，ProductVersion 的 suffix 是父 commit，不冒稱為最後提交的 binary。

沿原 executable 啟隔離 V4，不增加第二套 runner。下列變數須由整合 owner 按同一 test LINE Node 的正式隔離設定填齊，**不是可直接以空參數執行的預設**：

```powershell
& F:/fodex/Fodex.Line.V4/bin/Debug/net10.0/win-x64/Fodex.Line.V4.exe `
  --line-account $testAccount --cluster-host 127.0.0.1 --akkaport $testV4Port `
  --bootstrap-health-url $testRnBootstrapUrl --cache-url $testCacheUrl `
  --line-catalog $testCatalog --line-route-database PTC_00351_Rn109B `
  --sql-server localhost --database $testProviderDb `
  --bindings $testBindings --data-directory $testState --output-directory $testOutput `
  --allowed-line-reply-user-id $testAllowedUser `
  --working-directory $testWorkingDirectory --mainagent-type codex --native-adapter exec `
  --subagent-type codex --subagent-mode wrapper --shutdown-seconds 30
```

前提：test catalog 的核准 SQL login 具有該 route DB 的既有權限，DB/schema 已由 PTC 正式流程 provision；V4 的新選項不建立／複製 route DB，也不改 login。bindings、資料根、cache／Akka port 和 provider DB 必須獨立，bootstrap 要到 test RN；不能沿 prod 的 15979、18825、FodexM018、bindings/state 或正式 route DB。核對實際設定後才啟動。若權限／route／binding 不符先停，不改向 prod 換綠。

跨 process 驗收須由 PTC owner 沿既有 controller 重放同 logical ID，分別測 provider 回應遺失與 RN/Node/V4 重啟；對齊原 route/Origin/batch/native send count。不能用重送舊 LINE、換 ID、清 producer Confirmed 或單純 Describe 當作通過。

## 證據

- `red.stdout`：舊 parser 的 RED，另外兩個新 SQL/actor 案已過。
- `build.stdout`：最後 Debug build 成功。
- `green.stdout`：67/67，含刻意注入的兩個 metadata exception；它們是預期測試路徑，總結果為 0 errored。
- `restart-fsi.stdout` / `.stderr`：實際該 FSI 3/3。stdout 前五行是先前 compiled suite 摘要查詢，不計入 FSI executed count。
- `route-fsi.stdout` / `.stderr`：實際該 FSI 2/2。
- `discovery.stdout`：VSTest 發現 67，含五個新案例；discovery 不當成執行通過。
- `evidence.json`：程式核對的 count、檔案 hash、候選與正式 Release binary metadata。
