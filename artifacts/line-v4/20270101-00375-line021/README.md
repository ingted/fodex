# 00375 續交付：V4 4.0.10 / Line 0.1.21

2027-01-01，依 00351.iso 的 COMM `msg-fsi-327ecb48d90d48bb9c94f825e8d65d97` 同步 active consumer。上一個 [4.0.9 / Line 0.1.20 基準](../20270101-00375-v4-isolation/README.md) 固定在 commit `96e984d`；同一 Debug 輸出目錄現在為 **4.0.10**，辨識候選請核本次 `evidence.json` 的 version/hash，不沿用前次 binary hash。

## 變更與 schema 邊界

- `Fodex.Line.V4.fsproj`：application version 4.0.9 → 4.0.10；唯一 package 變更為 Line exact ref `[0.1.20]` → `[0.1.21]`。Tests 由既有 ProjectReference 沿用，沒有升其他 FAkka/PTC/SDK/FCS 套件。
- `LineV4RouteDatabaseTests.fsx`：新增一項，實際呼叫套件 `LineSchema.initialize` 在本次生成 DB 建立 packaged schema，確認 `PtcLineOperatorIgnoredWorkV1` 存在。正式 readiness 能通過；只在該隔離 DB 移除 archive 表後必須拒絕，重新走原 initializer 後通過。
- 沒有在 V4 加自動 DDL。`--line-route-database` 接線與舊 constructor、metadata/派工去重語意維持上一候選。正式 route DB 尚需 PTC owner 沿原流程遷移；本次不部署／重啟 prod V4、不改正式 DB、不發 LINE。

新 schema 測試先在 0.1.20 取得 RED：1 executed / 1 failed，archive table expected=1 / actual=0。未改 expected。`dotnet restore` 後核對 global NuGet cache 的 0.1.21 nupkg 與 00351.iso 正式本機 feed 完全同 SHA256：`304f5af587f41372f08480d396b585e3b5eac6ff79f215239d479f3918ae4126`。舊四個 packaged SQL resource 已檢查沒有 USE / CREATE DATABASE / DROP DATABASE；實際執行只指定本次生成應用 DB。

## 結果與重做

完整 compiled V4：**68 executed / 68 passed / 0 ignored / 0 failed / 0 errored**。獨立 FSI：restart **3/3**，route/schema **3/3**。VSTest discovery **68**，含新案例；discovery 不代替執行。

在 `F:/fodex`，用既有專案與 runner：

```powershell
dotnet restore Fodex.Line.V4.Tests/Fodex.Line.V4.Tests.fsproj -v:quiet
dotnet build Fodex.Line.V4.Tests/Fodex.Line.V4.Tests.fsproj -c Debug --no-restore -m:1 -p:BuildInParallel=false -v:quiet -clp:ErrorsOnly
dotnet Fodex.Line.V4.Tests/bin/Debug/net10.0/win-x64/Fodex.Line.V4.Tests.dll --summary
dotnet fsi --parallelcompilation- --exec Fodex.Line.V4.Tests/LineV4RestartTests.fsx
dotnet fsi --parallelcompilation- --exec Fodex.Line.V4.Tests/LineV4RouteDatabaseTests.fsx
dotnet test Fodex.Line.V4.Tests/Fodex.Line.V4.Tests.fsproj -c Debug --no-build --no-restore --list-tests -v:quiet
```

只測新 schema 邊界可用 compiled test exe 的 `--filter-test-case 'packaged schema' --summary`。資源、權限、cleanup 與跨 process 產品入口配置方法沿上一份 README；測試只建立／清除本次生成的 DB/login/檔案，沒有讀正式 catalog。候選為原 `Fodex.Line.V4/bin/Debug/net10.0/win-x64/Fodex.Line.V4.exe`；正式 Release binary 仍 4.0.8 且 SHA256 不變。

SDK 11.0.100、target net10.0/win-x64，一般優先權、logical CPU mask=1。沿正式 restore/build 流程，沒有新 NuGet.config、手動發布或替代 runner。既有 NU1903、FSI FS0075/TestSupport 提示保留。重啟證據仍是同 process 重建 ActorSystem、真 SQL 及可計數 native Exchange fixture；不宣稱已跑真 native／跨 process／LINE E2E。

本目錄保留 restore、build、RED、完整 compiled suite、兩檔 FSI、discovery 的原始 captures；`evidence.json` 程式擷取 ANSI-stripped count，但 capture bytes 不改。後續 RN/Node 完整整合另立證據，不以這份 schema 相容性測試代簽。
