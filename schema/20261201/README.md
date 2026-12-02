# Fodex SQL 封存 — 2026-12-01

依使用者逐庫核准的清單執行。兩個現用庫完整保存；七個可重用開發／測試庫僅保存 schema；十個一次性庫不另封存，完成驗證後刪除。這次沒有修改 Fodex 程式、套件版本或服務設定，也沒有清除保留庫的歷史。

## 來源與格式

- SQL instance：`Z170-PG`（連線使用 localhost／Windows Integrated Security）。
- SQL Server：`17.0.1125.2`，Enterprise Developer Edition (64-bit)。
- SqlPackage：170.6.60.2（dotnet tool 套件 170.6.60）。
- 盤點時間 UTC：2026-12-01T03:39:33.733Z。
- 產出驗證時間 UTC：2026-12-01T03:46:29.395Z。
- 50MB 門檻依核准計畫以資料檔加 log 的已配置容量判斷；Fodex 80MiB、FodexM018 336MiB，均改用完整備份，因此沒有 BACPAC。
- 兩個現用庫都有持續成長需求，沒有 SHRINK；保留原 FULL recovery model、檔案大小及 autogrowth。只抽 schema／刪除的庫也沒有先 SHRINK。
- 完整備份採 COPY_ONLY、COMPRESSION、CHECKSUM，不改變 differential base。每個備份片段嚴格小於 49,000,000 bytes。
- 備份來源是 SQL Server 17.x。原生備份不可還原到較舊 major version；目標至少須為可接受此備份的 SQL Server 17.x，且預先準備對應登入與檔案路徑。

## 保留資料的現用庫

| 資料庫 | 用途 | 已配置資料/log MiB | 已用資料/log MiB | user tables / 總列數 | 備份 |
|---|---|---:|---:|---:|---|
| `Fodex` | Supervisor CLI 預設庫；保存 native/session 對應、graph 事件、checkpoint 及 participant 設定。 | 8.0/72.0 | 5.2/9.3 | 5 / 354 | 3 個 `.bak`，總共 811008 bytes |
| `FodexM018` | 現行 LINE v3/v4 預設庫；除 wrapper/native/graph 外，保存 LINE route/session、接單、交付、待領結果、CLI focus 與 shared cache。 | 136.0/200.0 | 92.2/162.0 | 30 / 44465 | 9 個 `.bak`，總共 7135232 bytes |

這兩組備份包含所有 user-table 資料，沒有排除 metadata/configuration/domain knowledge、quotation registry、session/context/participant 設定或待領結果。FodexM018 盤點時有 2 筆 AvailableForNext，亦包含在備份中。

SQL 備份不包含 SQL 外部檔案：Codex/AGY 的登入與原生 session 檔、LINE 媒體原檔、graph/handover 輸出檔及 D: 的加密憑證／私鑰需另外保存。這些外部檔案沒有被刪除或改寫。

## 只保留 schema 的開發／測試庫

| 資料庫／DACPAC | 用途 | 匯出前表數／列數 | 原庫處置 |
|---|---|---:|---|
| [FodexLineV4Live1119.dacpac](FodexLineV4Live1119.dacpac) | LINE v4 真實 native 組合測試庫；不是現行 LINE 對話使用的庫。 | 5 / 371 | 保留原庫及現有資料 |
| [FodexM017.dacpac](FodexM017.dacpac) | M017 舊 console demo；匯出時空庫。 | 2 / 0 | 保留原庫及現有資料 |
| [FodexM017Automation.dacpac](FodexM017Automation.dacpac) | M017 舊自動化測試；匯出時空庫。 | 2 / 0 | 保留原庫及現有資料 |
| [FodexM018Automation.dacpac](FodexM018Automation.dacpac) | M018 自動化、resume/compact/input 驗證；舊事件不作為未來測試必要資料。 | 3 / 412 | 保留原庫及現有資料 |
| [FodexM020.dacpac](FodexM020.dacpac) | M020 provider 選擇 demo；不保留舊 demo session 資料。 | 3 / 64 | 保留原庫及現有資料 |
| [FodexM021.dacpac](FodexM021.dacpac) | M021 agy/codex、wrapper/raw 混合 agent demo。 | 5 / 659 | 保留原庫及現有資料 |
| [FodexM021Automation.dacpac](FodexM021Automation.dacpac) | M021 真實 provider 自動化測試；測試可在缺庫時建立。 | 5 / 1229 | 保留原庫及現有資料 |

DACPAC 完全不含 user-table 資料；原庫中的 demo/automation 歷史則仍留在來源 SQL Server，未被清空。DACPAC 可以重建結構，不能用來恢復上述歷史。

實際抽取參數（將 database/target 改為表列的名稱）：

```powershell
sqlpackage /Action:Extract /SourceServerName:localhost /SourceDatabaseName:FodexM021 /SourceEncryptConnection:True /SourceTrustServerCertificate:True /TargetFile:FodexM021.dacpac /p:ExtractAllTableData=False /p:IgnorePermissions=False /p:IgnoreUserLoginMappings=False /p:ExtractReferencedServerScopedElements=False /p:VerifyExtraction=True
```

server-scoped login/permission 不嵌入 DACPAC，統一在 credential.sql 提供。使用 SqlPackage Publish 前應先產生 DeployReport／Script，選擇正確目標，不要把示範 deploy 套到現用庫。

## 一次性資料庫與 schema 保留判斷

| 資料庫 | 當次用途 | 核准處置 |
|---|---|---|
| `FodexAgyAccept_20261112_f395c220` | 11/12 AGY native 連續回合驗收。 | 不另匯出；驗證完成後 DROP |
| `FodexAgyRawAccept_20261112_a5d11197` | 11/12 AGY raw participant 驗收。 | 不另匯出；驗證完成後 DROP |
| `FodexAgyServiceAccept_20261112_79609d1d` | 11/12 AGY service 模式驗收。 | 不另匯出；驗證完成後 DROP |
| `FodexAgyServiceAccept_20261112_e023ba52` | 11/12 create/close/shutdown 驗收。 | 不另匯出；驗證完成後 DROP |
| `FodexCodexServiceAccept_20261112_951e8890` | 11/12 Codex service 模式驗收。 | 不另匯出；驗證完成後 DROP |
| `FodexParticipantAccept_20261112_84db01cc` | 11/12 raw participant、恢復與關閉驗收。 | 不另匯出；驗證完成後 DROP |
| `FodexParticipantWrapperAccept_20261112_fa8c1da8` | 11/12 wrapper participant、恢復與關閉驗收。 | 不另匯出；驗證完成後 DROP |
| `FodexTestsV300_6785a3b9ec0c45ee9650dbd8dbe1ecb8` | 一次性 SQL/quotation fixture；未來每次測試以新 GUID 建庫。 | 不另匯出；驗證完成後 DROP |
| `FodexTestsV300_bf28d34b46844308a52b1a088c9b4755` | 一次性 SQL/quotation fixture；未來每次測試以新 GUID 建庫。 | 不另匯出；驗證完成後 DROP |
| `LineFodexV3Test_1f7f721429104520a91d8132a81a63aa` | v3 integration test fixture；匯出時空庫，測試每次新建。 | 不另匯出；驗證完成後 DROP |

核准前已比對上述一次性庫的欄位型態／長度／nullability／identity／computed/default/collation，以及索引、CHECK、FK；其結構均被兩個完整備份或七個 DACPAC 的來源庫涵蓋，沒有額外 procedure/view/function/trigger/user-defined type。因此沒有額外的第 1.c 類唯一 schema 需要封存。一次性測試的原有資料不作保存承諾。實際 DROP 結果見本文最後的執行紀錄。

## credential.sql 與既有加密憑證

- [credential.sql](credential.sql) 是登入／權限還原範本，本次沒有執行它或變更來源權限。
- 匯出 11 個 login：SQL login 3 個、Windows login 8 個；本批來源沒有 Windows group login。所有 19 個 DB 的唯一 user 為 dbo，對應 Z170-PG\Administrator，透過 database owner 取得 db_owner。
- 包含 source SID、default database/language、enable/disable、server role、server/database 明確 GRANT/DENY/REVOKE，以及資料庫 owner/user/role 對應。
- SQL login 密碼留空，CREATE 語句保持註解；不匯出密碼 hash。sa 為內建 principal，沒有建立第二個 sa 的語句。
- Windows local/service login 名稱依來源輸出；移機時必須對應目標機器／服務帳號。來源的 sysadmin 與其他 privileged membership 也有記錄，須審閱後才套用。
- DB security block 只有在該 DB 已存在時才執行；一次性庫被刪除後會略過，不會由 credential.sql 重新建庫。

| SQL login／驗證方式 | D:\ingted.com 對應 | 核對結果 |
|---|---|---|
| `almighty` | `D:\ingted.com\almighty-sql-connection.enc.txt` | 使用既有 PulseTrade.Comm.Security 在記憶體中驗證；server=`.`，原 catalog=`NLOG`；有密碼，未寫出其值。 |
| `ptcs_service` | `D:\ingted.com\ptcs-sql-connection.enc.txt` | 使用既有 PulseTrade.Comm.Security 在記憶體中驗證；server=`.`，原 catalog=`PTCSecurity`；有密碼，未寫出其值。 |
| 未確認 | `D:\ingted.com\ptcline-sql-connection.enc.txt` | 檔案存在，但現有 key/library 未成功解密，不能當成已驗證可用憑證。 |
| `sa` | 沒有找到對應命名的加密密碼／connection file | 還原時須自行安全提供；此封存不含 sa 密碼或 hash。 |
| Windows Integrated Security | 不需要 SQL 密碼／加密 connection file | Fodex 現用連線使用此方式；所需 Windows login/user/role 已匯出。 |

almighty 的既有檔案指向 NLOG，ptcs_service 的既有檔案指向 PTCSecurity；它們是該 login 的加密連線來源，並非 Fodex 專用 connection file。沒有找到 Fodex/FodexM018 專用加密 connection file；現用 Windows Integrated Security 不依賴這類檔案。RSA private key 僅由既有 helper 在記憶體使用，沒有複製進 repository。

## 驗證結果

- 7 個 SqlPackage Extract 均成功，VerifyExtraction=True 的 schema validation 通過。
- 逐一開啟 DACPAC ZIP/model.xml，確認 SqlTable 數與來源一致，沒有 data/、BCP 或 table-data 內容。
- 兩組完整備份均確認 DatabaseName、BackupType=full、IsCopyOnly、HasBackupChecksums，並通過整組 RESTORE VERIFYONLY WITH CHECKSUM。
- SQL 可存取的暫存備份與此資料夾的每個片段 SHA-256 一致；各片段都小於 49,000,000 bytes。
- credential.sql 外層與 19 個動態 DB security blocks 均通過 ScriptDom TSql170Parser；沒有執行權限還原語句。
- 兩個完整資料庫共 91934 個文字值完成已知 GitHub/OpenAI token 與 private-key delimiter 格式掃描，零命中。這是限定格式檢查，不宣稱能辨認任意自訂 secret。
- 依使用者指示，不做還原測試、不建立還原測試庫；VERIFYONLY 與複製後的逐檔 hash 是本次備份驗證範圍。

## 還原備份

先準備 Windows/SQL login（可先執行審閱後的 credential.sql；尚未存在的 DB block 會略過），將整組 .bak 複製到 SQL Server 可讀的路徑。每組片段是原生 striped backup，缺一不可，不能分別還原，也不要用檔案串接取代 SQL RESTORE。

### Fodex

```sql
USE [master];
RESTORE VERIFYONLY
FROM
    DISK = N'F:\fodex\schema\20261201\Fodex\Fodex.01.bak',
    DISK = N'F:\fodex\schema\20261201\Fodex\Fodex.02.bak',
    DISK = N'F:\fodex\schema\20261201\Fodex\Fodex.03.bak'
WITH CHECKSUM;

-- Example: restore into a NEW database; prepare C:\SqlRestore first.
RESTORE DATABASE [Fodex_Restored]
FROM
    DISK = N'F:\fodex\schema\20261201\Fodex\Fodex.01.bak',
    DISK = N'F:\fodex\schema\20261201\Fodex\Fodex.02.bak',
    DISK = N'F:\fodex\schema\20261201\Fodex\Fodex.03.bak'
WITH
    MOVE N'Fodex' TO N'C:\SqlRestore\Fodex_Restored.mdf',
    MOVE N'Fodex_log' TO N'C:\SqlRestore\Fodex_Restored_log.ldf',
    CHECKSUM, RECOVERY;
```

### FodexM018

```sql
USE [master];
RESTORE VERIFYONLY
FROM
    DISK = N'F:\fodex\schema\20261201\FodexM018\FodexM018.01.bak',
    DISK = N'F:\fodex\schema\20261201\FodexM018\FodexM018.02.bak',
    DISK = N'F:\fodex\schema\20261201\FodexM018\FodexM018.03.bak',
    DISK = N'F:\fodex\schema\20261201\FodexM018\FodexM018.04.bak',
    DISK = N'F:\fodex\schema\20261201\FodexM018\FodexM018.05.bak',
    DISK = N'F:\fodex\schema\20261201\FodexM018\FodexM018.06.bak',
    DISK = N'F:\fodex\schema\20261201\FodexM018\FodexM018.07.bak',
    DISK = N'F:\fodex\schema\20261201\FodexM018\FodexM018.08.bak',
    DISK = N'F:\fodex\schema\20261201\FodexM018\FodexM018.09.bak'
WITH CHECKSUM;

-- Example: restore into a NEW database; prepare C:\SqlRestore first.
RESTORE DATABASE [FodexM018_Restored]
FROM
    DISK = N'F:\fodex\schema\20261201\FodexM018\FodexM018.01.bak',
    DISK = N'F:\fodex\schema\20261201\FodexM018\FodexM018.02.bak',
    DISK = N'F:\fodex\schema\20261201\FodexM018\FodexM018.03.bak',
    DISK = N'F:\fodex\schema\20261201\FodexM018\FodexM018.04.bak',
    DISK = N'F:\fodex\schema\20261201\FodexM018\FodexM018.05.bak',
    DISK = N'F:\fodex\schema\20261201\FodexM018\FodexM018.06.bak',
    DISK = N'F:\fodex\schema\20261201\FodexM018\FodexM018.07.bak',
    DISK = N'F:\fodex\schema\20261201\FodexM018\FodexM018.08.bak',
    DISK = N'F:\fodex\schema\20261201\FodexM018\FodexM018.09.bak'
WITH
    MOVE N'FodexM018' TO N'C:\SqlRestore\FodexM018_Restored.mdf',
    MOVE N'FodexM018_log' TO N'C:\SqlRestore\FodexM018_Restored_log.ldf',
    CHECKSUM, RECOVERY;
```

上述範例使用新的 *_Restored 名稱，沒有 WITH REPLACE。若要恢復原名稱及讓 wrapper 使用，需選定停機／切換時機、正確配置 DB connection，再套用該 DB 的 owner/user/permission block。範例 DB 名稱與 credential.sql 的原始名稱不同，須對應調整。

## 檔案完整性清單

下表涵蓋所有 DACPAC、備份片段與 credential.sql；README 本身不計入自身 hash。

本資料夾的 `.gitattributes` 固定 SQL／Markdown 為 LF，並將備份與 DACPAC 標記為 binary，避免 Windows checkout 的行尾轉換破壞下列檔案 hash。

| 檔案 | Bytes | SHA-256 |
|---|---:|---|
| [FodexLineV4Live1119.dacpac](FodexLineV4Live1119.dacpac) | 4687 | `B97F02A68A1152DA2FA32BD6E3C02FE508ABD01F28E4FF4B4E33832F4F4CC59B` |
| [FodexM017.dacpac](FodexM017.dacpac) | 3886 | `9F38448DB776B1E93C6E680E62204A920925F1567F8560F453ABE7F0B196FE63` |
| [FodexM017Automation.dacpac](FodexM017Automation.dacpac) | 3892 | `FB61163CD1F5588A2C16704440A031D53DD8196A418BDBA835D566D4579113BA` |
| [FodexM018Automation.dacpac](FodexM018Automation.dacpac) | 4231 | `473616A56FBD47A4DFD02992050198881E7F3D11C56A6E93A0CA69D09DBD8C1F` |
| [FodexM020.dacpac](FodexM020.dacpac) | 4224 | `315E1C3979F526F296C80117CE548351C7CDB88BFC7F537847FAE26F9E9DE1E4` |
| [FodexM021.dacpac](FodexM021.dacpac) | 4628 | `F770CF94569CC89CCFC6BA60DD6ED82E4CAFB188DD48A0A8BA72422F381F1A22` |
| [FodexM021Automation.dacpac](FodexM021Automation.dacpac) | 4635 | `FFCBD16001E4160D707AA6D0164128DA9BE90325EC109829BFD2A79854DB6905` |
| [Fodex/Fodex.01.bak](Fodex/Fodex.01.bak) | 278528 | `FE7C6090673AAC00F83C0268EEAC86B69D27D168E7EDA9FA5008891714959336` |
| [Fodex/Fodex.02.bak](Fodex/Fodex.02.bak) | 286720 | `ACE111059CBDC04E953C8672FB5DB1116FE2E7926523512932AE75406F5EB7CC` |
| [Fodex/Fodex.03.bak](Fodex/Fodex.03.bak) | 245760 | `3C716CA2D93B9785458035752E439AD21AB623659B37C415E9E005B67CE02CA2` |
| [FodexM018/FodexM018.01.bak](FodexM018/FodexM018.01.bak) | 925696 | `7AE18F0B70DDF5EF018578FCFF727851C861D8AB1143C75E22E8C993EEFDDEED` |
| [FodexM018/FodexM018.02.bak](FodexM018/FodexM018.02.bak) | 790528 | `64E340B79111D0C9EBE6A9E9F28FECF02D9110C7B1ED57F05190DBBDAA85A4B3` |
| [FodexM018/FodexM018.03.bak](FodexM018/FodexM018.03.bak) | 876544 | `487445C7640079C3ADB967A5C1CB825FB36DE4C178B9DAF20DB5262976E5AE21` |
| [FodexM018/FodexM018.04.bak](FodexM018/FodexM018.04.bak) | 811008 | `067905DE4658C69EB6557AB55A0A67CEF62C8072F234A42C59BED69588EDE81B` |
| [FodexM018/FodexM018.05.bak](FodexM018/FodexM018.05.bak) | 729088 | `AD2AA1F119615D057EA7C8EEAF579DFAEBE25A8A52C98A7B634D0467912F57E2` |
| [FodexM018/FodexM018.06.bak](FodexM018/FodexM018.06.bak) | 712704 | `0E4F6DD61A8F5CC84050051AA152C0E22349AFF4B844BFD6D1DA6E4C51A78894` |
| [FodexM018/FodexM018.07.bak](FodexM018/FodexM018.07.bak) | 815104 | `CDAF8781FE7DBF5C1D98234F0C47BC679C0AEDB7987F8A3EDBA3C49DEE5E6F74` |
| [FodexM018/FodexM018.08.bak](FodexM018/FodexM018.08.bak) | 843776 | `0DC0874128A529D2AE1BC92F75703194B10B2FE2D19BC57B4F86C8CFC674652E` |
| [FodexM018/FodexM018.09.bak](FodexM018/FodexM018.09.bak) | 630784 | `B0E14248F192AAF161BE84ECE09B865B7EB394A28CF0E07A703326E333F1CE65` |
| [credential.sql](credential.sql) | 354360 | `5B915B152116479E47327BD9BDC0E7D44DC57C73E7C766139486599A26D65D9A` |

封存資料檔共 20 個，合計 8330783 bytes，另加本 README。

## 最終清理狀態：依使用者指示暫緩刪除

匯出與備份已完成。第一個 DROP 等待 master 鎖，阻擋鏈為本次 archive DROP → Codex.MdcqCapacity.IsolatedTest 的 KILLED/ROLLBACK → Codex.MDCQuote.AuthorizedDbccRepair 的 DBCC TABLE REPAIR。沒有中斷別人的 MDCQuote 修復，也沒有強制斷開來源庫使用者。

使用者決定「無法刪除沒關係，只要備份完成、匯出完成，盡快 commit push」。因此已取消本輪 DROP 並停止自己的清理客戶端，不再執行後續刪除或背景重試。取消後再次查詢，19 個來源資料庫均仍存在且為 ONLINE，沒有成功刪除紀錄。SQL Server 內已取消作業的回滾仍受上游鎖影響；不在本輪強制處理別的修復作業。

上表十個一次性庫的 DROP 現為**暫緩、未完成**，不是已刪除。未來要清理時，應重新確認建立時間、資料是否變更及連線，不可直接重放本次的舊盤點結果。此次交付為 7 個 DACPAC、2 組完整備份、credential.sql 與本 README。

## 2026-12-02：一次性資料庫清理完成

使用者要求繼續後重新核對：上次的 SQL 阻擋作業已不在；封存的 20 個資料檔 SHA-256 全部吻合。既有備份沒有重做，沒有進行還原測試。

本輪實際刪除 9 個資料庫。FodexAgyAccept_20261112_f395c220 在本輪開始前已不存在，無法僅憑目前 metadata 確定實際刪除時間，因此標記為「原已不存在」，不計為本輪刪除。

對仍存在的每個庫，已比對原建立時間、表與資料列數；另確認 schema 沒有在封存後修改、UTC 更新欄位沒有新資料，且沒有使用中連線。DROP 使用 3 秒鎖等待上限，未強制斷線、未使用 SINGLE_USER，也沒有中斷其他作業。

| 資料庫 | 本輪結果 | 刪除／確認時間 UTC |
|---|---|---|
| `FodexAgyAccept_20261112_f395c220` | 原已不存在；實際刪除時間未知 | 2026-12-02T03:36:41.896Z |
| `FodexAgyRawAccept_20261112_a5d11197` | 本輪 DROP 成功 | 2026-12-02T03:36:42.484Z |
| `FodexAgyServiceAccept_20261112_79609d1d` | 本輪 DROP 成功 | 2026-12-02T03:36:43.045Z |
| `FodexAgyServiceAccept_20261112_e023ba52` | 本輪 DROP 成功 | 2026-12-02T03:36:43.616Z |
| `FodexCodexServiceAccept_20261112_951e8890` | 本輪 DROP 成功 | 2026-12-02T03:36:44.026Z |
| `FodexParticipantAccept_20261112_84db01cc` | 本輪 DROP 成功 | 2026-12-02T03:36:44.666Z |
| `FodexParticipantWrapperAccept_20261112_fa8c1da8` | 本輪 DROP 成功 | 2026-12-02T03:36:45.823Z |
| `FodexTestsV300_6785a3b9ec0c45ee9650dbd8dbe1ecb8` | 本輪 DROP 成功 | 2026-12-02T03:36:46.291Z |
| `FodexTestsV300_bf28d34b46844308a52b1a088c9b4755` | 本輪 DROP 成功 | 2026-12-02T03:36:46.772Z |
| `LineFodexV3Test_1f7f721429104520a91d8132a81a63aa` | 本輪 DROP 成功 | 2026-12-02T03:36:47.212Z |

最終已確認：核准清單中的 10 個一次性資料庫均不存在；Fodex、FodexM018 及 7 個開發／測試保留庫全部 ONLINE。保留庫的資料沒有清除，既有 schema／備份／credential.sql 檔案沒有變更。前一節記錄的是 12/01 當時的暫緩狀態，現在已由本節更新。
