# 00351 test-folder LINE UI 只讀驗證（2026-12-31）

00351.iso 回報 RN/GW/SPA 已用同一 `PTC-1.0.44.msi` 更新，要求 fodex 只看 test `/line`、`/management` 的兩帳號及 provider form；不發平台 LINE、不保存設定。MSI SHA 由 coordinator 提供，詳 `evidence.json`，本方沒有另驗 MSI 檔案。

## 本輪成立的結果

- 沿用既有 CDP 9222 的 Chrome/context，沒有再開 Chrome process；同一登入態可開 `https://my-ai.co.in:28880/line` 與 `/management`，兩者 HTTP200 且保護頁面實際載入，沒有繞過登入。
- `/line` 等待非同步帳號 options 載入後，確實有 `d9System_test`、`d9System_test2` 兩個 enabled 帳號；畫面標示已連線。初次 DOMContentLoaded 的空下拉屬載入中，沒有拿它冒稱設定遺失。
- `/management` 的 LINE section 唯一、13 個欄位已載入。帳號 select 有兩項；目前選 test1/revision7，credential reference 只有 test2，處理方式為 actor（3個選項）。標籤及非敏感欄位已在原生畫面確認可讀。
- `line-accounts.png`、`line-provider-form.png` 均已視覺核對，hash 見 JSON。Provider 圖的粉色是截圖時對 textarea/敏感輸入的遮罩，不是產品 UI 故障；沒有改掉實際值。本方沒有驗 textarea 內容。

## 保留界線與觀察

沒有 Save／Apply、平台 LINE、服務重啟、generation／TTL修改，也沒有改 prod/V4/TA。本輪只能證明 test UI 可達及所列資料／表單可讀，不代簽 test 真 LINE 收發、設定保存、全部 isolation 或人類最終驗收。

既有 test1 form 的 actor 欄位可見 `127.0.0.1:15979`，這是本輪已確認的 prod V4 listener；credential ref 為 test2。本方未用此設定發業務或改值，已請 coordinator 判斷是否為預期的既有聯調設定。不能從 test 的服務名稱、資料夾或 MSI exit0 推出整個執行路徑必然隔離。

## 人類重做

在同一個已登入的 9222 Chrome 打開上述兩頁。若被轉到登入頁就停止、回報，不移 cookie 或啟 allow-all。Line 頁等待 account options 出現再記兩個名稱；Management 捲至「LINE 雙向收發」讀現有標籤／欄位，不操作保存或業務按鈕。若需要驗真 test LINE，先由 coordinator 明確對齊帳號、webhook、provider 與資料 authority，再開始另外的正常訊息案例。