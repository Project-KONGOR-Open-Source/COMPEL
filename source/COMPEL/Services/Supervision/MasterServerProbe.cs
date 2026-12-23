namespace COMPEL.Services.Supervision;

/// <summary>
///     Checks that the master server answers, the way the launcher probes it: a HEAD request to its health endpoint, over HTTPS or plain HTTP as the "MasterServer" setting says, which is how the match server manager talks to it.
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
    ///     Returns <see langword="true"/> when the master server answers a HEAD request to its health address with a success status, and <see langword="false"/> otherwise, including when it cannot be reached in time.
    ///     When the attempt failed because no secure connection could be made, the reason, which the innermost exception gives, is reported as well.
    /// </summary>
    public static async Task<bool> IsReachable(HttpClient client, string masterServer, Action<string> reportSecureConnectionFailure, CancellationToken cancellationToken)
    {
        try
        {
            using HttpRequestMessage request = new (HttpMethod.Head, HealthAddress(masterServer));
            using HttpResponseMessage response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);

            return response.IsSuccessStatusCode;
        }

        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
        {
            if (exception is HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError })
                reportSecureConnectionFailure(exception.GetBaseException().Message);

            return false;
        }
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
    ///     The reason why no secure connection could be made is reported at the first attempt that fails this way, and again only when it changes, since waiting does not cure it.
    /// </summary>
    public static async Task<bool> WaitUntilReachable(HttpClient client, string masterServer, Func<TimeSpan, CancellationToken, Task> delay, Action<int, TimeSpan> reportWait, Action<string> reportSecureConnectionFailure, CancellationToken cancellationToken)
    {
        string? reportedReason = null;

        void ReportChangedReason(string reason)
        {
            if (reason == reportedReason)
                return;

            reportedReason = reason;

            reportSecureConnectionFailure(reason);
        }

        for (int attempt = 0; ; attempt++)
        {
            if (await IsReachable(client, masterServer, ReportChangedReason, cancellationToken).ConfigureAwait(false))
                return true;

            // A Cancelled Request Is Reported As Unreachable, So The Token Is Checked Before Waiting Again
            if (cancellationToken.IsCancellationRequested)
                return false;

            TimeSpan retryDelay = RetryDelay(attempt);

            reportWait(attempt, retryDelay);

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
