using System.Diagnostics;
using McpMaster.Api.Telemetry;
using Shouldly;
using Xunit;

namespace McpMaster.UnitTests.Telemetry;

public class TelemetryRedactionProcessorTests
{
    [Theory]
    [InlineData("/api/contacts/ana%40x.com/interactions", "/api/contacts/***/interactions")]
    [InlineData("https://h/api/contacts?q=Ana&page=2", "https://h/api/contacts?q=***&page=***")]
    [InlineData("q=%2B5511999999999", "q=***")]
    [InlineData("https://s.blob.core.windows.net/c/a.mp4?sv=1&sig=abc", "https://s.blob.core.windows.net/c/a.mp4?sv=***&sig=***")]
    [InlineData("/api/health", "/api/health")]
    public void Redact_masks_emails_in_path_and_every_query_value(string url, string expected) =>
        TelemetryRedactionProcessor.Redact(url).ShouldBe(expected);

    [Fact]
    public void OnEnd_rewrites_url_tags()
    {
        using var activity = new Activity("teste").Start();
        activity.SetTag("url.path", "/api/contacts/ana@x.com");
        activity.SetTag("url.query", "q=Ana");

        new TelemetryRedactionProcessor().OnEnd(activity);

        activity.GetTagItem("url.path").ShouldBe("/api/contacts/***");
        activity.GetTagItem("url.query").ShouldBe("q=***");
    }
}
