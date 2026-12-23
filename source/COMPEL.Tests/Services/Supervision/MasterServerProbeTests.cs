namespace COMPEL.Tests.Services.Supervision;

/// <summary>
///     Verifies the master server's health address, the start-up reachability check, and the lines its wait logs, using a stub message handler, or a listener on this computer for what a real connection gives.
/// </summary>
public sealed class MasterServerProbeTests
{
    private const string HTTPSAdvice = @"The Master Server Asks For HTTPS; Put ""https://"" In Front Of The Address In ""MasterServer"", Then Start COMPEL Again";

    private const string WaitExplanation = @"COMPEL Waits Until It Answers; Check ""MasterServer"" If It Should Already Be Running";

    private const string WaitExplanationAfterAnAnswer = @"COMPEL Waits Until It Answers With A Success Status; Check ""MasterServer"" If It Should Already Be Running";

    private static string SecureConnectionAdvice(string reason)
        => $@"No Secure Connection To The Master Server Could Be Made; If Its Certificate Was Refused, It Must Be Valid, Come From A Public Authority, And Name The Address In ""MasterServer""; The Reason Is: {reason}";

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

        (bool isReachable, _, string? advice) = await MasterServerProbe.Check(client, "localhost:5555", CancellationToken.None);

        using (Assert.Multiple())
        {
            await Assert.That(isReachable).IsTrue();
            await Assert.That(advice).IsNull();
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
            await Assert.That(await MasterServerProbe.Check(unavailable, "localhost:5555", CancellationToken.None)).IsEqualTo((false, "HTTP Status 503", null));
            await Assert.That(await MasterServerProbe.Check(throwing, "localhost:5555", CancellationToken.None)).IsEqualTo((false, null, null));
        }
    }

    [Test]
    [Arguments("http://example.com/health", "https://example.com/health", true)]
    [Arguments("http://example.com/health", "https://EXAMPLE.com:443/", true)]
    [Arguments("http://Example.com:5555/health", "https://example.com:5555/health", true)]
    [Arguments("http://example.com:443/health", "https://example.com/health", true)]
    [Arguments("http://b\u00fccher.example/health", "https://xn--bcher-kva.example/health", true)]
    [Arguments("http://example.com/health", "https://www.example.com/health", false)]
    [Arguments("http://example.com/health", "https://example.com:8443/health", false)]
    [Arguments("http://example.com/health", "https://example.com:80/health", false)]
    [Arguments("http://example.com:5555/health", "https://example.com/health", false)]
    [Arguments("http://example.com/health", "http://example.com/other", false)]
    [Arguments("https://example.com/health", "https://example.com/other", false)]
    public async Task The_Master_Server_Asks_For_HTTPS_Only_At_Its_Own_Host_And_Port(string requested, string target, bool asksForHTTPS)
    {
        await Assert.That(MasterServerProbe.AsksForHTTPS(new Uri(requested), new Uri(target))).IsEqualTo(asksForHTTPS);
    }

    [Test]
    [Arguments("example.com", "https://login.example.net/?token=secret", "https://login.example.net")]
    [Arguments("example.com", "https://user:secret@login.example.net:8443/secret#secret", "https://login.example.net:8443")]
    [Arguments("example.com", "https://www.example.com/health", "https://www.example.com")]
    [Arguments("example.com:5555", "https://example.com/health", "https://example.com")]
    [Arguments("example.com:5555", "/other?token=secret", "http://example.com:5555")]
    [Arguments("example.com:5555", "other?token=secret", "http://example.com:5555")]
    [Arguments("example.com:5555", "//login.example.net/?token=secret", "http://login.example.net")]
    [Arguments("https://example.com", "https://example.com/other", "https://example.com")]
    [Arguments("https://example.com", "https://login.example.net/", "https://login.example.net")]
    [Arguments("https://example.com:5558", "/other?token=secret", "https://example.com:5558")]
    public async Task Any_Other_Redirect_Gives_No_Advice_And_Names_Only_The_Place_It_Leads_To(string masterServer, string location, string place)
    {
        using HttpClient client = new (new StubHandler(_ => RedirectTo(location)));

        await Assert.That(await MasterServerProbe.Check(client, masterServer, CancellationToken.None)).IsEqualTo((false, $@"HTTP Status 308 And A Redirect To ""{place}""", null));
    }

    [Test]
    [Arguments(null)]
    [Arguments("https://")]
    public async Task A_Redirect_Without_A_Target_Gives_Its_Status_Only(string? location)
    {
        using HttpClient client = new (new StubHandler(_ => RedirectTo(location)));

        await Assert.That(await MasterServerProbe.Check(client, "example.com", CancellationToken.None)).IsEqualTo((false, "HTTP Status 308", null));
    }

    private static HttpResponseMessage RedirectTo(string? location)
    {
        HttpResponseMessage response = new (HttpStatusCode.PermanentRedirect);

        if (location is not null)
            response.Headers.TryAddWithoutValidation("Location", location);

        return response;
    }

    // Answers One Connection On A Port The Operating System Chooses, And Gives What COMPEL's Own Client Finds There
    private static async Task<(bool IsReachable, string? Answer, string? Advice)> CheckListener(string scheme, Func<NetworkStream, Task> answer)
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

        using HttpClient client = MasterServerProbe.CreateClient();

        (bool IsReachable, string? Answer, string? Advice) result = await MasterServerProbe.Check(client, $"{scheme}://{listener.LocalEndpoint}", CancellationToken.None);

        await server.WaitAsync(TimeSpan.FromSeconds(10));

        // A Redirect Back To The Listener Would Be A Second Connection
        await Assert.That(listener.Pending()).IsFalse();

        return result;
    }

    private static Func<NetworkStream, Task> PlainAnswer(HttpStatusCode statusCode, string headers = "") => async stream =>
    {
        // Closing The Connection With The Request Unread Would Reset It Before The Answer Arrives
        await stream.ReadAtLeastAsync(new byte[4096], 1);
        await stream.WriteAsync(Encoding.UTF8.GetBytes($"HTTP/1.1 {(int) statusCode} {statusCode}\r\n{headers}Content-Length: 0\r\nConnection: close\r\n\r\n"));
    };

    [Test]
    [Arguments(HttpStatusCode.MovedPermanently)]
    [Arguments(HttpStatusCode.Found)]
    [Arguments(HttpStatusCode.TemporaryRedirect)]
    [Arguments(HttpStatusCode.PermanentRedirect)]
    public async Task A_Redirect_To_HTTPS_At_The_Same_Place_Gives_Advice_And_Is_Not_Followed(HttpStatusCode statusCode)
    {
        (bool IsReachable, string? Answer, string? Advice) result = await CheckListener("http", stream => PlainAnswer(statusCode, $"Location: https://{stream.Socket.LocalEndPoint}/health?token=secret\r\n")(stream));

        await Assert.That(result).IsEqualTo((false, $"HTTP Status {(int) statusCode}", HTTPSAdvice));
    }

    [Test]
    [Arguments("https")]
    [Arguments("http")]
    public async Task A_Redirect_To_Another_Port_Gives_No_Advice_And_Is_Not_Followed(string targetScheme)
    {
        using TcpListener target = new (IPAddress.Loopback, 0);

        target.Start();

        string place = $"{targetScheme}://{target.LocalEndpoint}";

        (bool IsReachable, string? Answer, string? Advice) result = await CheckListener("http", PlainAnswer(HttpStatusCode.TemporaryRedirect, $"Location: {place}/health?token=secret\r\n"));

        using (Assert.Multiple())
        {
            await Assert.That(result).IsEqualTo((false, $@"HTTP Status 307 And A Redirect To ""{place}""", null));
            await Assert.That(target.Pending()).IsFalse();
        }
    }

    // These Names Pass As Part Of An Address, But Have No ASCII Form; The First Has None Only With Globalisation Data, And The Last Only Without Them, Which Is How COMPEL Runs
    [Test]
    [Arguments("\u00fc-.example")]
    [Arguments("xn--\u00fc.example")]
    [Arguments("\u05d0\u05d11.example")]
    public async Task A_Redirect_To_A_Host_Without_An_ASCII_Form_Gives_No_Advice(string host)
    {
        (bool IsReachable, string? Answer, string? Advice) result = await CheckListener("http", PlainAnswer(HttpStatusCode.Found, $"Location: https://{host}/?token=secret\r\n"));

        await Assert.That(result).IsEqualTo((false, $@"HTTP Status 302 And A Redirect To ""https://{host}""", null));
    }

    [Test]
    [Arguments(HttpStatusCode.OK, true)]
    [Arguments(HttpStatusCode.NotFound, false)]
    [Arguments(HttpStatusCode.ServiceUnavailable, false)]
    public async Task Only_A_Success_Status_Is_Reachable(HttpStatusCode statusCode, bool isReachable)
    {
        await Assert.That(await CheckListener("http", PlainAnswer(statusCode))).IsEqualTo((isReachable, $"HTTP Status {(int) statusCode}", null));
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

        (bool IsReachable, string? Answer, string? Advice) result = await CheckListener("https", async stream =>
        {
            await using SslStream secureStream = new (stream);

            await secureStream.AuthenticateAsServerAsync(certificate);
        });

        await Assert.That(result).IsEqualTo((false, null, SecureConnectionAdvice("The remote certificate is invalid because of errors in the certificate chain: UntrustedRoot")));
    }

    [Test]
    public async Task An_HTTPS_Request_Answered_Over_Plain_HTTP_Is_Reported_With_Its_Reason()
    {
        await Assert.That(await CheckListener("https", PlainAnswer(HttpStatusCode.BadRequest))).IsEqualTo((false, null, SecureConnectionAdvice("Cannot determine the frame size or a corrupted frame was received.")));
    }

    [Test]
    public async Task A_Refused_Plain_HTTP_Connection_Gives_No_Advice()
    {
        // A Port That Is Bound But Not Listened On Refuses Every Connection, And No Other Program Can Take It Meanwhile
        using Socket socket = new (AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));

        using HttpClient client = MasterServerProbe.CreateClient();

        await Assert.That(await MasterServerProbe.Check(client, $"{socket.LocalEndPoint}", CancellationToken.None)).IsEqualTo((false, null, null));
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
        List<string> lines = [];

        using HttpClient client = new (handler);

        bool reachable = await MasterServerProbe.WaitUntilReachable(client, "localhost:5555", (delay, _) => { delays.Add(delay); return Task.CompletedTask; }, lines.Add, CancellationToken.None);

        using (Assert.Multiple())
        {
            await Assert.That(reachable).IsTrue();
            await Assert.That(handler.RequestCount).IsEqualTo(1);
            await Assert.That(lines).IsEmpty();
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
        List<string> lines = [];

        using HttpClient client = new (handler);

        bool reachable = await MasterServerProbe.WaitUntilReachable(client, "localhost:5555", (delay, token) => { delays.Add(delay); delayTokens.Add(token); return Task.CompletedTask; }, lines.Add, source.Token);

        using (Assert.Multiple())
        {
            await Assert.That(reachable).IsTrue();
            await Assert.That(handler.RequestCount).IsEqualTo(3);
            await Assert.That(lines).IsEquivalentTo(new[]
            {
                @"The Master Server At ""http://localhost:5555/health"" Is Not Reachable Yet, Since It Answered With HTTP Status 503; Trying Again In 1 Second(s)",
                WaitExplanationAfterAnAnswer,
                @"The Master Server At ""http://localhost:5555/health"" Is Not Reachable Yet; Trying Again In 2 Second(s)"
            }, CollectionOrdering.Matching);
            await Assert.That(delays).IsEquivalentTo(new[] { TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2) }, CollectionOrdering.Matching);
            await Assert.That(delayTokens.All(token => token == source.Token)).IsTrue();
            await Assert.That(delayTokens.Count).IsEqualTo(2);
        }
    }

    [Test]
    public async Task A_Failed_Secure_Connection_Is_Logged_Again_Only_When_Its_Reason_Changes()
    {
        QueueHandler handler = new (new ([Failure(), SecureConnectionFailure("Untrusted"), SecureConnectionFailure("Untrusted"), Failure(), SecureConnectionFailure("Untrusted"), SecureConnectionFailure("Expired"), Answer(HttpStatusCode.OK)]));
        List<TimeSpan> delays = [];
        List<string> lines = [];

        using HttpClient client = new (handler);

        bool reachable = await MasterServerProbe.WaitUntilReachable(client, "https://localhost:5558", (delay, _) => { delays.Add(delay); return Task.CompletedTask; }, lines.Add, CancellationToken.None);

        static string Waiting(int seconds) => $@"The Master Server At ""https://localhost:5558/health"" Is Not Reachable Yet; Trying Again In {seconds} Second(s)";

        using (Assert.Multiple())
        {
            await Assert.That(reachable).IsTrue();
            await Assert.That(lines).IsEquivalentTo(new[] { Waiting(1), WaitExplanation, SecureConnectionAdvice("Untrusted"), Waiting(2), Waiting(4), Waiting(8), Waiting(16), SecureConnectionAdvice("Expired"), Waiting(30) }, CollectionOrdering.Matching);
            await Assert.That(delays.Select(delay => (int) delay.TotalSeconds)).IsEquivalentTo(new[] { 1, 2, 4, 8, 16, 30 }, CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task The_Advice_About_HTTPS_Is_Logged_Again_Only_After_Another_Reason()
    {
        static HttpResponseMessage Redirect(CancellationToken cancellationToken) => RedirectTo("https://localhost/health");

        QueueHandler handler = new (new ([Redirect, Redirect, Failure(), Redirect, SecureConnectionFailure("Untrusted"), Redirect, Answer(HttpStatusCode.OK)]));
        List<string> lines = [];

        using HttpClient client = new (handler);

        bool reachable = await MasterServerProbe.WaitUntilReachable(client, "localhost", (_, _) => Task.CompletedTask, lines.Add, CancellationToken.None);

        static string Waiting(int seconds) => $@"The Master Server At ""http://localhost/health"" Is Not Reachable Yet; Trying Again In {seconds} Second(s)";
        static string Redirected(int seconds) => $@"The Master Server At ""http://localhost/health"" Is Not Reachable Yet, Since It Answered With HTTP Status 308; Trying Again In {seconds} Second(s)";

        using (Assert.Multiple())
        {
            await Assert.That(reachable).IsTrue();
            await Assert.That(lines).IsEquivalentTo(new[] { HTTPSAdvice, Redirected(1), WaitExplanationAfterAnAnswer, Redirected(2), Waiting(4), Redirected(8), SecureConnectionAdvice("Untrusted"), Waiting(16), HTTPSAdvice, Redirected(30) }, CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task A_Redirect_Elsewhere_Is_Logged_With_The_Place_It_Leads_To()
    {
        QueueHandler handler = new (new ([_ => RedirectTo("https://login.example.net/?token=secret"), Answer(HttpStatusCode.OK)]));
        List<string> lines = [];

        using HttpClient client = new (handler);

        await MasterServerProbe.WaitUntilReachable(client, "example.com", (_, _) => Task.CompletedTask, lines.Add, CancellationToken.None);

        await Assert.That(lines).IsEquivalentTo(new[]
        {
            @"The Master Server At ""http://example.com/health"" Is Not Reachable Yet, Since It Answered With HTTP Status 308 And A Redirect To ""https://login.example.net""; Trying Again In 1 Second(s)",
            WaitExplanationAfterAnAnswer
        }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_Redirect_To_A_Host_Without_An_ASCII_Form_Is_Waited_Out()
    {
        QueueHandler handler = new (new ([_ => RedirectTo("https://xn--\u00fc.example/?token=secret"), Answer(HttpStatusCode.OK)]));
        List<string> lines = [];

        using HttpClient client = new (handler);

        bool reachable = await MasterServerProbe.WaitUntilReachable(client, "example.com", (_, _) => Task.CompletedTask, lines.Add, CancellationToken.None);

        using (Assert.Multiple())
        {
            await Assert.That(reachable).IsTrue();
            await Assert.That(lines).IsEquivalentTo(new[]
            {
                "The Master Server At \"http://example.com/health\" Is Not Reachable Yet, Since It Answered With HTTP Status 308 And A Redirect To \"https://xn--\u00fc.example\"; Trying Again In 1 Second(s)",
                WaitExplanationAfterAnAnswer
            }, CollectionOrdering.Matching);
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

        bool reachable = await MasterServerProbe.WaitUntilReachable(client, "localhost:5555", (delay, _) => { delays.Add(delay); return Task.CompletedTask; }, _ => { }, CancellationToken.None);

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
        }, _ => { }, source.Token);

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
        List<string> lines = [];

        bool reachable = await MasterServerProbe.WaitUntilReachable(client, "localhost:5555", (_, _) => { delayCalls++; return Task.CompletedTask; }, lines.Add, source.Token);

        using (Assert.Multiple())
        {
            await Assert.That(reachable).IsFalse();
            await Assert.That(requestTokenCancelled).IsTrue();
            await Assert.That(lines).IsEmpty();
            await Assert.That(delayCalls).IsEqualTo(0);
        }
    }

    [Test]
    public async Task A_Request_Timeout_Keeps_Waiting()
    {
        QueueHandler handler = new (new ([_ => throw new TaskCanceledException(), Answer(HttpStatusCode.OK)]));
        List<TimeSpan> delays = [];
        List<string> lines = [];

        using HttpClient client = new (handler);

        bool reachable = await MasterServerProbe.WaitUntilReachable(client, "localhost:5555", (delay, _) => { delays.Add(delay); return Task.CompletedTask; }, lines.Add, CancellationToken.None);

        using (Assert.Multiple())
        {
            await Assert.That(reachable).IsTrue();
            await Assert.That(handler.RequestCount).IsEqualTo(2);
            await Assert.That(lines).IsEquivalentTo(new[] { @"The Master Server At ""http://localhost:5555/health"" Is Not Reachable Yet; Trying Again In 1 Second(s)", WaitExplanation }, CollectionOrdering.Matching);
            await Assert.That(delays).IsEquivalentTo(new[] { TimeSpan.FromSeconds(1) }, CollectionOrdering.Matching);
        }
    }
}
