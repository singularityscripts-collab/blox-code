using System.Net.Http;

namespace BugHunt;

/// <summary>The real network, except that the server never answers when asked for a version's list of packages.</summary>
public sealed class SilentManifest() : DelegatingHandler(new SocketsHttpHandler())
{
    /// <summary>Called when the list is asked for.</summary>
    public static Action? Asked { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.RequestUri!.AbsolutePath.Contains("rbxPkgManifest", StringComparison.Ordinal))
        {
            Asked?.Invoke();
            await Task.Delay(Timeout.Infinite, ct);
        }
        return await base.SendAsync(request, ct);
    }
}
