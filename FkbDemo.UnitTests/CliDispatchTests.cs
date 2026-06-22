// FkbDemo.UnitTests/CliDispatchTests.cs
using FkbDemo;
using NSubstitute;
using Xunit;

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
