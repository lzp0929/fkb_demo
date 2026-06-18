# FkbDemo

基于 QtCore SDK 的 Qira 调用框架，用于 FKB（Function Knowledge Base）功能接入测试。

项目从 ImmersiveAiPen 的 Qira 模块中提取核心调用链，整理为独立可运行的最小 Console Demo。FKB 专属命令/参数当前以 `// TODO-FKB` 注释标出，待接口文档确认后直接替换。

---

## 快速开始

### 前置条件

| 条件 | 说明 |
|------|------|
| .NET 8 SDK (x64) | `dotnet --version` >= 8.0 |
| Qira 已安装 | 系统中存在 Qira 后台进程 |
| `qiracore-sdk-1.5.0.dll` | 已复制到项目根目录（来源：微信附件） |

### 运行

```bash
cd C:\light\data\code\FkbDemo
dotnet run
```

预期控制台输出：

```
=== FKB Demo ===
[Main] 初始化 QtCore SDK...
[FkbDemoService] Qira UIStatus set to 1
[FkbDemoService] SDK initialized
......
[FkbDemoService] connected status=1 name=Connected
[FkbDemoService] session ready sessionId=xxxxxxxx...
[Main] Session 就绪: xxxxxxxx...

[Main] 发送 Query: 你好，请介绍一下你自己
--- 回复开始 ---
你好！我是 Qira，...（流式输出）
--- [完成] ---
```

---

## 项目架构

```
FkbDemo/
├── FkbDemo.csproj          .NET 8 Console App (x64, Windows)
├── Program.cs              入口：初始化 → 等待 Session → Send → 打印回复
├── FkbDemoService.cs       核心服务（QiraService 精简版，含 TODO-FKB 标注）
├── quantum-sdk-1.0.10.dll  [手动放置] Native SDK（不含于仓库）
└── Core/
    ├── QTCoreBase.cs        数据模型 + 枚举 + 命令常量定义
    ├── BizConcurrentDict.cs 线程安全 JobId/TCS 状态字典
    ├── QtCoreStaticClient.cs P/Invoke 封装（quantum-sdk DLL 的 C# 包装）
    └── QtCoreSyncHelper.cs  同步/流式命令发送适配层
```

### 层次关系

```
Program.cs
  └─> FkbDemoService          业务层
        ├─> QtCoreSyncHelper  协议适配层（同步 / 流式）
        │     └─> QtCoreStaticClient   SDK 静态客户端
        │           └─> QuantumCoreClient (P/Invoke)
        │                 └─> quantum-sdk-1.0.10.dll  Native 层
        └─> BizConcurrentDict  并发状态管理（JobId → TCS 映射）
```

### 调用链（Send 流式请求）

```
Program.cs: service.Send(query)
  └─> FkbDemoService.Send()
        1. TryActivateQira()          写注册表唤醒 Qira 进程
        2. 构造请求 JSON              handler / query / locale
        3. _streamHelper.SendCommandStream("query", sessionId, json)
              └─> QtCoreStaticClient.SendCommand()
                    └─> quantum_send_command() [P/Invoke]
                          └─ 返回 jobId
        4. 缓存 _activeJobId = jobId

--- 异步回调（Native SDK 内部线程）---

quantum-sdk → ResultDelegate(outputDataPtr)
  └─> QtCoreStaticClient.OnQTCoreResultReceived(jobId, status, data)
        └─> QTCoreResultReceivedEvent.Invoke()
              └─> FkbDemoService.OnResultReceived(jobId, status, data)
                    ├─ 解析 chunk JSON: { "type":"text", "response":"..." }
                    └─> OnChunk?.Invoke(text, isDone)
                          └─> Program.cs: Console.Write(text)
```

---

## 接入 FKB 的修改清单

当拿到 FKB 接口文档后，按以下顺序替换：

### 1. 添加 FKB 命令常量 — `Core/QTCoreBase.cs`

```csharp
public class QTCoreAPIs
{
    // TODO-FKB: 将实际命令名填入
    public const string FkbAdd    = "add_knowledge";     // 示例
    public const string FkbSearch = "search_knowledge";  // 示例
}

public class QTBrainHandler
{
    // TODO-FKB: 确认 FKB handler 名称
    public const string Fkb_Brain = "fkb";  // 示例
}
```

### 2. 替换请求 JSON 体 — `FkbDemoService.cs: Send()`

```csharp
// TODO-FKB [1/3]: 将 requestObj 替换为 FKB 格式
var requestObj = new
{
    handler   = QTBrainHandler.Fkb_Brain,    // [2/3] handler 名称
    operation = "search",                    // FKB 操作类型
    query     = query,
    // ...其他 FKB 参数
};

// TODO-FKB [3/3]: 替换命令名
var result = _streamHelper.SendCommandStream(QTCoreAPIs.FkbSearch, _sessionId, json, blobs);
```

### 3. 确认返回数据格式（如需）— `FkbDemoService.cs: ParseChunkText()`

若 FKB 返回格式与 `{ "type":"text", "response":"..." }` 不同，修改此方法的解析逻辑。

---

## 与原 QiraService 的主要差异

| 特性 | 原 QiraService | FkbDemoService |
|------|---------------|----------------|
| UI 线程分发 | `DispatcherQueue.TryEnqueue()` | 直接调用（无 UI 线程） |
| 日志 | `LogsHelper.Instance.DebugWrite()` | `Console.WriteLine()` |
| Azure OpenAI 降级 | 支持 | 已移除 |
| 图片查询 (QueryImageAsync) | 支持 | 已移除（保留图片 blob 传输） |
| FKB 命令 | 不含 | TODO-FKB 标注占位 |

---

## 注意事项

- **DLL 架构**：`quantum-sdk-1.0.10.dll` 为 x64，项目已配置 `<PlatformTarget>x64</PlatformTarget>`，不可在 x86 或 AnyCPU 模式下运行。
- **Session 复用**：`FkbDemoService` 实例持有一个 Session，重复调用 `Send()` 会复用同一 Session，符合原 QiraService 行为。
- **竞态保护**：Native SDK 回调可能比 `TryAddJobId` 先到达，`OnResultReceived` 内有 150ms 延迟重试，属正常设计。
