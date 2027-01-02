using System.Net.Http;

namespace BugHunt;

/// <summary>A pretend internet: every request gets what the test says.</summary>
public sealed class Answers(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(answer(request));
}

/// <summary>An internet that never answers.</summary>
public sealed class Silence : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        await Task.Delay(Timeout.Infinite, ct);
        throw new InvalidOperationException();
    }
}

/// <summary>Never answers, and says when it is asked.</summary>
public sealed class Never(Action asked) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        asked();
        await Task.Delay(Timeout.Infinite, ct);
        throw new InvalidOperationException();
    }
}
