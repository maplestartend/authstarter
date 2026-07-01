// 整輪測試共用單一 PostgreSQL 容器（見 PostgresFixture）：以 xUnit v3 的 assembly fixture 註冊，整個組件只啟一次
// 容器、migrate 一次，測試間以 Respawn 清資料隔離。共用容器 + 每測試前 Respawn 重置要求測試<strong>序列執行</strong>——
// 否則並發測試會競相清掉彼此的資料，故停用平行化。
[assembly: AssemblyFixture(typeof(AuthStarter.Infrastructure.IntegrationTests.PostgresFixture))]
[assembly: CollectionBehavior(DisableTestParallelization = true)]
