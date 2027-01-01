using System.Net;

namespace AnimeSeason.Tests;

public record Call(string Method, string Path, string Query, Dictionary<string, string> Headers, string Body)
{
    public string Route => Method + " " + Path;
}

/// <summary>Answers by "METHOD /path" and records every call.</summary>
public sealed class FakeHttp : HttpMessageHandler
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Func<Call, HttpResponseMessage>> _routes = new();

    /// <summary>Waits until so many calls were made in the background, and makes sure there are no more.</summary>
    public async Task Reaches(int calls)
    {
        for (var i = 0; i < 400 && Count() < calls; i++)
        {
            await Task.Delay(5);
        }

        await Task.Delay(30);
        Xunit.Assert.Equal(calls, Count());
    }

    private int Count()
    {
        lock (Calls)
        {
            return Calls.Count;
        }
    }

    public List<Call> Calls { get; } = new();

    public HttpClient Client => new(this, disposeHandler: false);

    public FakeHttp On(string route, string body, HttpStatusCode status = HttpStatusCode.OK)
        => On(route, _ => Json(body, status));

    public FakeHttp On(string route, Func<Call, HttpResponseMessage> answer)
    {
        _routes[route] = answer;
        return this;
    }

    public static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        var call = new Call(
            request.Method.Method,
            request.RequestUri!.AbsolutePath,
            request.RequestUri.Query,
            request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase),
            body);
        lock (Calls)
        {
            Calls.Add(call);
        }

        return _routes.TryGetValue(call.Route, out var answer) ? answer(call) : Json("{}", HttpStatusCode.NotFound);
    }
}

public sealed class FakeTime(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}
