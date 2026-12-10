namespace COMPEL.Tests.Services.Supervision;

/// <summary>
///     Verifies the control plane client against a stand-in for the match server manager's socket.
/// </summary>
public sealed class ControlPlaneClientTests
{
    private const int ManagerProcessID = 4242;

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(2);

    [Test]
    public async Task A_Quit_Answered_Ending_Is_A_Success()
    {
        using StandInManager manager = new (async connection =>
        {
            await connection.Send($"hon-control-plane 1 manager {ManagerProcessID}\n");
            await connection.ReadRequest();
            await connection.Send("begin 1 Quit\nend 1 ending commands=1 unknown=0 failed=0 errors=0 warnings=0 lines=0 truncated=0 milliseconds=0\n");
        });

        await Assert.That(await manager.Client.RequestQuit(ManagerProcessID, Limit, CancellationToken.None)).IsTrue();
        await Assert.That(manager.Request).IsEqualTo("Quit");
    }

    [Test]
    public async Task A_Greeting_With_Another_Name_Fails()
    {
        using StandInManager manager = new (connection => connection.Send($"hon-control-plane 1 cowmaster {ManagerProcessID}\n"));

        await Assert.That(await manager.Client.RequestQuit(ManagerProcessID, Limit, CancellationToken.None)).IsFalse();
    }

    [Test]
    public async Task A_Greeting_With_Another_Process_Number_Fails()
    {
        using StandInManager manager = new (connection => connection.Send($"hon-control-plane 1 manager {ManagerProcessID + 1}\n"));

        await Assert.That(await manager.Client.RequestQuit(ManagerProcessID, Limit, CancellationToken.None)).IsFalse();
    }

    [Test]
    public async Task No_Socket_Fails()
    {
        string folder = Directory.CreateTempSubdirectory("control-plane-client-").FullName;

        try
        {
            await Assert.That(await new ControlPlaneClient(folder).RequestQuit(ManagerProcessID, Limit, CancellationToken.None)).IsFalse();
        }

        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Test]
    public async Task No_Greeting_Within_The_Limit_Fails()
    {
        using StandInManager manager = new (connection => Task.Delay(TimeSpan.FromSeconds(3)));

        await Assert.That(await manager.Client.RequestQuit(ManagerProcessID, TimeSpan.FromMilliseconds(300), CancellationToken.None)).IsFalse();
    }

    [Test]
    public async Task A_Status_Other_Than_Ending_Fails()
    {
        using StandInManager manager = new (async connection =>
        {
            await connection.Send($"hon-control-plane 1 manager {ManagerProcessID}\n");
            await connection.ReadRequest();
            await connection.Send("begin 1 Quit\nend 1 failed commands=1 unknown=0 failed=1 errors=0 warnings=0 lines=0 truncated=0 milliseconds=0\n");
        });

        await Assert.That(await manager.Client.RequestQuit(ManagerProcessID, Limit, CancellationToken.None)).IsFalse();
    }

    [Test]
    public async Task Followed_Lines_Are_Skipped()
    {
        using StandInManager manager = new (async connection =>
        {
            await connection.Send($"hon-control-plane 1 manager {ManagerProcessID}\n~ end 9 ok\n");
            await connection.ReadRequest();
            await connection.Send("~ a followed line\nbegin 1 Quit\n| a reply line\n~ end 3 ok\nend 1 ending commands=1 unknown=0 failed=0 errors=0 warnings=0 lines=1 truncated=0 milliseconds=0\n");
        });

        await Assert.That(await manager.Client.RequestQuit(ManagerProcessID, Limit, CancellationToken.None)).IsTrue();
    }

    [Test]
    public async Task A_Reply_After_The_Limit_Fails()
    {
        using StandInManager manager = new (async connection =>
        {
            await connection.Send($"hon-control-plane 1 manager {ManagerProcessID}\n");
            await connection.ReadRequest();
            await Task.Delay(TimeSpan.FromSeconds(1));
            await connection.Send("begin 1 Quit\nend 1 ending commands=1 unknown=0 failed=0 errors=0 warnings=0 lines=0 truncated=0 milliseconds=0\n");
        });

        await Assert.That(await manager.Client.RequestQuit(ManagerProcessID, TimeSpan.FromMilliseconds(300), CancellationToken.None)).IsFalse();
    }

    // A Listener On A Socket In A Scratch Folder, Which Serves One Connection With The Behaviour It Is Given
    private sealed class StandInManager : IDisposable
    {
        private readonly string folder = Directory.CreateTempSubdirectory("control-plane-client-").FullName;
        private readonly Socket listener = new (AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        private readonly Task serving;

        private volatile Connection? connection;

        public StandInManager(Func<Connection, Task> behaviour)
        {
            listener.Bind(new UnixDomainSocketEndPoint(Path.Combine(folder, "manager.sock")));
            listener.Listen(1);

            Client = new ControlPlaneClient(folder);

            serving = Serve(behaviour);
        }

        public ControlPlaneClient Client { get; }

        public string? Request => connection?.LastRequest;

        public void Dispose()
        {
            listener.Dispose();

            try { serving.Wait(TimeSpan.FromSeconds(5)); }
            catch (AggregateException) { }

            Directory.Delete(folder, recursive: true);
        }

        private async Task Serve(Func<Connection, Task> behaviour)
        {
            try
            {
                using Socket accepted = await listener.AcceptAsync();

                connection = new Connection(accepted);

                await behaviour(connection);
            }

            catch (Exception)
            {
                // The Client Closing Its Side Or The Test Ending Ends The Stand-In
            }
        }
    }

    private sealed class Connection(Socket socket)
    {
        public string? LastRequest { get; private set; }

        public async Task Send(string text)
            => await socket.SendAsync(Encoding.UTF8.GetBytes(text));

        public async Task ReadRequest()
        {
            byte[] buffer = new byte[256];
            int received = await socket.ReceiveAsync(buffer);

            LastRequest = Encoding.UTF8.GetString(buffer, 0, received).TrimEnd('\n');
        }
    }
}
