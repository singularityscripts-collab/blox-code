using System.Net.Http;

namespace BugHunt;

/// <summary>A pretend internet: every request gets what the test says.</summary>
public sealed class Answers(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(answer(request));
}
