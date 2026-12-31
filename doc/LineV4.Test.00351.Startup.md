# Test V4 00351：既有 4.0.10 啟動設定

2027-01-01。**只完成設定準備，未啟動、未建 DB、未改 prod、未執行 AGY MCP 管理。** 依 00351.iso 指派，等其確認 test RN45 與下面必要缺項後，才協調啟動。沒有新 launcher、產品入口、CLI option 或 Contract 變更。

## 已核配置與作用域

| 項目 | 明傳／既有值 |
|---|---|
| V4 binary | `F:/fodex/Fodex.Line.V4/bin/Debug/net10.0/win-x64/Fodex.Line.V4.exe`，assembly 4.0.10.0 |
| V4 DLL SHA256 | `cfe9835435b383c30839cfb426e52d95d7f7d8fef5e40eedd5457ef0339efa8b` |
| Bootstrap | `http://127.0.0.1:28999/resource-node/bootstrap`，不是 prod8799 |
| ActorSystem | 從 bootstrap address.System 取得 `PulseTradeComm00351Layout109`，不是 prod的 `PulseTradeCommResourceNode` |
| Test cluster 現有地址 | RN30779、GW30781、獨立LineNode30789，均 `127.0.0.1`、相同 test ActorSystem |
| V4 Akka port | **25979**，準備時無 listener；不沿 prod15979，啟動前須重查是否仍可用 |
| V4 cache MCP | `http://127.0.0.1:28825/mcp`，準備時 port無 listener；不共用 prod18825 |
| Route/settings/media DB | **PTC_00351_Rn109B**，必須明傳 `--line-route-database`；已只讀確認 DB可見 |
| Provider/native/quotation DB | **FodexLineV4Test00351**，必須明傳 `--database`；目前 DB_ID不可見／尚未建，不 fallback至FodexM018/Fodex |
| LINE account | 現有 test Node catalog 的 `d9System_test2`，不建立另一個假帳號 |
| Test LINE catalog | `C:/PTC-00351-Test/deployment/services/test/PulseTradeCommLineNode00351Layout109/config/line-catalog.json` |
| Config 根 | `G:/PulseTrade.fs/deployment/process/test/Fodex.Line.V4/00351-line-recovery/config` |
| State/output 根 | 同 usage 下 `state`、`output`，不沿 prod的shared-cli-line/state/output |
| Approval file | 同 config 下 `ordered-bindings.json`，準備為 account=test2、logicalBindingId=`fodex-line-v4-00351-test`、revision1 |
| Ordered actor | 預期 `akka.tcp://PulseTradeComm00351Layout109@127.0.0.1:25979/user/line-fodex-v4-ordered` |
| Service actor | 預期同 test25979 `/user/fodex-supervisor` |
| Main / sub | main **agy** / model **gemini-4-hydrogen-high** / high；sub **codex** / **gpt-6.2-sol** / high / wrapper mode |
| Native工作目錄 | `E:/deletable/fodex/00351-v4-native`，隔離測試 scratch；不是狀態／證據唯一保存處 |

V4 protocol `providerId=fodex-line-v3` 與 image `providerId=fodex.line-v3-image` 是目前產品 literal；00351.iso已確認可保留。隔離由 test cluster、地址、ports、新 provider DB及其新 storage identity構成，不為名稱另加CLI／改Contract。**storage identity須啟動後由新DB的Describe實值取得，不預填／複製prod的GUID。**

`Service.CreateObservedWrapper 1.0.2` 已對每個root選獨立loopback hub port；borrowed-node service使用明傳cache URI，無需為這次另加固定hub port／startup工具。

## 待核完成才啟動的必要缺項

1. **Provider DB未建立。** 原LineV4Options只組connection string，不負責建DB。由owner沿既有DB provision流程建立上表指定新DB並確保未帶prod資料；本輪不執行CREATE、COPY、SHRINK或schema migration。
2. **Route schema／business binding仍由owner準備。** 109B須符合Line0.1.21 packaged schema/readiness，包括operator-ignore archive。test account的ordered binding須透過原provision流程對齊上表new logical ID/address及真正新storage identity，不沿prod15979/storage。approval JSON不會替Node偷偷apply設定。
3. **AGY MCP config作用域未證實獨立。** `Service.StartOnNode 1.0.2`啟動時無條件呼叫 `NativeMcpConfiguration.EnsureAgy`。原實作固定name=`fodex_cache`，同exe＋Windows user＋name共用配置鎖；若CLI列出的同名URL不同，原policy拒絕、不覆寫。test28825與prod18825必須由既有AGY profile/config機制隔離；不能只憑不同working-directory宣稱已隔離，也不能把test改連prod18825換綠。本輪未跑mcp list/add/enable、未新增wrapper／profile工具，交owner核原AGY配置作用域。
4. **啟動窗口由00351.iso確認。** 45已由coordinator回報3角色更新成功、profile bytes未變；這不是本方啟動授權。執行前核當時test bootstrap、seeds、port占用、binary/hash及以上缺項，不能在維護過程中搶跑。

## LAN image origin：兩個不同欄位

既有test GW listener公開設定為 **`http://localhost:28997`**（local-compat），本輪只限LAN。V4 generated-image origin由 **GW `ProviderReady.Routes.ExternalOrigin`** 給出，不是另一個CLI參數；真正登記後核實值，不以profile推論已註冊。現有GW的`--public-base-url`則是 `http://0.0.0.0:28997`，不可把bind address直接當可取圖的URL。

`LineV4Media.PublishImage`目前要求HTTPS，因此**本輪不宣稱LINE圖片發布、LAN image delivery或WAN圖片通過**；可以準備／協調文字控制與protocol readiness。沒有為LAN放寬產品scheme gate。

現有test Node `line.json`另有一個既存的LINE media public-origin欄位，loader要求HTTPS。準備命令只引用原catalog、不改Node profile，也不把尚未核實的28880反代值當成此次V4 image origin。不可把原catalog改成HTTP來規避：那會被現有`LineContracts.loadConfig`拒絕。

## 核准後的原 executable 命令

下面是**完整準備值，不是這一輪要自動執行的script**。先完成缺項與啟動窗口；使用相同Windows user／exe之前先釐清AGY config衝突。無`--mode`／新config-loader，沿V4原FAkka.Argu入口。

```powershell
& F:/fodex/Fodex.Line.V4/bin/Debug/net10.0/win-x64/Fodex.Line.V4.exe `
  --line-account d9System_test2 `
  --cluster-host 127.0.0.1 --akkaport 25979 `
  --bootstrap-health-url http://127.0.0.1:28999/resource-node/bootstrap `
  --line-catalog C:/PTC-00351-Test/deployment/services/test/PulseTradeCommLineNode00351Layout109/config/line-catalog.json `
  --line-route-database PTC_00351_Rn109B `
  --sql-server localhost --database FodexLineV4Test00351 `
  --bindings G:/PulseTrade.fs/deployment/process/test/Fodex.Line.V4/00351-line-recovery/config/ordered-bindings.json `
  --data-directory G:/PulseTrade.fs/deployment/process/test/Fodex.Line.V4/00351-line-recovery/state `
  --output-directory G:/PulseTrade.fs/deployment/process/test/Fodex.Line.V4/00351-line-recovery/output `
  --cache-url http://127.0.0.1:28825/mcp `
  --allowed-line-reply-user-id U8075ab9e46cfe73a095ee1340d5fbd61 `
  --working-directory E:/deletable/fodex/00351-v4-native `
  --mainagent-type agy --native-adapter agy --model gemini-4-hydrogen-high --effort high `
  --agy-exe C:/Users/Administrator/AppData/Local/agy/bin/agy.exe `
  --subagent-type codex --subagent-mode wrapper `
  --sub-codex-model gpt-6.2-sol --sub-codex-effort high `
  --sub-agy-model gemini-4-hydrogen-high --sub-agy-effort high `
  --fast false --memory true --labels true --shutdown-seconds 30
```

allowed LINE user ID沿既有NorthPole部署契約；若test改用另一位操作者，先由owner按實際平台ID修正，不能靠display name推斷。執行檔／native exe目前只核路徑存在及assembly metadata，**未呼叫模型／原生mcp管理驗證**。

新state/output/working目錄在核准執行前建立；目前只交付approval檔。啟動後先核ActorSystem與seed address均為test307xx，再核25979/28825只屬test新程序、Describe回新storage、Service list可回；不要Admit舊prod route或發LINE測試來換取ready。真正業務驗收另由owner給窗口／精確新輸入。

## 精確出處

- Test RN/GW/LineNode `service-config.json`與GW`installed-profile.json`，均在上列C槽test service roots；觀測快照及hash見 `../artifacts/line-v4/20270101-00375-test-preparation/`。profile仍由45／00351.iso維護，本輪未改。
- `Fodex.Line.V4/LineV4Options.fsx`：原CLI、routeDB與providerDB分開；`LineV4Node.fsx`：以bootstrap address.System建node/join。
- `Fodex.Supervisor/ConsolePolicyFodexFunV411.fsx`、`NativeAgySettingsFodexFunV303.fsx`：本次明傳models/effort的來源。
- `ServiceHostOnNodeFodexFunV102.fsx`、`NativeMcpConfigurationFodexFunV100.fsx`：startup AGY cache設定流程及同名異URL拒絕；`ServiceObservedWrapperFodexFunV102.fsx`：root hub freeUrl。
- `LineV4Media.fsx`：image origin來自ProviderReady、PublishImage HTTPS gate；上游`LineContracts.fs`：既有catalog的HTTPS欄位驗證。
