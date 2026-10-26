# 匿名玩家插件

隐藏卡片的玩家默认只显示“隐藏玩家”。把原生库放到 `Plugins/League.AnonymousPlayer.Plugin.dll`，程序就会交给它处理这些玩家。没有这个文件、加载失败或接口版本不同，程序保持原来的行为，只在日志里留一条记录。

程序里只有加载器、数据源和三处钩子（`MatchQueryProcessor`、`LoadingRosterIdentityService`、`LoadingOverlayManager.Mastery`）；插件的实现不在本仓库的构建里。

## 接口（版本 1）

插件是带 C 入口的原生库（例如 .NET Native AOT 发布的 DLL），调用约定为 cdecl，字符串为 UTF-8。

| 导出函数 | 作用 |
|---|---|
| `int AnonymousPlayer_ApiVersion()` | 返回接口版本，必须等于 1 |
| `void AnonymousPlayer_Initialize(HostApi* host, CompleteFn complete)` | 程序加载后调用一次，两个指针在进程内一直有效 |
| `void AnonymousPlayer_GetMatches(int64 requestId, const char* requestJson)` | 取战绩 |
| `void AnonymousPlayer_NameRoster(int64 requestId, const char* requestJson)` | 起名 |
| `void AnonymousPlayer_GetMastery(int64 requestId, const char* requestJson)` | 取英雄成就 |
| `void AnonymousPlayer_Cancel(int64 requestId)` | 取消一个请求 |

三个操作函数立即返回，结果通过 `CompleteFn(int64 requestId, int32 status, char* result)` 报告：状态 0 成功（`result` 为空表示数据不可用）、1 已取消、2 失败（`result` 是错误信息）。`result` 用 CoTaskMem 分配，由程序释放。导出函数不得抛出异常。

`requestJson` 在函数返回前由插件复制，调用方随后释放。

### 请求内容

程序只转交客户端的原始数据，由插件自己解读。

- 战绩：`{"scope","player":{客户端对这名玩家给出的原始条目},"queueFilter","count"}`。结果是 `{"puuid","matches":[…]}`；插件不处理这名玩家时，结果为空。
- 起名：`{"scope","matchId","session":{客户端的对局会话},"known":[名单中已有的账号],"slots":[{"championId","hidden"}]}`，结果是 `[{"index","name"}]`。
- 成就：`{"scope","matchId","championId"}`，结果是只含该英雄的成就 JSON 数组。

### 程序提供的函数

`HostApi` 的布局：偏移 0 是 `int32 size`，偏移 8、16、24、32 依次是四个函数指针。

| 偏移 | 函数 |
|---|---|
| 8 | `int32 IsCurrent(int64 requestId)`：客户端连接或账号变化后返回 0，之后的结果应丢弃 |
| 16 | `char* GetMatches(int64 requestId, const char* puuid, const char* queueFilter, int32 count)` |
| 24 | `char* GetSummoner(int64 requestId, const char* puuid)` |
| 32 | `char* GetMastery(int64 requestId, const char* puuid)` |

返回的字符串用 CoTaskMem 分配，由插件释放；返回空表示数据不可用。这些函数会阻塞调用线程，所以必须在插件自己的线程里调用。请求被取消后，它们会尽快返回空。

## 发布

预编译的插件放在 `Plugins/Binary/League.AnonymousPlayer.Plugin.dll`（Git LFS 跟踪），`League.csproj` 在文件存在时把它随 `dotnet build` 和 `dotnet publish` 复制到输出的 `Plugins/` 下；文件不存在则不带插件。更新插件时用新构建的 DLL 覆盖这个文件。

`Scripts/Publish-Release.ps1 -AnonymousPlayerPluginPath <dll>` 仍可指定另一个 DLL 覆盖发布包里的这份。
