# 术语表

## 游戏服务

- **会话（Session）**：`LcuSession` 是和本机游戏客户端的连接，`SgpSession` 是战绩数据服务的连接。
- **资源（Resources）**：`ResourceLoading` 持有英雄、装备、符文等名称、说明和图标。`IGameResources` 是只读查询的那一部分，解析类只依赖它。
- **游戏服务宿主（Game services host）**：`IGameServicesHost`，一个窗口把自己的会话和资源交给它里面的控件。`FormMain` 和选人助手是宿主。
- **宿主定位（Locator）**：`GameServicesLocator.For(control)`，沿父级和所有者链找宿主；找不到时用已打开的主窗口，再找不到用空实现（未连接、无资源）。
- **装配点（Composition root）**：`FormMain` 的构造函数。会话和资源在这里创建，并显式传给它创建的服务；服务类自己不去找它们。

## 约定

- 服务和管理器的会话、资源是**必填构造参数**，不提供回退。
- 控件由设计器创建、没有构造参数，所以经宿主定位取得会话和资源。
- 老套件 `Tests/StatisticsChecks` 用 `LegacyGlobals` 承接原来的换全局写法，随老套件一起退休。
- `FormMain.Globals` 只保留应用状态：当前玩家（`CurrentPuuid`、`CurrentSummonerName`）和当前对局模式（`CurrGameMod`）。
