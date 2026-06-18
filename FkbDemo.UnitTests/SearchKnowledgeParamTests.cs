// FkbDemo.UnitTests/SearchKnowledgeParamTests.cs
using FkbDemo;
using FkbDemo.Core;
using NSubstitute;
using System.Text.Json;
using Xunit;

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
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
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
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => svc.SearchKnowledgeAsync("量子计算", cancellationToken: cts.Token));

        var req = JsonDocument.Parse(getJson()!).RootElement;
        Assert.Equal("量子计算", req.GetProperty("parameters").GetProperty("query").GetString());
    }

    [Fact]
    public async Task MemoriesTopK_Set_IncludedInRequest()
    {
        var (svc, getJson) = MakeService();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => svc.SearchKnowledgeAsync("q", memoriesTopK: 5, cancellationToken: cts.Token));

        var req = JsonDocument.Parse(getJson()!).RootElement;
        Assert.Equal(5, req.GetProperty("parameters").GetProperty("memoriesTopK").GetInt32());
    }

    [Fact]
    public async Task ChunksDocumentsTopK_Set_IncludedInRequest()
    {
        var (svc, getJson) = MakeService();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => svc.SearchKnowledgeAsync("q", chunksDocumentsTopK: 3, cancellationToken: cts.Token));

        var req = JsonDocument.Parse(getJson()!).RootElement;
        Assert.Equal(3, req.GetProperty("parameters").GetProperty("chunksDocumentsTopK").GetInt32());
    }

    [Fact]
    public async Task TopKParams_Null_NotIncludedInRequest()
    {
        var (svc, getJson) = MakeService();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => svc.SearchKnowledgeAsync("q", memoriesTopK: null, chunksDocumentsTopK: null,
                                           cancellationToken: cts.Token));

        var parameters = JsonDocument.Parse(getJson()!).RootElement.GetProperty("parameters");
        Assert.False(parameters.TryGetProperty("memoriesTopK", out _),
            "memoriesTopK should not be present when null");
        Assert.False(parameters.TryGetProperty("chunksDocumentsTopK", out _),
            "chunksDocumentsTopK should not be present when null");
    }
}
