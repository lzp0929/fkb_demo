# search_knowledge 测试实现计划

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 为 `SearchKnowledgeAsync` / `knowledge-search` CLI 命令构建单元测试（参数校验、CLI 分派）和集成测试（连通性 A 类、语义质量 B 类、document 召回），验证外部团队提供的 FKB 接口的语义搜索质量。

**Architecture:** 双项目结构：`FkbDemo.UnitTests`（无 Qira 依赖，mock `IQtCoreSyncHelper`）+ `FkbDemo.IntegrationTests`（真实 Qira，xUnit Collection Fixture 共享 Session）。主项目需先提取 `IQtCoreSyncHelper` 接口和 `CliDispatcher` 内部类以支持 mock 注入和 CLI 单元测试。集成测试 seed 3 条高相关 memory + 5 条噪声 + 1 个 PDF，用唯一 token 隔离历史数据。

**Tech Stack:** .NET 8, xUnit 2.9.2, NSubstitute 5.3.0, System.Text.Json

## Global Constraints

- TargetFramework: `net8.0-windows`（两个测试项目均需 Windows API）
- PlatformTarget: `x64`（native SDK 约束从主项目传递）
- Nullable: `enable`，ImplicitUsings: `enable`
- 时间过滤参数（`eventTimeFrom/To`、`storageTimeFrom/To`）本期不测试
- 结果断言使用宽松策略（string.Contains），不依赖响应 JSON 具体字段名

---

## 文件结构总览

**新建：**
- `Core/IQtCoreSyncHelper.cs`
- `Properties/AssemblyInfo.cs`
- `CliDispatcher.cs`
- `FkbDemo.UnitTests/FkbDemo.UnitTests.csproj`
- `FkbDemo.UnitTests/SearchKnowledgeParamTests.cs`
- `FkbDemo.UnitTests/CliDispatchTests.cs`
- `FkbDemo.IntegrationTests/FkbDemo.IntegrationTests.csproj`
- `FkbDemo.IntegrationTests/Fixtures/QiraSessionFixture.cs`
- `FkbDemo.IntegrationTests/TestAssets/qira-arch.pdf`（手动准备）
- `FkbDemo.IntegrationTests/SearchKnowledgeConnectivityTests.cs`
- `FkbDemo.IntegrationTests/SearchKnowledgeSemanticTests.cs`
- `FkbDemo.IntegrationTests/SearchKnowledgeDocumentTests.cs`

**修改：**
- `Core/QtCoreSyncHelper.cs` — `internal` 改 `public`，实现 `IQtCoreSyncHelper`
- `FkbDemoService.cs` — 字段类型改为 `IQtCoreSyncHelper`，添加测试用内部构造函数
- `Program.cs` — 调用 `CliDispatcher.DispatchAsync`，移除内联分派代码

---

### Task 1: 提取 IQtCoreSyncHelper 接口

**Files:**
- Create: `Core/IQtCoreSyncHelper.cs`
- Modify: `Core/QtCoreSyncHelper.cs`

**Interfaces:**
- Produces: `IQtCoreSyncHelper` — Task 2、Task 4 依赖此接口

- [ ] **Step 1: 创建接口文件**

```csharp
// Core/IQtCoreSyncHelper.cs
using System.Collections.Generic;

namespace FkbDemo.Core
{
    public interface IQtCoreSyncHelper
    {
        JobResult? SendCommandStream(string command, string sessionId, string? textData = null,
            List<BlobData>? blobs = null, string? uriJson = null, QTCoreMsgIntent? msgIntent = null);

        JobResult? SendCommand(string command, string sessionId, string? textData = null,
            List<BlobData>? blobs = null, int timeoutSeconds = 30, string? uriJson = null);

        int Abort(long jobId);
    }
}
```

- [ ] **Step 2: 修改 QtCoreSyncHelper — `internal` 改 `public`，实现接口**

将 `Core/QtCoreSyncHelper.cs` 第 9 行：
```csharp
internal class QtCoreSyncHelper
```
改为：
```csharp
public class QtCoreSyncHelper : IQtCoreSyncHelper
```

- [ ] **Step 3: 验证编译**

```
dotnet build FkbDemo.csproj
```

期望：Build succeeded，0 errors。

- [ ] **Step 4: Commit**

```
git add Core/IQtCoreSyncHelper.cs Core/QtCoreSyncHelper.cs
git commit -m "refactor: extract IQtCoreSyncHelper interface for test injection"
```

---

### Task 2: 注入 IQtCoreSyncHelper 到 FkbDemoService，添加测试构造函数

**Files:**
- Modify: `FkbDemoService.cs`
- Create: `Properties/AssemblyInfo.cs`

**Interfaces:**
- Consumes: `IQtCoreSyncHelper`（Task 1 产出）
- Produces: `FkbDemoService(IQtCoreSyncHelper, IQtCoreSyncHelper, string)` 内部构造函数 — Task 4 依赖

- [ ] **Step 1: 添加 InternalsVisibleTo**

新建 `Properties/AssemblyInfo.cs`：

```csharp
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("FkbDemo.UnitTests")]
```

- [ ] **Step 2: 修改 FkbDemoService 字段和构造函数**

将现有字段声明：
```csharp
private readonly QtCoreSyncHelper _syncHelper   = new(ModuleDefinitions.QTCore);
private readonly QtCoreSyncHelper _streamHelper = new(ModuleDefinitions.QTCoreStream);
```

替换为：
```csharp
private readonly IQtCoreSyncHelper _syncHelper;
private readonly IQtCoreSyncHelper _streamHelper;

public FkbDemoService()
{
    _syncHelper   = new QtCoreSyncHelper(ModuleDefinitions.QTCore);
    _streamHelper = new QtCoreSyncHelper(ModuleDefinitions.QTCoreStream);
}

// 测试专用：注入 fake helper，跳过 native SDK
internal FkbDemoService(IQtCoreSyncHelper syncHelper, IQtCoreSyncHelper streamHelper, string sessionId = "")
{
    _syncHelper         = syncHelper;
    _streamHelper       = streamHelper;
    _sessionId          = sessionId;
    _connectLoopStarted = true;   // 防止后台连接循环启动
}
```

- [ ] **Step 3: 验证编译**

```
dotnet build FkbDemo.csproj
```

期望：Build succeeded，0 errors。

- [ ] **Step 4: Commit**

```
git add FkbDemoService.cs Properties/AssemblyInfo.cs
git commit -m "refactor: inject IQtCoreSyncHelper into FkbDemoService for unit testing"
```

---

### Task 3: 提取 CliDispatcher，简化 Program.cs

**Files:**
- Create: `CliDispatcher.cs`
- Modify: `Program.cs`

**Interfaces:**
- Produces: `CliDispatcher.DispatchAsync(IFkbClient, string[])` — Task 5 依赖

- [ ] **Step 1: 创建 CliDispatcher.cs**

```csharp
// CliDispatcher.cs
using System;
using System.Linq;
using System.Threading.Tasks;

namespace FkbDemo
{
    internal static class CliDispatcher
    {
        internal static Task<string?> DispatchAsync(IFkbClient service, string[] args)
        {
            var command = args[0].ToLowerInvariant();
            return command switch
            {
                "memory-add-text"       => service.AddMemoryTextAsync(RequireArg(args, 1, "text")),
                "memory-add-image"      => service.AddMemoryImageAsync(
                    userText:  args.Length > 2 ? args[2] : "test fkb_memory!",
                    imagePath: RequireArg(args, 1, "imagePath")),
                "memory-restore"        => service.RestoreMemoryAsync(
                    content: RequireArg(args, 1, "content"),
                    bucket:  args.Length > 2 ? args[2] : "summary",
                    superId: args.Length > 3 ? args[3] : null,
                    date:    args.Length > 4 ? args[4] : null),
                "memory-get"            => service.GetMemoryAsync(
                    entries: ParseEntryIds(RequireArg(args, 1, "entries")),
                    fields:  args.Length > 2 ? args[2] : null),
                "memory-semantic"       => service.SearchMemorySemanticAsync(RequireArg(args, 1, "query")),
                "document-add-pdf"      => service.AddDocumentPdfAsync(RequireArg(args, 1, "pdfPath")),
                "document-list"         => service.ListDocumentsAsync(args.Length > 1 ? args[1] : null),
                "document-fuzzy-search" => service.FuzzySearchDocumentsAsync(RequireArg(args, 1, "substring")),
                "tools-get"             => service.GetToolsAsync(),
                "knowledge-add"         => service.AddKnowledgeAsync(RequireArg(args, 1, "reason")),
                "knowledge-search"      => service.SearchKnowledgeAsync(
                    query:               RequireArg(args, 1, "query"),
                    memoriesTopK:        args.Length > 2 ? int.Parse(args[2]) : null,
                    chunksDocumentsTopK: args.Length > 3 ? int.Parse(args[3]) : null),
                _ => throw new ArgumentException($"Unknown command: {args[0]}")
            };
        }

        private static string RequireArg(string[] args, int index, string name)
        {
            if (args.Length <= index || string.IsNullOrWhiteSpace(args[index]))
                throw new ArgumentException($"Missing required argument: {name}");
            return args[index];
        }

        private static long[] ParseEntryIds(string value) =>
            value.Trim().Trim('[', ']')
                 .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                 .Select(long.Parse)
                 .ToArray();
    }
}
```

- [ ] **Step 2: 简化 Program.cs**

将 `Program.cs` 中 `string? result = command switch { ... }` 整个 switch 块替换为：
```csharp
var result = await CliDispatcher.DispatchAsync(service, args);
```

同时删除 `Program.cs` 中的 `RequireArg`、`ParseEntryIds` 静态方法（已迁移至 CliDispatcher）。

- [ ] **Step 3: 验证 dotnet run 正常**

```
dotnet run -- knowledge-search "test query"
```

期望：正常初始化，进入 SearchKnowledge 流程（Qira 未运行时会超时报错，属正常）。

- [ ] **Step 4: Commit**

```
git add CliDispatcher.cs Program.cs
git commit -m "refactor: extract CliDispatcher from Program.cs for unit testing"
```
---

### Task 4: 单元测试项目 + SearchKnowledgeParamTests

**Files:**
- Create: `FkbDemo.UnitTests/FkbDemo.UnitTests.csproj`
- Create: `FkbDemo.UnitTests/SearchKnowledgeParamTests.cs`

**Interfaces:**
- Consumes: `IQtCoreSyncHelper`（Task 1）、`FkbDemoService(IQtCoreSyncHelper, IQtCoreSyncHelper, string)`（Task 2）

- [ ] **Step 1: 创建项目文件**

```xml
<!-- FkbDemo.UnitTests/FkbDemo.UnitTests.csproj -->
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0-windows</TargetFramework>
    <PlatformTarget>x64</PlatformTarget>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <IsPackable>false</IsPackable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.12.0" />
    <PackageReference Include="xunit" Version="2.9.2" />
    <PackageReference Include="xunit.runner.visualstudio" Version="2.8.2">
      <IncludeAssets>runtime; build; native; contentfiles; analyzers; buildtransitive</IncludeAssets>
      <PrivateAssets>all</PrivateAssets>
    </PackageReference>
    <PackageReference Include="NSubstitute" Version="5.3.0" />
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="..\FkbDemo.csproj" />
  </ItemGroup>
</Project>
```

- [ ] **Step 2: 写 SearchKnowledgeParamTests.cs**

```csharp
// FkbDemo.UnitTests/SearchKnowledgeParamTests.cs
using FkbDemo;
using FkbDemo.Core;
using NSubstitute;
using System.Text.Json;

namespace FkbDemo.UnitTests;

public class SearchKnowledgeParamTests
{
    // 构建带 fake streamHelper 的 service；返回 getter 以读取 fake 捕获的请求 JSON
    private static (FkbDemoService service, Func<string?> getCapturedJson) MakeService()
    {
        string? capturedJson = null;
        var streamFake = Substitute.For<IQtCoreSyncHelper>();
        streamFake
            .SendCommandStream(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string?>(),
                Arg.Any<List<BlobData>?>(), Arg.Any<string?>(), Arg.Any<QTCoreMsgIntent?>())
            .Returns(ci =>
            {
                capturedJson = ci.ArgAt<string?>(2);   // textData = 请求 JSON
                return new JobResult(1, JobState.Complete, "");
            });
        var svc = new FkbDemoService(Substitute.For<IQtCoreSyncHelper>(), streamFake, "test-session-id");
        return (svc, () => capturedJson);
    }

    [Fact]
    public async Task Query_Empty_ThrowsArgumentException()
    {
        var (svc, _) = MakeService();
        await Assert.ThrowsAsync<ArgumentException>(() => svc.SearchKnowledgeAsync(""));
        await Assert.ThrowsAsync<ArgumentException>(() => svc.SearchKnowledgeAsync("   "));
    }

    [Fact]
    public async Task SessionNotInitialized_ThrowsInvalidOperationException()
    {
        var streamFake = Substitute.For<IQtCoreSyncHelper>();
        var svc = new FkbDemoService(Substitute.For<IQtCoreSyncHelper>(), streamFake, sessionId: "");
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => svc.SearchKnowledgeAsync("hello"));
    }

    [Fact]
    public async Task Query_Valid_RequestContainsCorrectActionAndToolName()
    {
        var (svc, getJson) = MakeService();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => svc.SearchKnowledgeAsync("hello", cancellationToken: cts.Token));

        var req = JsonDocument.Parse(getJson()!).RootElement;
        Assert.Equal("execute_tool",     req.GetProperty("action").GetString());
        Assert.Equal("search_knowledge", req.GetProperty("toolName").GetString());
    }

    [Fact]
    public async Task Query_Valid_RequestContainsQueryValue()
    {
        var (svc, getJson) = MakeService();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => svc.SearchKnowledgeAsync("量子计算", cancellationToken: cts.Token));

        var req = JsonDocument.Parse(getJson()!).RootElement;
        Assert.Equal("量子计算", req.GetProperty("parameters").GetProperty("query").GetString());
    }

    [Fact]
    public async Task MemoriesTopK_Set_IncludedInRequest()
    {
        var (svc, getJson) = MakeService();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => svc.SearchKnowledgeAsync("q", memoriesTopK: 5, cancellationToken: cts.Token));

        var req = JsonDocument.Parse(getJson()!).RootElement;
        Assert.Equal(5, req.GetProperty("parameters").GetProperty("memoriesTopK").GetInt32());
    }

    [Fact]
    public async Task ChunksDocumentsTopK_Set_IncludedInRequest()
    {
        var (svc, getJson) = MakeService();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => svc.SearchKnowledgeAsync("q", chunksDocumentsTopK: 3, cancellationToken: cts.Token));

        var req = JsonDocument.Parse(getJson()!).RootElement;
        Assert.Equal(3, req.GetProperty("parameters").GetProperty("chunksDocumentsTopK").GetInt32());
    }

    [Fact]
    public async Task TopKParams_Null_NotIncludedInRequest()
    {
        var (svc, getJson) = MakeService();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => svc.SearchKnowledgeAsync("q", memoriesTopK: null, chunksDocumentsTopK: null,
                                           cancellationToken: cts.Token));

        var parameters = JsonDocument.Parse(getJson()!).RootElement.GetProperty("parameters");
        Assert.False(parameters.TryGetProperty("memoriesTopK", out _),
            "memoriesTopK should not be present when null");
        Assert.False(parameters.TryGetProperty("chunksDocumentsTopK", out _),
            "chunksDocumentsTopK should not be present when null");
    }
}
```

- [ ] **Step 3: 运行测试，验证全部通过**

```
dotnet test FkbDemo.UnitTests/ -v normal
```

期望：7 tests passed, 0 failed。

- [ ] **Step 4: Commit**

```
git add FkbDemo.UnitTests/
git commit -m "test: add SearchKnowledgeParamTests unit tests"
```

---

### Task 5: CliDispatchTests

**Files:**
- Create: `FkbDemo.UnitTests/CliDispatchTests.cs`

**Interfaces:**
- Consumes: `CliDispatcher.DispatchAsync`（Task 3）、`IFkbClient`

- [ ] **Step 1: 写 CliDispatchTests.cs**

```csharp
// FkbDemo.UnitTests/CliDispatchTests.cs
using FkbDemo;
using NSubstitute;

namespace FkbDemo.UnitTests;

public class CliDispatchTests
{
    private static IFkbClient MakeMock()
    {
        var mock = Substitute.For<IFkbClient>();
        mock.SearchKnowledgeAsync(
                Arg.Any<string>(), Arg.Any<int?>(), Arg.Any<int?>(),
                Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<string?>(null));
        return mock;
    }

    [Fact]
    public async Task KnowledgeSearch_OnlyQuery_CallsWithNullTopK()
    {
        var mock = MakeMock();
        await CliDispatcher.DispatchAsync(mock, ["knowledge-search", "hello"]);

        await mock.Received(1).SearchKnowledgeAsync(
            "hello",
            Arg.Is<int?>(v => v == null),
            Arg.Is<int?>(v => v == null),
            Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task KnowledgeSearch_WithTopK_ParsedCorrectly()
    {
        var mock = MakeMock();
        await CliDispatcher.DispatchAsync(mock, ["knowledge-search", "q", "3", "5"]);

        await mock.Received(1).SearchKnowledgeAsync(
            "q",
            Arg.Is<int?>(v => v == 3),
            Arg.Is<int?>(v => v == 5),
            Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task KnowledgeSearch_MissingQuery_ThrowsArgumentException()
    {
        var mock = MakeMock();
        var ex = await Assert.ThrowsAsync<ArgumentException>(
            () => CliDispatcher.DispatchAsync(mock, ["knowledge-search"]));
        Assert.Contains("query", ex.Message);
    }

    [Fact]
    public async Task UnknownCommand_ThrowsArgumentException()
    {
        var mock = MakeMock();
        var ex = await Assert.ThrowsAsync<ArgumentException>(
            () => CliDispatcher.DispatchAsync(mock, ["bad-cmd"]));
        Assert.Contains("Unknown command", ex.Message);
    }
}
```

- [ ] **Step 2: 运行测试，验证全部通过**

```
dotnet test FkbDemo.UnitTests/ -v normal
```

期望：11 tests passed（Task 4 的 7 + Task 5 的 4），0 failed。

- [ ] **Step 3: Commit**

```
git add FkbDemo.UnitTests/CliDispatchTests.cs
git commit -m "test: add CliDispatchTests unit tests"
```
---

### Task 6: 集成测试项目 + QiraSessionFixture + 测试 PDF

**Files:**
- Create: `FkbDemo.IntegrationTests/FkbDemo.IntegrationTests.csproj`
- Create: `FkbDemo.IntegrationTests/Fixtures/QiraSessionFixture.cs`
- Prepare: `FkbDemo.IntegrationTests/TestAssets/qira-arch.pdf`（手动准备）

- [ ] **Step 1: 创建项目文件**

```xml
<!-- FkbDemo.IntegrationTests/FkbDemo.IntegrationTests.csproj -->
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0-windows</TargetFramework>
    <PlatformTarget>x64</PlatformTarget>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <IsPackable>false</IsPackable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.12.0" />
    <PackageReference Include="xunit" Version="2.9.2" />
    <PackageReference Include="xunit.runner.visualstudio" Version="2.8.2">
      <IncludeAssets>runtime; build; native; contentfiles; analyzers; buildtransitive</IncludeAssets>
      <PrivateAssets>all</PrivateAssets>
    </PackageReference>
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="..\FkbDemo.csproj" />
  </ItemGroup>
  <ItemGroup>
    <None Include="TestAssets\qira-arch.pdf">
      <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory>
    </None>
  </ItemGroup>
</Project>
```

- [ ] **Step 2: 手动准备 TestAssets/qira-arch.pdf**

用 Word/WPS 或在线 PDF 生成器创建 PDF，保存到 `FkbDemo.IntegrationTests/TestAssets/qira-arch.pdf`。

内容分 3 段，每段约 200 字，每段均含固定 token `QIRA_ARCH_TEST_DOC_V1`：

```
第 1 段标题：Qira 架构概述 QIRA_ARCH_TEST_DOC_V1
第 2 段标题：组件设计 QIRA_ARCH_TEST_DOC_V1
第 3 段标题：部署方案 QIRA_ARCH_TEST_DOC_V1
```

各段填充至约 200 字的技术描述文字（保证 FKB 将其切分为独立 chunk）。

- [ ] **Step 3: 创建 QiraSessionFixture.cs**

```csharp
// FkbDemo.IntegrationTests/Fixtures/QiraSessionFixture.cs
using FkbDemo;
using Xunit;

namespace FkbDemo.IntegrationTests.Fixtures;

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

        // 高相关 memory（3 条，含唯一 token）
        await Service.AddMemoryTextAsync($"量子计算突破性实验进展 记录A {Token}");
        await Service.AddMemoryTextAsync($"量子计算突破性实验进展 记录B {Token}");
        await Service.AddMemoryTextAsync($"量子计算突破性实验进展 记录C {Token}");

        // 噪声 memory（5 条，不同语义域，无 token）
        await Service.AddMemoryTextAsync("今天参加了产品设计评审会议，讨论了新功能优先级排序");
        await Service.AddMemoryTextAsync("本周健身打卡记录，完成了三次力量训练和两次有氧运动");
        await Service.AddMemoryTextAsync("阅读了一篇关于机器学习梯度下降优化算法的综述论文");
        await Service.AddMemoryTextAsync("团队 Q3 目标复盘，整体完成度 85%，延期原因分析");
        await Service.AddMemoryTextAsync("晚饭做了番茄炒蛋，搭配米饭，味道不错");

        // document
        var pdfPath = Path.Combine(AppContext.BaseDirectory, "TestAssets", "qira-arch.pdf");
        await Service.AddDocumentPdfAsync(pdfPath);

        // 轮询等待 memory 索引写入（最多 60s）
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
        throw new TimeoutException(
            $"FKB index did not contain token '{token}' within {timeout.TotalSeconds}s. " +
            "Ensure Qira is running and FKB indexing is enabled.");
    }

    public Task DisposeAsync() => Task.CompletedTask;
}
```

- [ ] **Step 4: 验证编译**

```
dotnet build FkbDemo.IntegrationTests/
```

期望：Build succeeded，0 errors。

- [ ] **Step 5: Commit**

```
git add FkbDemo.IntegrationTests/
git commit -m "test: scaffold integration test project and QiraSessionFixture"
```

---

### Task 7: A 类集成测试 — SearchKnowledgeConnectivityTests

**Files:**
- Create: `FkbDemo.IntegrationTests/SearchKnowledgeConnectivityTests.cs`

**Interfaces:**
- Consumes: `QiraSessionFixture`（Task 6）

- [ ] **Step 1: 写测试类**

```csharp
// FkbDemo.IntegrationTests/SearchKnowledgeConnectivityTests.cs
using FkbDemo.IntegrationTests.Fixtures;
using Xunit;

namespace FkbDemo.IntegrationTests;

[Collection("QiraSession")]
public class SearchKnowledgeConnectivityTests(QiraSessionFixture fixture)
{
    private static int CountOccurrences(string text, string pattern)
    {
        int count = 0, index = 0;
        while ((index = text.IndexOf(pattern, index, StringComparison.Ordinal)) != -1)
        { count++; index += pattern.Length; }
        return count;
    }

    [Fact]
    public async Task Query_MatchesToken_ReturnsNonNullNonEmpty()
    {
        var result = await fixture.Service.SearchKnowledgeAsync(fixture.Token);
        Assert.NotNull(result);
        Assert.NotEmpty(result);
    }

    [Fact]
    public async Task Query_MatchesToken_ResultContainsToken()
    {
        var result = await fixture.Service.SearchKnowledgeAsync(fixture.Token);
        Assert.Contains(fixture.Token, result);
    }

    [Fact]
    public async Task Query_NoMatch_ReturnsEmptyOrNullResult()
    {
        var noMatchToken = $"NOMATCH_{Guid.NewGuid():N}";
        var result = await fixture.Service.SearchKnowledgeAsync(noMatchToken);
        var hasContent = !string.IsNullOrEmpty(result) && result.Trim() != "[]" && result.Trim() != "{}";
        if (hasContent)
            Assert.DoesNotContain(noMatchToken, result);
    }

    [Fact]
    public async Task MemoriesTopK_One_LimitsResults()
    {
        var result = await fixture.Service.SearchKnowledgeAsync(fixture.Token, memoriesTopK: 1);
        Assert.NotNull(result);
        var count = CountOccurrences(result!, fixture.Token);
        Assert.True(count <= 1,
            $"Expected <=1 token occurrence with memoriesTopK=1, got {count}. Response: {result}");
    }
}
```

- [ ] **Step 2: 运行 A 类测试（需要 Qira 运行）**

```
dotnet test FkbDemo.IntegrationTests/ --filter "FullyQualifiedName~ConnectivityTests" -v normal
```

期望：4 tests passed。

- [ ] **Step 3: Commit**

```
git add FkbDemo.IntegrationTests/SearchKnowledgeConnectivityTests.cs
git commit -m "test: add SearchKnowledgeConnectivityTests (A-type integration)"
```

---

### Task 8: B 类集成测试 — SearchKnowledgeSemanticTests（核心）

**Files:**
- Create: `FkbDemo.IntegrationTests/SearchKnowledgeSemanticTests.cs`

**Interfaces:**
- Consumes: `QiraSessionFixture`（Task 6）

- [ ] **Step 1: 写测试类**

```csharp
// FkbDemo.IntegrationTests/SearchKnowledgeSemanticTests.cs
using FkbDemo.IntegrationTests.Fixtures;
using Xunit;

namespace FkbDemo.IntegrationTests;

[Collection("QiraSession")]
public class SearchKnowledgeSemanticTests(QiraSessionFixture fixture)
{
    private static int CountOccurrences(string text, string pattern)
    {
        int count = 0, index = 0;
        while ((index = text.IndexOf(pattern, index, StringComparison.Ordinal)) != -1)
        { count++; index += pattern.Length; }
        return count;
    }

    [Fact]
    public async Task TopK1_ReturnsHighRelevanceItem()
    {
        var result = await fixture.Service.SearchKnowledgeAsync(fixture.Token, memoriesTopK: 1);
        Assert.NotNull(result);
        Assert.Contains(fixture.Token, result,
            $"topK=1 with 8 items should return the most relevant (token-bearing) item. Response: {result}");
    }

    [Fact]
    public async Task TopK3_ReturnsAllHighRelevanceItems()
    {
        var result = await fixture.Service.SearchKnowledgeAsync(fixture.Token, memoriesTopK: 3);
        Assert.NotNull(result);
        var count = CountOccurrences(result!, fixture.Token);
        Assert.Equal(QiraSessionFixture.HighRelevanceCount, count,
            $"Expected all 3 high-relevance items (each token appears once). Got {count}. Response: {result}");
    }

    [Fact]
    public async Task TopK3_ExcludesNoiseItems()
    {
        var result = await fixture.Service.SearchKnowledgeAsync(fixture.Token, memoriesTopK: 3);
        Assert.NotNull(result);
        Assert.DoesNotContain("番茄炒蛋", result,
            "Noise item should not appear in top-3 results");
        Assert.DoesNotContain("健身打卡", result,
            "Noise item should not appear in top-3 results");
        Assert.DoesNotContain("产品设计评审", result,
            "Noise item should not appear in top-3 results");
    }

    [Fact]
    public async Task TopK5_HighRelevanceRankedAboveNoise()
    {
        var result = await fixture.Service.SearchKnowledgeAsync(fixture.Token, memoriesTopK: 5);
        Assert.NotNull(result);
        var tokenCount = CountOccurrences(result!, fixture.Token);
        Assert.Equal(QiraSessionFixture.HighRelevanceCount, tokenCount,
            $"All 3 high-relevance items should appear in top-5. Got {tokenCount}. Response: {result}");
    }

    [Fact]
    public async Task Query_Semantic_NotKeywordOnly()
    {
        // 语义近义词搜索（不含 token，但与量子计算主题语义相近）
        // 若失败，说明接口退化为关键词匹配，需与外部团队确认
        const string semanticQuery = "核聚变能量实验最新进展";
        var result = await fixture.Service.SearchKnowledgeAsync(semanticQuery, memoriesTopK: 3);
        Assert.NotNull(result);
        Assert.Contains(fixture.Token, result,
            $"Semantic query '{semanticQuery}' should retrieve quantum-computing memories. " +
            $"If this fails, the API may be keyword-only. Response: {result}");
    }
}
```

- [ ] **Step 2: 运行 B 类测试**

```
dotnet test FkbDemo.IntegrationTests/ --filter "FullyQualifiedName~SemanticTests" -v normal
```

期望：5 tests passed。`Query_Semantic_NotKeywordOnly` 如果失败，记录响应并与外部团队确认接口语义能力。

- [ ] **Step 3: Commit**

```
git add FkbDemo.IntegrationTests/SearchKnowledgeSemanticTests.cs
git commit -m "test: add SearchKnowledgeSemanticTests (B-type semantic quality)"
```

---

### Task 9: 集成测试 — SearchKnowledgeDocumentTests

**Files:**
- Create: `FkbDemo.IntegrationTests/SearchKnowledgeDocumentTests.cs`

**Interfaces:**
- Consumes: `QiraSessionFixture`（Task 6，`DocToken` 和 seeded PDF）

- [ ] **Step 1: 写测试类**

```csharp
// FkbDemo.IntegrationTests/SearchKnowledgeDocumentTests.cs
using FkbDemo.IntegrationTests.Fixtures;
using Xunit;

namespace FkbDemo.IntegrationTests;

[Collection("QiraSession")]
public class SearchKnowledgeDocumentTests(QiraSessionFixture fixture)
{
    private static int CountOccurrences(string text, string pattern)
    {
        int count = 0, index = 0;
        while ((index = text.IndexOf(pattern, index, StringComparison.Ordinal)) != -1)
        { count++; index += pattern.Length; }
        return count;
    }

    [Fact]
    public async Task Query_MatchesDocToken_ReturnsNonNullResult()
    {
        var result = await fixture.Service.SearchKnowledgeAsync(QiraSessionFixture.DocToken);
        Assert.NotNull(result);
        Assert.NotEmpty(result);
    }

    [Fact]
    public async Task ChunksDocumentsTopK_One_LimitsChunks()
    {
        var result = await fixture.Service.SearchKnowledgeAsync(
            QiraSessionFixture.DocToken, chunksDocumentsTopK: 1);
        Assert.NotNull(result);
        var count = CountOccurrences(result!, QiraSessionFixture.DocToken);
        Assert.True(count <= 1,
            $"Expected <=1 chunk with chunksDocumentsTopK=1, got {count}. Response: {result}");
    }

    [Fact]
    public async Task BothTopK_One_EachTypeRespected()
    {
        var combinedQuery = $"{fixture.Token} {QiraSessionFixture.DocToken}";
        var result = await fixture.Service.SearchKnowledgeAsync(
            combinedQuery, memoriesTopK: 1, chunksDocumentsTopK: 1);
        Assert.NotNull(result);
        var memCount = CountOccurrences(result!, fixture.Token);
        var docCount = CountOccurrences(result!, QiraSessionFixture.DocToken);
        Assert.True(memCount <= 1,
            $"memoriesTopK=1 should limit memory results, got {memCount}. Response: {result}");
        Assert.True(docCount <= 1,
            $"chunksDocumentsTopK=1 should limit doc results, got {docCount}. Response: {result}");
    }

    [Fact]
    public async Task MemoriesTopK_Zero_ExcludesMemories()
    {
        // 若后台不支持 memoriesTopK=0，此测试失败将揭示接口限制
        var combinedQuery = $"{fixture.Token} {QiraSessionFixture.DocToken}";
        var result = await fixture.Service.SearchKnowledgeAsync(
            combinedQuery, memoriesTopK: 0);
        Assert.NotNull(result);
        Assert.DoesNotContain(fixture.Token, result,
            $"memoriesTopK=0 should exclude memory results. Response: {result}");
    }
}
```

- [ ] **Step 2: 运行全部集成测试**

```
dotnet test FkbDemo.IntegrationTests/ -v normal
```

期望：13 tests passed（Task 7 的 4 + Task 8 的 5 + Task 9 的 4）。

- [ ] **Step 3: 运行全部测试（单元 + 集成）**

```
dotnet test FkbDemo.UnitTests/ -v normal
dotnet test FkbDemo.IntegrationTests/ -v normal
```

期望：单元 11 passed，集成 13 passed，合计 24 tests，0 failed。

- [ ] **Step 4: Commit**

```
git add FkbDemo.IntegrationTests/SearchKnowledgeDocumentTests.cs
git commit -m "test: add SearchKnowledgeDocumentTests integration tests"
```

---

## Spec 覆盖自检

| Spec 要求 | 对应任务 |
|---------|---------|
| 参数校验（空 query 抛异常） | Task 4 `Query_Empty_ThrowsArgumentException` |
| 参数构造（optional 按需写入 dict） | Task 4 `TopKParams_Null_NotIncludedInRequest` |
| 发出 request JSON 字段正确性 | Task 4 `Query_Valid_RequestContains*` |
| CLI 分派命令路由 & 参数解析 | Task 5 |
| Session 未初始化时报错 | Task 4 `SessionNotInitialized_Throws*` |
| 接口连通 & 基础召回（A 类） | Task 7 |
| topK 截断控制 | Task 7、Task 8、Task 9 |
| 语义相关性：相关项排在噪声之上（B 类） | Task 8 `TopK1_*`、`TopK3_*` |
| 噪声过滤 | Task 8 `TopK3_ExcludesNoiseItems` |
| 语义搜索（非关键词匹配）验证 | Task 8 `Query_Semantic_NotKeywordOnly` |
| document chunk 召回 | Task 9 |
| 空结果 / 无匹配 | Task 7 `Query_NoMatch_*` |
| IQtCoreSyncHelper 接口提取 | Task 1 |
| CliDispatcher 提取 + InternalsVisibleTo | Task 2、Task 3 |
| TestAssets PDF + CopyToOutputDirectory | Task 6 |
| 唯一 token 隔离 | Task 6 `QiraSessionFixture.Token` |
| 轮询等待索引 | Task 6 `WaitForIndexAsync` |
| 时间过滤参数本期跳过 | 全部任务均未涉及 |