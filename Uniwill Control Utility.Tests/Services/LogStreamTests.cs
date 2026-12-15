using Serilog.Events;
using Serilog.Parsing;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>
/// The Logs page's feed: an attached listener gets the session's entries so far, then each new
/// one exactly once; a detached one gets nothing; the backlog is capped.
/// </summary>
public sealed class LogStreamTests
{
    [Fact]
    public void Attach_GivesTheBacklog_ThenStreamsNewEntries()
    {
        var stream = new LogStream();
        stream.Emit(Event(LogEventLevel.Information, "before"));

        var streamed = new List<LogLine>();
        IReadOnlyList<LogLine> backlog = stream.Attach(streamed.Add);
        stream.Emit(Event(LogEventLevel.Warning, "after"));
        stream.Detach(streamed.Add);
        stream.Emit(Event(LogEventLevel.Information, "detached"));

        Assert.EndsWith("[INF] before", Assert.Single(backlog).Text);
        LogLine after = Assert.Single(streamed);
        Assert.Equal(LogEventLevel.Warning, after.Level);
        Assert.EndsWith("[WRN] after", after.Text);
    }

    [Fact]
    public void Backlog_KeepsTheNewestEntries()
    {
        var stream = new LogStream();
        for (int i = 0; i <= LogStream.Capacity; i++)
            stream.Emit(Event(LogEventLevel.Information, $"line {i}"));

        IReadOnlyList<LogLine> backlog = stream.Attach(_ => { });

        Assert.Equal(LogStream.Capacity, backlog.Count);
        Assert.EndsWith("line 1", backlog[0].Text);
    }

    private static LogEvent Event(LogEventLevel level, string text) =>
        new(DateTimeOffset.Now, level, null, new MessageTemplateParser().Parse(text), Array.Empty<LogEventProperty>());
}
