// 整輪 Api 整合測試共用單一 PostgreSQL 容器（見 PostgresContainerFixture）：以 xUnit v3 的 assembly fixture 註冊，
// 整個組件只啟一次容器、migrate 一次，各 WebApplicationFactory 共用其連線字串，測試間以 Respawn 清資料隔離。
[assembly: AssemblyFixture(typeof(AuthStarter.Api.IntegrationTests.PostgresContainerFixture))]

// 停用本組件的測試平行化：多個 WebApplicationFactory<Program> 會在同一行程內重複啟動 Program，而 Serilog 的
// bootstrap logger 是<strong>行程層級的靜態</strong>（Log.Logger）。平行啟動會競相凍結同一個 ReloadableLogger →
// 「The logger is already frozen」。共用容器 + 每測試前 Respawn 重置也要求序列執行，否則測試會互相清掉資料。
[assembly: CollectionBehavior(DisableTestParallelization = true)]
