using Azure.Core;

namespace FeedbackInsight.Llm.Gateway;

// Caches the Entra token: AzureCliCredential starts an az process on every call.
public sealed class UpstreamTokenProvider(TokenCredential credential, TimeProvider timeProvider)
{
    internal static readonly TokenRequestContext Scope = new(["https://cognitiveservices.azure.com/.default"]);
    internal static readonly TimeSpan RefreshMargin = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private volatile CachedToken? _token;

    public async ValueTask<string> GetTokenAsync(CancellationToken cancellationToken)
    {
        var token = _token;
        if (IsFresh(token))
        {
            return token!.Value;
        }

        await _refreshLock.WaitAsync(cancellationToken);
        try
        {
            token = _token;
            if (!IsFresh(token))
            {
                var accessToken = await credential.GetTokenAsync(Scope, cancellationToken);
                token = new CachedToken(accessToken.Token, accessToken.ExpiresOn);
                _token = token;
            }

            return token!.Value;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private bool IsFresh(CachedToken? token) =>
        token is not null && token.ExpiresOn - timeProvider.GetUtcNow() > RefreshMargin;

    private sealed record CachedToken(string Value, DateTimeOffset ExpiresOn);
}
