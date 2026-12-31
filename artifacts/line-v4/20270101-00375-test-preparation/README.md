# 00375 test V4：設定準備紀錄

完整原 executable 命令與實際缺項見 [current runbook](../../../doc/LineV4.Test.00351.Startup.md)。本輪只準備，**沒有啟動V4、native、AGY MCP管理、schema或DB provision，也沒有改prod／已安裝的test profile**。

已交付唯一實際consumed設定：
`G:/PulseTrade.fs/deployment/process/test/Fodex.Line.V4/00351-line-recovery/config/ordered-bindings.json`。

對runbook中的完整29個option跑既有 `LineV4Options.parser.ParseCommandLine`，並用原 `LineV4OrderedHost.loadApprovedBindings`讀1個approval，均通過。這是typed parse/file validation，不是啟動／連線／native驗收；沒有呼叫Host.run/common/native preflight。

只讀DB metadata：109B可見，指定provider DB不可見／未建；沒有CREATE。快照時25979/28825未監聽，不代表已保留port。Main/sub model名字來自現有4.1.1／3.0.3 defaults，不執行模型查詢。

必要待核：新provider DB與route schema／binding、AGY `fodex_cache` profile作用域隔離、owner啟動窗口。HTTP LAN origin僅採既有GW設定；PublishImage的HTTPS gate保留，不宣稱圖片交付通過。storage identity要從新DB初始化後Describe實值取得，不虛構或沿用prod。

`evidence.json`列binary/hash、來源test profile安全欄位/hash及準備值；`typed-parse.stdout`、`db-presence.stdout`是原始bounded capture。原test profile仍由45／00351.iso維護；若其後更新，啟動前按實值重新核對，不把這份快照當成最新runtime。
