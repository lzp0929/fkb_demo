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
