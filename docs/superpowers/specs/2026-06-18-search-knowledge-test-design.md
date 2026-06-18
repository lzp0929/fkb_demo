# search_knowledge 测试方案设计

**日期**：2026-06-18  
**范围**：`SearchKnowledgeAsync` / CLI `knowledge-search` 命令的多维度测试覆盖  
**测试重心**：接口由外部团队提供，核心目标是验证语义搜索质量（B 类）；参数传递和连通性（A 类）作为基础保障。  
**时间过滤参数**（`eventTimeFrom/To`、`storageTimeFrom/To`）本期跳过，留待后续迭代。

---

## 整体结构

```
FkbDemo/
├── FkbDemo.csproj                         （现有主项目）
├── FkbDemo.UnitTests/
│   ├── FkbDemo.UnitTests.csproj           xUnit + NSubstitute，无 Qira 依赖，始终可运行
│   ├── SearchKnowledgeParamTests.cs       FkbDemoService 参数构造 & 校验
│   └── CliDispatchTests.cs                Program.cs CLI 解析 & 分派
└── FkbDemo.IntegrationTests/
    ├── FkbDemo.IntegrationTests.csproj    xUnit + NSubstitute，需要 Qira 进程运行
    ├── Fixtures/
    │   └── QiraSessionFixture.cs          IAsyncLifetime：初始化 Session + seed 数据 + 轮询等待
    ├── TestAssets/
    │   └── qira-arch.pdf                  3 段独立内容，含固定 token QIRA_ARCH_TEST_DOC_V1
    ├── SearchKnowledgeConnectivityTests.cs  A 类：连通性 & topK 基础验证
    ├── SearchKnowledgeSemanticTests.cs      B 类：语义质量 & 排序验证（核心）
    └── SearchKnowledgeDocumentTests.cs      document chunk 召回验证
```

### 测试维度映射

| 维度 | 类别 | 覆盖位置 |
|------|------|---------|
| 参数校验（空 query 抛异常） | 单元 | SearchKnowledgeParamTests |
| 参数构造 & request JSON 字段 | 单元 | SearchKnowledgeParamTests |
| CLI 分派（命令路由 & 参数解析） | 单元 | CliDispatchTests |
| 接口连通 & 基础召回（A 类） | 集成 | SearchKnowledgeConnectivityTests |
| topK 截断控制 | 集成 | ConnectivityTests + SemanticTests |
| 语义相关性：相关项排在噪声之上（B 类） | 集成 | SearchKnowledgeSemanticTests |
| 噪声过滤：不相关项不进入 topK 结果 | 集成 | SearchKnowledgeSemanticTests |
| 全相关项在足够大 topK 时全部召回 | 集成 | SearchKnowledgeSemanticTests |
| document chunk 召回 | 集成 | SearchKnowledgeDocumentTests |
| 空结果 / 无匹配 | 集成 | ConnectivityTests |
| Session 未初始化时报错 | 单元 | SearchKnowledgeParamTests |

---

## 单元测试详细设计

### 依赖

```xml
<PackageReference Include="xunit" Version="2.*" />
<PackageReference Include="NSubstitute" Version="5.*" />
<PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.*" />
<PackageReference Include="xunit.runner.visualstudio" Version="2.*" />
```

### 所需改动：Program.cs — 提取 CliDispatcher

```csharp
internal static class CliDispatcher
{
    internal static Task<string?> DispatchAsync(IFkbClient service, string[] args) { ... }
}
```

主项目同时需要添加：

```csharp
[assembly: InternalsVisibleTo("FkbDemo.UnitTests")]
```

### 所需改动：QtCoreSyncHelper — 抽出 IQtCoreSyncHelper 接口

**可观察点**：fake 捕获传入的 `command` 和 `json` 字符串，测试反序列化后断言：

```csharp
var req = JsonSerializer.Deserialize<JsonElement>(capturedJson);
Assert.Equal("execute_tool",     req.GetProperty("action").GetString());
Assert.Equal("search_knowledge", req.GetProperty("toolName").GetString());
Assert.Equal("hello",            req.GetProperty("parameters").GetProperty("query").GetString());
Assert.Equal(5,                  req.GetProperty("parameters").GetProperty("memoriesTopK").GetInt32());
```

注意：`ExecuteToolAsync` 是 private，不在测试边界内；观察的是最终送往 SDK 的 command + JSON。

### SearchKnowledgeParamTests.cs

| 测试用例 | 验证点 |
|---------|--------|
| `Query_Empty_ThrowsArgumentException` | `query` 为空/空白时抛 `ArgumentException`，在请求发出前 |
| `Query_Valid_RequestContainsCorrectAction` | 捕获 JSON → `action == "execute_tool"`，`toolName == "search_knowledge"` |
| `Query_Valid_RequestContainsQuery` | 捕获 JSON → `parameters.query` 值与入参一致 |
| `MemoriesTopK_Set_IncludedInRequest` | 传入 `memoriesTopK=5` → `parameters.memoriesTopK == 5` |
| `ChunksDocumentsTopK_Set_IncludedInRequest` | 同上，`parameters.chunksDocumentsTopK` |
| `TopKParams_Null_NotIncludedInRequest` | 不传 topK → 捕获 JSON 中 `parameters` 不含这两个字段 |
| `SessionNotInitialized_ThrowsInvalidOperationException` | `_sessionId` 为空时调用抛 `InvalidOperationException` |

### CliDispatchTests.cs

| 测试用例 | 验证点 |
|---------|--------|
| `KnowledgeSearch_OnlyQuery_CallsWithNullTopK` | `args=["knowledge-search","hello"]` → `SearchKnowledgeAsync("hello", null, null)` |
| `KnowledgeSearch_WithTopK_ParsedCorrectly` | `args=["knowledge-search","q","3","5"]` → `memoriesTopK=3, chunksDocumentsTopK=5` |
| `KnowledgeSearch_MissingQuery_Throws` | `args=["knowledge-search"]` → `ArgumentException("Missing required argument: query")` |
| `UnknownCommand_Throws` | `args=["bad-cmd"]` → `ArgumentException("Unknown command")` |

---

## 集成测试详细设计

### 测试数据设计

**设计原则**：

- 语义排序测试必须有噪声数据；只有相关项时排序无法证伪
- seed 数量 > 被测最大 topK，才能证明截断生效
- 唯一 token 隔离，防止真实 Qira 历史数据污染测试结果

**Memory 数据（共 8 条）**：

| 类型 | 数量 | 内容模板 |
|------|------|---------|
| 高相关（含 token） | 3 条 | `"量子计算突破性实验进展 记录{A/B/C} {token}"` |
| 噪声（同领域，无 token） | 5 条 | `"今天参加了产品设计评审会议"`、`"本周健身打卡记录"`、`"阅读了一篇关于机器学习的论文"`、`"团队 Q3 目标复盘`"、`"晚饭做了番茄炒蛋"` |

噪声条目涵盖工作、生活、学习等不同语义域，确保语义模型的过滤能力得到真实检验。

**Document 数据（1 个 PDF）**：

| 类型 | 内容 |
|------|------|
| 3 段独立内容 | 第 1 段：`Qira 架构概述 QIRA_ARCH_TEST_DOC_V1 ...`（约 300 字）|
|  | 第 2 段：`组件设计 QIRA_ARCH_TEST_DOC_V1 ...`（约 300 字）|
|  | 第 3 段：`部署方案 QIRA_ARCH_TEST_DOC_V1 ...`（约 300 字）|

文档 token 固定写死，不需每次动态生成。

### QiraSessionFixture.cs — 共享 Session + Seed 数据

```csharp
[CollectionDefinition("QiraSession")]
public class QiraSessionCollection : ICollectionFixture<QiraSessionFixture> { }

public class QiraSessionFixture : IAsyncLifetime
{
    public FkbDemoService Service { get; private set; } = null!;
    public string Token { get; private set; } = string.Empty;
    public const string DocToken = "QIRA_ARCH_TEST_DOC_V1";
    public const int HighRelevanceCount = 3;

    public async Task InitializeAsync()
    {
        Token = $"FKB_E2E_{DateTime.UtcNow:yyyyMMdd}_{Guid.NewGuid():N}"[..28];

        Service = new FkbDemoService();
        await Service.InitializeAsync(TimeSpan.FromSeconds(30));

        // 高相关 memory（3 条，含 token）
        await Service.AddMemoryTextAsync($"量子计算突破性实验进展 记录A {Token}");
        await Service.AddMemoryTextAsync($"量子计算突破性实验进展 记录B {Token}");
        await Service.AddMemoryTextAsync($"量子计算突破性实验进展 记录C {Token}");

        // 噪声 memory（5 条，无 token，不同语义域）
        await Service.AddMemoryTextAsync("今天参加了产品设计评审会议，讨论了新功能优先级");
        await Service.AddMemoryTextAsync("本周健身打卡记录，完成了三次力量训练");
        await Service.AddMemoryTextAsync("阅读了一篇关于机器学习优化算法的论文");
        await Service.AddMemoryTextAsync("团队 Q3 目标复盘，整体完成度 85%");
        await Service.AddMemoryTextAsync("晚饭做了番茄炒蛋，味道不错");

        // document
        var pdfPath = Path.Combine(AppContext.BaseDirectory, "TestAssets", "qira-arch.pdf");
        await Service.AddDocumentPdfAsync(pdfPath);

        // 轮询等待 memory 索引写入（最多 60s，8 条数据比 3 条需要更长时间）
        await WaitForIndexAsync(Token, TimeSpan.FromSeconds(60));
    }

    private async Task WaitForIndexAsync(string token, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var r = await Service.SearchKnowledgeAsync(token);
            if (!string.IsNullOrEmpty(r) && r.Contains(token)) return;
            await Task.Delay(1000);
        }
        throw new TimeoutException($"FKB index did not contain token '{token}' within {timeout}");
    }

    public Task DisposeAsync() => Task.CompletedTask;
}
```

**TestAssets/qira-arch.pdf** 配置 `CopyToOutputDirectory`：

```xml
<None Include="TestAssets\qira-arch.pdf">
  <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory>
</None>
```

测试中路径统一用 `Path.Combine(AppContext.BaseDirectory, "TestAssets", "qira-arch.pdf")`。

### A 类：SearchKnowledgeConnectivityTests.cs（基础连通性）

```csharp
[Collection("QiraSession")]
public class SearchKnowledgeConnectivityTests(QiraSessionFixture fixture) { ... }
```

| 测试用例 | 验证点 |
|---------|--------|
| `Query_MatchesToken_ReturnsNonNull` | 搜索 token → 返回非 null、非空字符串 |
| `Query_NoMatch_ReturnsEmptyOrNull` | 搜索随机不存在 token → 返回空结果或空列表 |
| `MemoriesTopK_One_LimitsResults` | `memoriesTopK=1` → 结果条数 ≤ 1（seed 8 条，截断可证伪） |

### B 类：SearchKnowledgeSemanticTests.cs（语义质量 — 核心）

```csharp
[Collection("QiraSession")]
public class SearchKnowledgeSemanticTests(QiraSessionFixture fixture) { ... }
```

| 测试用例 | 验证点 | 失败含义 |
|---------|--------|---------|
| `TopK1_ReturnsHighRelevanceItem` | `memoriesTopK=1` → 返回条目包含 token（8 条中最相关的是含 token 的） | 语义排序未工作，噪声排到了前面 |
| `TopK3_ReturnsAllHighRelevanceItems` | `memoriesTopK=3` → 返回 3 条且全部包含 token | topK=3 时高相关项未全部召回 |
| `TopK3_ExcludesNoiseItems` | `memoriesTopK=3` → 返回条目中不含任何噪声文本关键词（"番茄炒蛋"、"健身打卡"等） | 噪声条目排入了相关结果 |
| `TopK5_HighRelevanceRankedAboveNoise` | `memoriesTopK=5` → 解析返回顺序，前 3 条全部含 token | 相关项未排在噪声之前 |
| `Query_Semantic_NotKeywordOnly` | 用语义同义词搜索（不含 token，但语义相近，如"核聚变能量实验"）→ 返回含 token 条目 | 接口退化为关键词匹配，语义能力失效 |

> `Query_Semantic_NotKeywordOnly` 是最有价值的 B 类用例：用不含 token 的语义相近词搜索，如果返回含 token 的高相关条目，才能证明接口在做真正的语义检索而非关键词匹配。同义词选择需根据实际 seed 文本设计。

### SearchKnowledgeDocumentTests.cs（document chunk 召回）

```csharp
[Collection("QiraSession")]
public class SearchKnowledgeDocumentTests(QiraSessionFixture fixture) { ... }
```

| 测试用例 | 验证点 |
|---------|--------|
| `Query_MatchesDocToken_ReturnsNonNull` | 搜索 `DocToken` → 返回非 null 结果 |
| `ChunksDocumentsTopK_One_LimitsChunks` | `chunksDocumentsTopK=1` → chunk 条目 ≤ 1（PDF 3 段可证明截断） |
| `BothTopK_One_EachTypeRespected` | `memoriesTopK=1, chunksDocumentsTopK=1` → 两类各不超限 |
| `MemoriesTopK_Zero_ExcludesMemories` | `memoriesTopK=0` → 结果中不含 memory 类型条目（待实际调用确认后台是否支持） |

---

## 运行方式

```bash
# 单元测试（无需 Qira）
dotnet test FkbDemo.UnitTests/

# 集成测试（需要 Qira 进程运行）
dotnet test FkbDemo.IntegrationTests/
```

---

## 结果断言策略

- **A 类**：非 null / 非空，条数 ≤ topK，验证连通性和参数生效
- **B 类**：检查返回条目是否含 token、噪声词是否出现，验证语义排序质量；不断言分数或精确排名数值，避免与模型版本强绑定
- 返回 JSON 的条目字段名待首次实际调用后确认，再补充具体解析逻辑

---

## 遗留项

- `IQtCoreSyncHelper` 接口需新增（当前 `QtCoreSyncHelper` 是具体类）
- `Program.cs` 命令分派逻辑需提取为 `CliDispatcher` 内部类，并添加 `InternalsVisibleTo`
- `TestAssets/qira-arch.pdf` 需准备（3 段内容，含 `QIRA_ARCH_TEST_DOC_V1`）
- B 类 `Query_Semantic_NotKeywordOnly` 的同义词 query 需根据实际 seed 文本确定
- `MemoriesTopK_Zero_ExcludesMemories` 行为需实际调用后确认后台是否支持
- 时间过滤参数（`eventTimeFrom/To`、`storageTimeFrom/To`）测试留待后续迭代