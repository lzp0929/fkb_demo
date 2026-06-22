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

    [Trait("Category", "Exploratory")]
    [Fact]
    public async Task MemoriesTopK_Zero_ExcludesMemories()
    {
        // 若后台不支持 memoriesTopK=0，此测试失败将揭示接口限制
        var combinedQuery = $"{fixture.Token} {QiraSessionFixture.DocToken}";
        var result = await fixture.Service.SearchKnowledgeAsync(
            combinedQuery, memoriesTopK: 0);
        Assert.NotNull(result);
        Assert.False(result!.Contains(fixture.Token),
            $"memoriesTopK=0 should exclude memory results. Response: {result}");
    }
}
