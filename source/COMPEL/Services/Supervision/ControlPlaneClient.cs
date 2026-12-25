namespace COMPEL.Services.Supervision;

/// <summary>
///     Speaks the control plane protocol of a match server manager over its socket, for the one request COMPEL needs: that the manager quit.
/// </summary>
public sealed class ControlPlaneClient(string socketFolder)
{
    private const string QuitRequest = "Quit";

    /// <summary>
    ///     Connects to the manager's socket, checks its greeting, sends <c>Quit</c>, and waits for the end line of the reply.
    ///     Returns <see langword="true"/> only for the greeting of a manager with the given process number and an end line whose status is "ending", all within the limit.
    ///     Any failure, timeout, or cancellation returns <see langword="false"/>.
    /// </summary>
    public async Task<bool> RequestQuit(int managerProcessID, TimeSpan limit, CancellationToken cancellationToken)
    {
        using CancellationTokenSource limitSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        limitSource.CancelAfter(limit);

        try
        {
            using Socket socket = new (AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);

            await socket.ConnectAsync(new UnixDomainSocketEndPoint(Path.Combine(socketFolder, "manager.sock")), limitSource.Token).ConfigureAwait(false);

            LineReader reader = new (socket);

            if (await reader.ReadLine(limitSource.Token).ConfigureAwait(false) != $"hon-control-plane 1 manager {managerProcessID}")
                return false;

            await socket.SendAsync(Encoding.UTF8.GetBytes($"{QuitRequest}\n"), SocketFlags.None, limitSource.Token).ConfigureAwait(false);

            while (await reader.ReadLine(limitSource.Token).ConfigureAwait(false) is string line)
            {
                if (line.StartsWith("end ", StringComparison.Ordinal) is false)
                    continue;

                // The End Line Is "end <n> <status> ...", And The Status Is Its Third Field
                string[] fields = line.Split(' ');

                return fields.Length > 2 && fields[2] == "ending";
            }

            return false;
        }

        catch (Exception)
        {
            return false;
        }
    }

    private sealed class LineReader(Socket socket)
    {
        private readonly byte[] buffer = new byte[4096];
        private readonly List<byte> pending = [];

        // Returns NULL When The Connection Closes Before A Whole Line Arrives
        public async Task<string?> ReadLine(CancellationToken cancellationToken)
        {
            while (true)
            {
                int end = pending.IndexOf((byte) '\n');

                if (end >= 0)
                {
                    string line = Encoding.UTF8.GetString([.. pending.GetRange(0, end)]).TrimEnd('\r');

                    pending.RemoveRange(0, end + 1);

                    return line;
                }

                int received = await socket.ReceiveAsync(buffer, SocketFlags.None, cancellationToken).ConfigureAwait(false);

                if (received == 0)
                    return null;

                pending.AddRange(buffer.AsSpan(0, received));
            }
        }
    }
}
