namespace COMPEL.Tests.Services.Supervision;

/// <summary>
///     Verifies the master server's health address and the start-up reachability check, using a stub message handler, or a listener on this computer for the failures of a real connection.
/// </summary>
public sealed class MasterServerProbeTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;

            return Task.FromResult(respond(request));
        }
    }

    [Test]
    [Arguments("api.kongor.net", "http://api.kongor.net/health")]
    [Arguments("localhost:5555", "http://localhost:5555/health")]
    [Arguments("http://localhost:5555", "http://localhost:5555/health")]
    [Arguments("https://api.kongor.net", "https://api.kongor.net/health")]
    [Arguments("HTTPS://host:5558", "https://host:5558/health")]
    public async Task The_Health_Address_Has_The_Scheme_Of_The_Setting(string masterServer, string healthAddress)
    {
        await Assert.That(MasterServerProbe.HealthAddress(masterServer).ToString()).IsEqualTo(healthAddress);
    }

    [Test]
    public async Task A_Successful_Answer_Is_Reachable()
    {
        StubHandler handler = new (_ => new HttpResponseMessage(HttpStatusCode.OK));

        using HttpClient client = new (handler);

        bool reachable = await MasterServerProbe.IsReachable(client, "localhost:5555", _ => { }, CancellationToken.None);

        using (Assert.Multiple())
        {
            await Assert.That(reachable).IsTrue();
            await Assert.That(handler.Request?.Method).IsEqualTo(HttpMethod.Head);
            await Assert.That(handler.Request?.RequestUri?.ToString()).IsEqualTo("http://localhost:5555/health");
        }
    }

    [Test]
    public async Task An_Unreachable_Master_Server_Is_Reported()
    {
        using HttpClient unavailable = new (new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        using HttpClient throwing = new (new StubHandler(_ => throw new HttpRequestException("Connection Refused")));

        using (Assert.Multiple())
        {
            await Assert.That(await MasterServerProbe.IsReachable(unavailable, "localhost:5555", _ => { }, CancellationToken.None)).IsFalse();
            await Assert.That(await MasterServerProbe.IsReachable(throwing, "localhost:5555", _ => { }, CancellationToken.None)).IsFalse();
        }
    }

    // Answers One Connection On A Port The Operating System Chooses, And Gives The Reasons The Probe Reports For It
    private static async Task<(bool Reachable, IReadOnlyList<string> Reasons)> ProbeOverHTTPS(Func<NetworkStream, Task> answer)
    {
        using TcpListener listener = new (IPAddress.Loopback, 0);

        listener.Start();

        async Task Serve()
        {
            using TcpClient connection = await listener.AcceptTcpClientAsync();

            // The Probe Gives The Connection Up, Which May Reach This End As An Error
            try { await answer(connection.GetStream()); }
            catch (Exception exception) when (exception is IOException or AuthenticationException) { }
        }

        Task server = Serve();
        List<string> reasons = [];

        using HttpClient client = new () { Timeout = TimeSpan.FromSeconds(10) };

        bool reachable = await MasterServerProbe.IsReachable(client, $"https://{listener.LocalEndpoint}", reasons.Add, CancellationToken.None);

        await server.WaitAsync(TimeSpan.FromSeconds(10));

        return (reachable, reasons);
    }

    // Windows Takes No Server Certificate Whose Key Is Held Only In Memory, So The Listener Can Use One Only On Linux
    [Test]
    [ExcludeOn(OS.Windows)]
    public async Task A_Refused_Certificate_Is_Reported_With_Its_Reason()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        CertificateRequest request = new ("CN=127.0.0.1", key, HashAlgorithmName.SHA256);
        SubjectAlternativeNameBuilder names = new ();

        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());

        using X509Certificate2 certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));

        (bool reachable, IReadOnlyList<string> reasons) = await ProbeOverHTTPS(async stream =>
        {
            await using SslStream secureStream = new (stream);

            await secureStream.AuthenticateAsServerAsync(certificate);
        });

        using (Assert.Multiple())
        {
            await Assert.That(reachable).IsFalse();
            await Assert.That(reasons).IsEquivalentTo(new[] { "The remote certificate is invalid because of errors in the certificate chain: UntrustedRoot" });
        }
    }

    [Test]
    public async Task An_HTTPS_Request_Answered_Over_Plain_HTTP_Is_Reported_With_Its_Reason()
    {
        (bool reachable, IReadOnlyList<string> reasons) = await ProbeOverHTTPS(async stream =>
        {
            // Closing The Connection With The Request Unread Would Reset It Before The Answer Arrives
            await stream.ReadAtLeastAsync(new byte[4096], 1);
            await stream.WriteAsync("HTTP/1.1 400 Bad Request\r\nContent-Length: 0\r\n\r\n"u8.ToArray());
        });

        using (Assert.Multiple())
        {
            await Assert.That(reachable).IsFalse();
            await Assert.That(reasons).IsEquivalentTo(new[] { "Cannot determine the frame size or a corrupted frame was received." });
        }
    }

    [Test]
    public async Task A_Refused_Plain_HTTP_Connection_Reports_No_Failed_Secure_Connection()
    {
        // A Port That Is Bound But Not Listened On Refuses Every Connection, And No Other Program Can Take It Meanwhile
        using Socket socket = new (AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));

        List<string> reasons = [];

        using HttpClient client = new () { Timeout = TimeSpan.FromSeconds(10) };

        bool reachable = await MasterServerProbe.IsReachable(client, $"{socket.LocalEndPoint}", reasons.Add, CancellationToken.None);

        using (Assert.Multiple())
        {
            await Assert.That(reachable).IsFalse();
            await Assert.That(reasons).IsEmpty();
        }
    }

    private sealed class QueueHandler(Queue<Func<CancellationToken, HttpResponseMessage>> answers) : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;

            return Task.FromResult(answers.Dequeue()(cancellationToken));
        }
    }

    private static Func<CancellationToken, HttpResponseMessage> Answer(HttpStatusCode statusCode) => _ => new HttpResponseMessage(statusCode);

    private static Func<CancellationToken, HttpResponseMessage> Failure() => _ => throw new HttpRequestException("Connection Refused");

    private static Func<CancellationToken, HttpResponseMessage> SecureConnectionFailure(string reason)
        => _ => throw new HttpRequestException(HttpRequestError.SecureConnectionError, "The SSL connection could not be established, see inner exception.", new AuthenticationException(reason));

    [Test]
    public async Task The_Retry_Delay_Doubles_Up_To_Its_Limit()
    {
        int[] seconds = [.. Enumerable.Range(0, 7).Select(attempt => (int) MasterServerProbe.RetryDelay(attempt).TotalSeconds)];

        await Assert.That(seconds).IsEquivalentTo(new[] { 1, 2, 4, 8, 16, 30, 30 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_Late_Attempt_Stays_At_The_Limit()
    {
        await Assert.That(MasterServerProbe.RetryDelay(int.MaxValue)).IsEqualTo(TimeSpan.FromSeconds(30));
    }

    [Test]
    public async Task A_Reachable_Master_Server_Is_Not_Waited_For()
    {
        QueueHandler handler = new (new ([Answer(HttpStatusCode.OK)]));
        List<TimeSpan> delays = [];
        List<(int Attempt, TimeSpan Delay)> waits = [];

        using HttpClient client = new (handler);

        bool reachable = await MasterServerProbe.WaitUntilReachable(client, "localhost:5555", (delay, _) => { delays.Add(delay); return Task.CompletedTask; }, (attempt, delay) => waits.Add((attempt, delay)), _ => { }, CancellationToken.None);

        using (Assert.Multiple())
        {
            await Assert.That(reachable).IsTrue();
            await Assert.That(handler.RequestCount).IsEqualTo(1);
            await Assert.That(waits).IsEmpty();
            await Assert.That(delays).IsEmpty();
        }
    }

    [Test]
    public async Task The_Wait_Ends_Once_The_Master_Server_Answers()
    {
        QueueHandler handler = new (new ([Answer(HttpStatusCode.ServiceUnavailable), Failure(), Answer(HttpStatusCode.OK)]));
        List<TimeSpan> delays = [];
        List<CancellationToken> delayTokens = [];
        using CancellationTokenSource source = new ();
        List<(int Attempt, TimeSpan Delay)> waits = [];

        using HttpClient client = new (handler);

        bool reachable = await MasterServerProbe.WaitUntilReachable(client, "localhost:5555", (delay, token) => { delays.Add(delay); delayTokens.Add(token); return Task.CompletedTask; }, (attempt, delay) => waits.Add((attempt, delay)), _ => { }, source.Token);

        using (Assert.Multiple())
        {
            await Assert.That(reachable).IsTrue();
            await Assert.That(handler.RequestCount).IsEqualTo(3);
            await Assert.That(waits).IsEquivalentTo(new[] { (0, TimeSpan.FromSeconds(1)), (1, TimeSpan.FromSeconds(2)) }, CollectionOrdering.Matching);
            await Assert.That(delays).IsEquivalentTo(new[] { TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2) }, CollectionOrdering.Matching);
            await Assert.That(delayTokens.All(token => token == source.Token)).IsTrue();
            await Assert.That(delayTokens.Count).IsEqualTo(2);
        }
    }

    [Test]
    public async Task A_Failed_Secure_Connection_Is_Reported_Again_Only_When_Its_Reason_Changes()
    {
        QueueHandler handler = new (new ([Failure(), SecureConnectionFailure("Untrusted"), SecureConnectionFailure("Untrusted"), Failure(), SecureConnectionFailure("Untrusted"), SecureConnectionFailure("Expired"), Answer(HttpStatusCode.OK)]));
        List<string> reasons = [];
        List<TimeSpan> delays = [];
        List<(int Attempt, TimeSpan Delay)> waits = [];

        using HttpClient client = new (handler);

        bool reachable = await MasterServerProbe.WaitUntilReachable(client, "https://localhost:5558", (delay, _) => { delays.Add(delay); return Task.CompletedTask; }, (attempt, delay) => waits.Add((attempt, delay)), reasons.Add, CancellationToken.None);

        using (Assert.Multiple())
        {
            await Assert.That(reachable).IsTrue();
            await Assert.That(reasons).IsEquivalentTo(new[] { "Untrusted", "Expired" }, CollectionOrdering.Matching);
            await Assert.That(waits.Select(wait => wait.Attempt)).IsEquivalentTo(new[] { 0, 1, 2, 3, 4, 5 }, CollectionOrdering.Matching);
            await Assert.That(delays.Select(delay => (int) delay.TotalSeconds)).IsEquivalentTo(new[] { 1, 2, 4, 8, 16, 30 }, CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task The_Wait_Has_No_Overall_Timeout()
    {
        Queue<Func<CancellationToken, HttpResponseMessage>> answers = new (Enumerable.Repeat(Answer(HttpStatusCode.ServiceUnavailable), 40));
        answers.Enqueue(Answer(HttpStatusCode.OK));

        QueueHandler handler = new (answers);
        List<TimeSpan> delays = [];

        using HttpClient client = new (handler);

        bool reachable = await MasterServerProbe.WaitUntilReachable(client, "localhost:5555", (delay, _) => { delays.Add(delay); return Task.CompletedTask; }, (_, _) => { }, _ => { }, CancellationToken.None);

        using (Assert.Multiple())
        {
            await Assert.That(reachable).IsTrue();
            await Assert.That(handler.RequestCount).IsEqualTo(41);
            await Assert.That(delays.Max()).IsEqualTo(TimeSpan.FromSeconds(30));
            await Assert.That(delays.TakeLast(35).All(delay => delay == TimeSpan.FromSeconds(30))).IsTrue();
        }
    }

    [Test]
    public async Task Cancelling_During_A_Delay_Ends_The_Wait()
    {
        QueueHandler handler = new (new (Enumerable.Repeat(Answer(HttpStatusCode.ServiceUnavailable), 10)));

        using CancellationTokenSource source = new ();
        using HttpClient client = new (handler);

        int delayCalls = 0;

        bool reachable = await MasterServerProbe.WaitUntilReachable(client, "localhost:5555", (_, _) =>
        {
            if (++delayCalls is 2)
            {
                source.Cancel();

                return Task.FromCanceled(source.Token);
            }

            return Task.CompletedTask;
        }, (_, _) => { }, _ => { }, source.Token);

        using (Assert.Multiple())
        {
            await Assert.That(reachable).IsFalse();
            await Assert.That(handler.RequestCount).IsEqualTo(2);
        }
    }

    [Test]
    public async Task Cancelling_During_A_Request_Ends_The_Wait()
    {
        using CancellationTokenSource source = new ();

        bool requestTokenCancelled = false;

        QueueHandler handler = new (new ([token =>
        {
            source.Cancel();

            requestTokenCancelled = token.IsCancellationRequested;

            throw new TaskCanceledException();
        }]));

        using HttpClient client = new (handler);

        int delayCalls = 0;
        int waitCalls = 0;

        bool reachable = await MasterServerProbe.WaitUntilReachable(client, "localhost:5555", (_, _) => { delayCalls++; return Task.CompletedTask; }, (_, _) => waitCalls++, _ => { }, source.Token);

        using (Assert.Multiple())
        {
            await Assert.That(reachable).IsFalse();
            await Assert.That(requestTokenCancelled).IsTrue();
            await Assert.That(waitCalls).IsEqualTo(0);
            await Assert.That(delayCalls).IsEqualTo(0);
        }
    }

    [Test]
    public async Task A_Request_Timeout_Keeps_Waiting()
    {
        QueueHandler handler = new (new ([_ => throw new TaskCanceledException(), Answer(HttpStatusCode.OK)]));
        List<TimeSpan> delays = [];
        List<(int Attempt, TimeSpan Delay)> waits = [];

        using HttpClient client = new (handler);

        bool reachable = await MasterServerProbe.WaitUntilReachable(client, "localhost:5555", (delay, _) => { delays.Add(delay); return Task.CompletedTask; }, (attempt, delay) => waits.Add((attempt, delay)), _ => { }, CancellationToken.None);

        using (Assert.Multiple())
        {
            await Assert.That(reachable).IsTrue();
            await Assert.That(handler.RequestCount).IsEqualTo(2);
            await Assert.That(waits).IsEquivalentTo(new[] { (0, TimeSpan.FromSeconds(1)) }, CollectionOrdering.Matching);
            await Assert.That(delays).IsEquivalentTo(new[] { TimeSpan.FromSeconds(1) }, CollectionOrdering.Matching);
        }
    }
}
