# 00375：既有 V4 readiness 與單筆 deterministic LINE 閉環

2027-01-01。由 00351.iso 指派；prod RN／LineNode 更新、schema／舊工作處置由 coordinator 執行，本方只讀既有 V4，並在其明確開放後送一次新控制訊息。

## 本方實測

- 只讀核原 V4 PID97388 的 executable path；未操作 console、未停止／重啟／替換該程序。
- UTC `2026-12-31T18:02:18.9954815Z`：固定 15979 ordered actor 的 UID **471391672**，DescribeProtocol 回原 provider `fodex-line-v3`、storage `fodex-line-v3:fdd758ab14de43fa934de7d792c4eeda`、version 1 與 7 capabilities。這些 v3 字串是沿用身分，不是啟動 V3。
- 同時 Service v1 `list` request/reply identity 驗證通過，`ok=true`、data 是 Array、runtime wrappers=0。這是 lazy runtime 清單，不等於持久 SID／歷史遺失，也不需要建立 wrapper 來換取非空。
- FodexM018 / d9System_test2 / 原三個 exact route 的 parameterized COUNT 各為 **0**。沒有 Admit、重送舊工作、讀 prompt 或做 schema 操作。三 route 由 coordinator 明確提供，未猜序號範圍。
- 既有 Chrome CDP9222、唯一既有 LINE page、精確 receiver **d9System_test2**：原 Send 腳本重查 draft 為空及 header 唯一後，只提交 **`**listagent`** 一次。沒有加 marker／參數、沒有重試 Enter、沒有新開 Chrome。
- LINE 新 sent ID **647448512484606178**，UTC **18:11:29.981Z**；新 received ID **647448519682031804**，UTC **18:11:34.268Z**。兩個平台時間差 **4.287 秒**；這不是包含 FSI 載入的 shell 總時間。
- 實收四個現有 SQL topic：兩個舊 `MigrationAmbiguous`、兩個 `Ready`；未自動遷移或重建它們。原生 chat screenshot 已實際檢視：header 正確、綠色 exact query/Read、灰色完整回覆、composer 空白。不是僅靠 DOM/HTTP200 推論可見。

安全結構化資料、收發 ID／時間、hash 與 actions 見 `evidence.json`。`readiness-before.json`／`original-admissions-before.json` 是發新 LINE 之前的只讀快照，不能當成發送後的時點。

## 契約與本次修正的認知

`service_list` 是交辦時的功能描述，並不是目前 V4 LINE parser 支援的指令。查 `LineV4Commands.fsx` 的 typed Argument/Command/parse 後，沒有把未知 plain text 送進模型；coordinator 改為精確合法的 `**listagent`，並以新 LINE ID／時間追蹤，而不是破壞語法加測試 marker。

`LineV4Registry.fsx` 的 Listagent 分支直接從既有 roots 形成回覆；`LineV4OrderedAdmission.fsx` 將其保存為 immediate 結果。`LineV4OrderedControls.fsx` 亦有 SQL ListRoots 分支；不是 native Create/Send。這是 deterministic control 的來源依據，不是量測模型生成速度。

V4 ordered endpoint 來自既有 LINE binding 的固定 ActorAddress；RN 的 `line.response.admit.v1` 則是獨立 LineNode 的 native operation。兩者不能混成同一 catalog lookup。V4 Host 動態註冊的 `fodex.line-v3-image` 是 image HTTP provider，本次文字控制閉環不拿它代替 ordered protocol readiness；Node 的六個 binding readiness 由 coordinator 驗證，本方不重做或代簽。

## 原始紀錄與重做

保留的 LINE read 原始輸出只含 baseline 之後的新兩筆，不複製先前對話全文；baseline 只保留最大 ID。畫面採原生 chat bounding box，未更動內容或抹掉 draft。

已核 receiver/draft 的原入口（PowerShell，現有9222 Chrome，需已登入 LINE）：

```powershell
# 唯讀、只看已載入的新資料，不載入更舊歷史
dotnet fsi G:/PulseTrade.fs/misc/Read-Chrome-Line.fsx -- --port 9222 --sendTo d9System_test2 --limit 10 --after 647430851629417346 --direction all --max-chars 800 --json true
```

**不可為了重做本證據再送一次。** 只有另獲准的新驗收窗口，才使用原 `Send-Chrome-Line.fsx --port 9222 --msg "**listagent" --sendTo d9System_test2`；若 draft 非空、receiver 不唯一或 Enter 後結果不確定，停止，不自動重送。既有 Send/Read 的 per-port mutex 與 draft/header 檢查保留。

V4 protocol probe 的 caller 為臨時 standalone remote ActorSystem、port0，不 join／register cluster；使用專用 `ActorArguFCell2StringSerialization.config`（identifier57302）及原 Describe/Service JSON wire，完成後 Terminate。plain string list 可達不能代替 fCell codec 驗證。SQL 只開 Windows integrated / Pooling=false / ConnectTimeout5 的現有 FodexM018，按 account+route parameterized COUNT，CommandTimeout10；沒有使用可能自動建庫／驗 legacy SID 的 helper。

原三 route：

| PTC 入站 | route N |
|---|---|
| 8383 / 135 | 466828d084634f27ba6861e2f4fecbc1 |
| 8384 / 136 | f3167feed8284ac58498ccb4b49f2f54 |
| 8385 / 137 | 960985e62626464083c57d87572600e6 |

本方不另送 Admit 作健康檢查；正式 domain ignore 與原 PCSL/SQL 備份由 coordinator 管理。PTC 新入站／出站 projection、carrier accepted、正式 source／部署 manifest 對齊見 coordinator 的 `G:/PulseTrade.fs/doc/20261006.REFACTOR/evidence/00373/20270101-line-recovery/`，未收到其新筆確認前，本目錄只宣稱真 LINE 實收及 V4 只讀／來源契約。
