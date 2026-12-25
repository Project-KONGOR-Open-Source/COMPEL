namespace COMPEL.Services.Supervision;

/// <summary>
///     Checks that the master server answers, the way the launcher probes it: a HEAD request to its health endpoint, over HTTPS or plain HTTP as the "MasterServer" setting says and without following a redirect, which is how the match server manager talks to it.
/// </summary>
public static class MasterServerProbe
{
    /// <summary>
    ///     The wait after the first failed attempt.
    /// </summary>
    public static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     The longest wait between two attempts, which the waits grow towards.
    /// </summary>
    public static readonly TimeSpan LongestRetryDelay = TimeSpan.FromSeconds(30);

    /// <summary>
    ///     The health address of the given master server, which is a host name or an IP address with an optional scheme and an optional port.
    /// </summary>
    public static Uri HealthAddress(string masterServer)
        => new ($"{(MasterServerAddress.UsesHTTPS(masterServer) ? "https" : "http")}://{MasterServerAddress.HostAndPort(masterServer)}/health");

    /// <summary>
    ///     The client that <see cref="Check"/> is meant for, which follows no redirect: the match server manager follows none either, so a master server reached only through one is of no use to it.
    /// </summary>
    public static HttpClient CreateClient() => new (new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(5) };

    /// <summary>
    ///     Sends the master server one HEAD request, to its health address. Only a success status makes it reachable.
    ///     The answer names its status, and where a redirect leads unless the advice covers it; it is <see langword="null"/> when none came in time. The advice is <see langword="null"/> unless the failure is one that waiting does not cure.
    /// </summary>
    public static async Task<(bool IsReachable, string? Answer, string? Advice)> Check(HttpClient client, string masterServer, CancellationToken cancellationToken)
    {
        try
        {
            Uri requested = HealthAddress(masterServer);

            using HttpRequestMessage request = new (HttpMethod.Head, requested);
            using HttpResponseMessage response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);

            string answer = $"HTTP Status {(int) response.StatusCode}";

            if ((int) response.StatusCode is < 300 or >= 400 || response.Headers.Location is null || Uri.TryCreate(requested, response.Headers.Location, out Uri? target) is false)
                return (response.IsSuccessStatusCode, answer, null);

            if (AsksForHTTPS(requested, target))
                return (false, answer, @"The Master Server Asks For HTTPS; Put ""https://"" In Front Of The Address In ""MasterServer"", Then Start COMPEL Again");

            // The Rest Of The Target's Address Can Hold A Token Or A Password, So It Is Left Out
            return (false, $@"{answer} And A Redirect To ""{target.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped)}""", null);
        }

        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
        {
            string? advice = exception is HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError }
                ? $@"No Secure Connection To The Master Server Could Be Made; If Its Certificate Was Refused, It Must Be Valid, Come From A Public Authority, And Name The Address In ""MasterServer""; The Reason Is: {exception.GetBaseException().Message}"
                : null;

            return (false, null, advice);
        }
    }

    /// <summary>
    ///     Whether a redirect from the requested address to the target only turns HTTPS on, so that "https://" in front of the address in the "MasterServer" setting follows it.
    ///     The host has to stay the same, and so does the port, where the default port of plain HTTP becomes the default port of HTTPS.
    /// </summary>
    public static bool AsksForHTTPS(Uri requested, Uri target)
        => requested.Scheme == Uri.UriSchemeHttp && target.Scheme == Uri.UriSchemeHttps
            && ASCIIHost(target) is string targetHost && targetHost.Equals(ASCIIHost(requested), StringComparison.OrdinalIgnoreCase)
            && (requested.IsDefaultPort ? target.IsDefaultPort : requested.Port == target.Port);

    /// <summary>
    ///     The host of the address in its ASCII form, in which an international name has one spelling only, or <see langword="null"/> when it has no such form.
    /// </summary>
    private static string? ASCIIHost(Uri address)
    {
        // An Address Can Hold A Name Which Turns Out To Be Malformed Only Here
        try { return address.IdnHost; }
        catch (UriFormatException) { return null; }
    }

    /// <summary>
    ///     The wait after the given failed attempt, counted from zero: the first wait doubled once per attempt, and never longer than the longest wait.
    /// </summary>
    public static TimeSpan RetryDelay(int attempt)
    {
        TimeSpan delay = FirstRetryDelay;

        for (int doubling = 0; doubling < attempt && delay < LongestRetryDelay; doubling++)
            delay *= 2;

        return delay < LongestRetryDelay ? delay : LongestRetryDelay;
    }

    /// <summary>
    ///     Waits until the master server answers, with no overall limit, and returns <see langword="true"/> then.
    ///     Returns <see langword="false"/>, without throwing, once the cancellation token is cancelled, whether during a request or during a wait.
    ///     Each failed attempt logs that COMPEL waits, and the advice for a failure that waiting does not cure comes first, at the first attempt that gives it and again only when it changes.
    /// </summary>
    public static async Task<bool> WaitUntilReachable(HttpClient client, string masterServer, Func<TimeSpan, CancellationToken, Task> delay, Action<string> log, CancellationToken cancellationToken)
    {
        string? loggedAdvice = null;

        for (int attempt = 0; ; attempt++)
        {
            (bool isReachable, string? answer, string? advice) = await Check(client, masterServer, cancellationToken).ConfigureAwait(false);

            if (isReachable)
                return true;

            // A Cancelled Request Is Reported As Unreachable, So The Token Is Checked Before Waiting Again
            if (cancellationToken.IsCancellationRequested)
                return false;

            if (advice is not null && advice != loggedAdvice)
            {
                log(advice);

                loggedAdvice = advice;
            }

            TimeSpan retryDelay = RetryDelay(attempt);

            string reason = answer is null ? string.Empty : $", Since It Answered With {answer}";

            log($@"The Master Server At ""{HealthAddress(masterServer)}"" Is Not Reachable Yet{reason}; Trying Again In {retryDelay.TotalSeconds} Second(s)");

            if (attempt is 0)
                log($@"COMPEL Waits Until It Answers{(answer is null ? string.Empty : " With A Success Status")}; Check ""MasterServer"" If It Should Already Be Running");

            try
            {
                await delay(retryDelay, cancellationToken).ConfigureAwait(false);
            }

            catch (OperationCanceledException)
            {
                return false;
            }
        }
    }
}
