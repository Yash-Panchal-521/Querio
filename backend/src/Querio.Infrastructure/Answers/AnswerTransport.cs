using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Querio.Application.Common.Abstractions;

namespace Querio.Infrastructure.Answers;

/// <summary>
/// What every provider's failures have in common: they become one exception carrying a sentence
/// for the reader, with the provider's own words kept for the log.
/// </summary>
internal static class AnswerTransport
{
    /// <summary>
    /// Returns as soon as the headers arrive. Not retried: somebody is watching the screen, and
    /// they can ask again sooner than a backoff would.
    /// </summary>
    public static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        HttpResponseMessage response;

        try
        {
            response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        }
        catch (Exception exception) when (
            exception is HttpRequestException
            || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new AnswerProviderException(AnswerProviderException.Unavailable, exception);
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            throw new AnswerProviderException(
                response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable
                    ? AnswerProviderException.Busy
                    : AnswerProviderException.Unavailable,
                new HttpRequestException(
                    $"Answer request failed with {(int)response.StatusCode}: {body[..Math.Min(body.Length, 500)]}",
                    inner: null,
                    response.StatusCode));
        }
    }

    /// <summary>A connection that drops, or a line that is not what was promised, part-way through.</summary>
    public static async IAsyncEnumerable<T> GuardAsync<T>(
        IAsyncEnumerable<T> source,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var items = source.GetAsyncEnumerator(cancellationToken);

        while (true)
        {
            try
            {
                if (!await items.MoveNextAsync())
                {
                    yield break;
                }
            }
            catch (Exception exception) when (exception is IOException or HttpRequestException or JsonException)
            {
                throw new AnswerProviderException(AnswerProviderException.Unavailable, exception);
            }

            yield return items.Current;
        }
    }
}
