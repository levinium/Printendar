using System.Net;
using System.Net.Http.Headers;

namespace Printendar.Sources.Ics;

/// <summary>
/// A published iCalendar feed, read over the network.
/// </summary>
/// <remarks>
/// This is the capability that makes Printendar a desktop app rather than a web page. A
/// browser cannot fetch these at all: published calendar endpoints send no CORS headers, so
/// the request is blocked before it starts, and Microsoft's in particular rejects clients that
/// do not look like a browser. A local program has neither problem.
///
/// The feed is re-read on every print, so a calendar that changed this morning prints
/// correctly this afternoon without the user doing anything.
/// </remarks>
public sealed class IcsUrlCalendarSource : IcsSourceBase
{
    /// <summary>
    /// A feed should answer quickly or be reported as broken.
    /// </summary>
    /// <remarks>
    /// Without this the default HttpClient timeout is 100 seconds, and a dead feed would hang
    /// the print for over a minute with the window giving no reason.
    /// </remarks>
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly HttpClient _http;
    private readonly bool _ownsClient;

    public IcsUrlCalendarSource(string sourceId, string displayName, string url, HttpMessageHandler? handler = null)
        : base(sourceId, displayName)
    {
        Url = NormalizeUrl(url);

        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _ownsClient = true;
        _http.Timeout = Timeout;

        // Published-calendar endpoints, Microsoft's among them, reject requests that do not
        // look like a browser. Without this the feed returns an error page rather than a
        // calendar, and the failure reads as "not a calendar" rather than "was refused".
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Printendar/1.0");
        _http.DefaultRequestHeaders.Accept.ParseAdd("text/calendar, text/plain;q=0.9, */*;q=0.8");

        // Printendar exists to print a calendar as it stands right now, so nothing in between
        // may answer from a store. A corporate proxy caching a feed for an hour would put a
        // meeting added this morning on no printout made this afternoon, and the failure would
        // look like the calendar being wrong rather than like a stale copy.
        //
        // Pragma is the same instruction spelled for HTTP/1.0 caches, which some proxies still
        // are. It costs one header and covers the ones that ignore Cache-Control.
        _http.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue
        {
            NoCache = true,
            NoStore = true,
        };

        _http.DefaultRequestHeaders.Pragma.ParseAdd("no-cache");
    }

    public Uri Url { get; }

    public override string ProviderName => "Calendar feed";

    /// <summary>
    /// Turns what people actually paste into something HttpClient can fetch.
    /// </summary>
    /// <remarks>
    /// Outlook and Apple Calendar hand out `webcal://` links, and that is what lands in the
    /// box. It is not a scheme HttpClient knows; it is plain HTTPS with a different name, so
    /// rewriting it is the difference between the common case working and failing with an
    /// unhelpful protocol error.
    /// </remarks>
    public static Uri NormalizeUrl(string url) =>
        TryNormalizeUrl(url, out var uri, out var problem)
            ? uri
            : throw new InvalidOperationException(problem);

    /// <summary>
    /// Why an address cannot be used, or null when it can.
    /// </summary>
    /// <remarks>
    /// The same rules as <see cref="NormalizeUrl"/>, answered rather than thrown, so a dialog
    /// can check what has been typed on every keystroke without an exception per character.
    ///
    /// Both go through one place on purpose. Two opinions about what a usable address is drift
    /// apart, and the drift shows up either as a dialog that lets somebody press Add and then
    /// fails, or as one that refuses an address that would have worked.
    /// </remarks>
    public static string? DescribeAddressProblem(string? url)
    {
        TryNormalizeUrl(url, out _, out var problem);

        return problem;
    }

    private static bool TryNormalizeUrl(string? url, out Uri normalized, out string? problem)
    {
        normalized = null!;

        if (string.IsNullOrWhiteSpace(url))
        {
            // Said plainly rather than as "required". Somebody looking at an empty box already
            // knows it is empty; what they need is where the address comes from.
            problem =
                "Paste the calendar's published address. Outlook, Google and Apple each offer " +
                "one under their sharing or publishing settings, and it begins https:// or webcal://";
            return false;
        }

        var trimmed = url.Trim();

        if (trimmed.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = string.Concat("https://", trimmed.AsSpan("webcal://".Length));
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) ||
            string.IsNullOrEmpty(uri.Host))
        {
            problem =
                $"\"{trimmed}\" is not a calendar address. It should begin https:// or webcal://, " +
                "and usually ends in .ics";
            return false;
        }

        normalized = RewriteOutlookBrowserLink(uri);
        problem = null;
        return true;
    }

    /// <summary>
    /// Swaps Outlook's "view in a browser" link for the feed it sits beside.
    /// </summary>
    /// <remarks>
    /// Publishing a calendar in Outlook gives two links that differ only in the last segment:
    /// <c>.../calendar.html</c> for people and <c>.../calendar.ics</c> for programs. The HTML one
    /// is the first shown and the one people copy. Fetched by HttpClient it answers
    /// 417 Expectation Failed whatever headers are sent, which says nothing useful, while the
    /// same address ending <c>calendar.ics</c> returns the calendar.
    /// </remarks>
    private static Uri RewriteOutlookBrowserLink(Uri uri)
    {
        const string htmlLeaf = "/calendar.html";

        var path = uri.AbsolutePath;

        if (!path.StartsWith("/owa/calendar/", StringComparison.OrdinalIgnoreCase) ||
            !path.EndsWith(htmlLeaf, StringComparison.OrdinalIgnoreCase))
        {
            return uri;
        }

        return new UriBuilder(uri)
        {
            Path = string.Concat(path.AsSpan(0, path.Length - htmlLeaf.Length), "/calendar.ics"),
        }.Uri;
    }

    protected override async Task<string> ReadContentAsync(CancellationToken cancellationToken)
    {
        HttpResponseMessage response;

        try
        {
            response = await _http
                .GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException($"Could not reach {Url.Host}: {ex.Message}", ex);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // HttpClient reports its own timeout as a cancellation, which would otherwise be
            // mistaken for the user changing month.
            throw new InvalidOperationException($"{Url.Host} did not answer within {Timeout.TotalSeconds:0} seconds.");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(Explain(response.StatusCode));
            }

            // Checked before reading rather than after, so a hostile or mistaken feed cannot
            // make the app allocate its way into trouble first.
            if (response.Content.Headers.ContentLength is { } declared && declared > MaxBytes)
            {
                throw new InvalidOperationException(
                    $"That feed is {declared / (1024 * 1024)} MB, which is far larger than a calendar should be.");
            }

            var content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            // A feed that lies about its length, or sends none, is still capped.
            if (content.Length > MaxBytes)
            {
                throw new InvalidOperationException("That feed is far larger than a calendar should be.");
            }

            if (!content.Contains("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase))
            {
                // Almost always a sign-in page returned with 200, which is what a private feed
                // does when the secret address is wrong.
                throw new InvalidOperationException(
                    $"{Url.Host} did not return a calendar. Check the address is the published " +
                    "iCalendar link rather than a page you have to sign in to.");
            }

            return content;
        }
    }

    private static string Explain(HttpStatusCode status) => status switch
    {
        HttpStatusCode.NotFound => "That address does not exist. Check it was copied in full.",

        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
            "That feed refused the request. Published calendar links usually contain a long " +
            "secret; check the whole address was copied.",

        _ => $"That feed answered {(int)status} {status}.",
    };

    public override ValueTask DisposeAsync()
    {
        if (_ownsClient)
        {
            _http.Dispose();
        }

        return ValueTask.CompletedTask;
    }
}
