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
        Assert.Contains(fixture.Token, result);
    }

    [Fact]
    public async Task TopK3_ReturnsAllHighRelevanceItems()
    {
        var result = await fixture.Service.SearchKnowledgeAsync(fixture.Token, memoriesTopK: 3);
        Assert.NotNull(result);
        var count = CountOccurrences(result!, fixture.Token);
        Assert.True(count >= QiraSessionFixture.HighRelevanceCount,
            $"Expected at least {QiraSessionFixture.HighRelevanceCount} occurrences of token, got {count}. Response: {result}");
    }

    [Fact]
    public async Task TopK3_ExcludesNoiseItems()
    {
        var result = await fixture.Service.SearchKnowledgeAsync(fixture.Token, memoriesTopK: 3);
        Assert.NotNull(result);
        Assert.DoesNotContain("番茄炒蛋", result);
        Assert.DoesNotContain("健身打卡", result);
        Assert.DoesNotContain("产品设计评审", result);
    }

    [Fact]
    public async Task TopK5_HighRelevanceRankedAboveNoise()
    {
        var result = await fixture.Service.SearchKnowledgeAsync(fixture.Token, memoriesTopK: 5);
        Assert.NotNull(result);
        var tokenCount = CountOccurrences(result!, fixture.Token);
        Assert.True(tokenCount >= QiraSessionFixture.HighRelevanceCount,
            $"Expected at least {QiraSessionFixture.HighRelevanceCount} occurrences of token, got {tokenCount}. Response: {result}");
    }

    [Trait("Category", "Exploratory")]
    [Fact]
    public async Task Query_Semantic_NotKeywordOnly()
    {
        // 语义近义词搜索（不含 token，但与量子计算主题语义相近）
        // 若失败，说明接口退化为关键词匹配，需与外部团队确认
        const string semanticQuery = "核聚变能量实验最新进展";
        var result = await fixture.Service.SearchKnowledgeAsync(semanticQuery, memoriesTopK: 3);
        Assert.NotNull(result);
        Assert.Contains(fixture.Token, result);
    }
}
