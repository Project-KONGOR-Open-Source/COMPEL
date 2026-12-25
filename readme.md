<h3>
    <p align="center">COMPEL</p>
    <p>Heroes Of Newerth match server launcher to connect to the Project KONGOR services.</p>
    <p>If you would like to support the development of this project and buy me a coffee, please consider one of the following options: <a href="https://github.com/sponsors/K-O-N-G-O-R">GitHub Sponsors</a>, <a href="https://www.patreon.com/newerth">Patreon</a>, <a href="https://paypal.me/MissingLinkMedia">PayPal</a>. 💚</p>
</h3>

<hr/>

<br/>

## Overview

COMPEL is a cross-platform, Native-AOT ASP.NET Core application that launches and supervises Heroes Of Newerth match servers on a host machine. Some of its functions are the following:

- synchronises the match server distribution from the CDN (incremental, hash-verified, atomic) into its own directory, then launches and supervises the Heroes Of Newerth match server manager process, restarting it if it exits unexpectedly
- runs a managed, cross-platform UDP proxy when enabled, forwarding the public game and voice ports to the local server ports and authenticating clients with the challenge protocol they require on that port range
- answers the master server's UDP latency pings
- exposes an HTTP management interface so it can be pinged for latency, queried by the master server, and managed remotely by the host operator

It ships as a single self-contained binary plus a self-describing `COMPEL.json`. The match server distribution is synchronised into the same directory as the executable.

## Configuration

All host-facing configuration lives in a single `COMPEL.json` beside the executable, in the self-documenting `{ "Value": …, "Description": … }` format. The release archives ship with a default one already in place; when it is missing (for example when running from source), COMPEL generates it on first run and stops so it can be edited. Every value is validated at startup, and all startup problems are reported together.

| Key                                      | Purpose                                                                                                                                                                                                                                                                                                                                                  |
| ---------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `UserName` / `Password`                  | The Project KONGOR host account credentials.                                                                                                                                                                                                                                                                                                             |
| `Instances`                              | Number of match server instances (1 … the number of logical processors COMPEL may use).                                                                                                                                                                                                                                                                  |
| `WarmInstancesTarget`                    | Number of instances kept warm and idle (0 to `Instances`); the rest sleep and wake on demand. Default `1`.                                                                                                                                                                                                                                               |
| `Gateway`                                | The address players reach the match servers at: `kongor.net`, `localhost`, `PUBLIC` (auto-detect public IP), an IP address, or a host name.                                                                                                                                                                                                              |
| `MasterServer`                           | Where COMPEL and its match server manager find NEXUS's master server: a host name or an IP address with an optional port, without a path (default `https://api.kongor.net`). With `https://` in front of it, they reach it over HTTPS, which needs a certificate from a public authority; with `http://` or nothing in front of it, they use plain HTTP. |
| `Location`                               | TMM region: `USW`, `USE`, `EU`, `AU`, `BR`, `RU`, `SEA`, or `NEWERTH`, which makes the match servers available to matches from every region.                                                                                                                                                                                                             |
| `ServerNamePrefix`                       | The base match server name. The instance index is appended.                                                                                                                                                                                                                                                                                              |
| `UseProxy`                               | Whether to run the proxy (public port remapping + client challenge authentication. Defaults to `true`).                                                                                                                                                                                                                                                  |
| `PortRangeOffset`                        | Offset into the game/voice port windows. It also moves the ping port and the match server manager's own port. `base + offset + instances` must stay within the 100-port window.                                                                                                                                                                          |
| `RuntimeArtefactsPath`                   | `DEFAULT` (the host account's profile) or a fully qualified path, on every platform. Each installation under one user needs its own.                                                                                                                                                                                                                     |
| `CDN`                                    | The CDN base address or URL (default `cdn.kongor.net`). Without a scheme, `localhost`, `127.0.0.1`, and `[::1]` use HTTP and every other address uses HTTPS.                                                                                                                                                                                             |
| `CDNSynchronisation`                     | Whether to synchronise the distribution from the CDN on startup. Set `false` to skip the initial synchronisation for development/testing (the `/sync` endpoint still works).                                                                                                                                                                             |
| `ManagementInterfaceAuthenticationToken` | Bearer token gating the management endpoints. Leave as `...` to disable remote management.                                                                                                                                                                                                                                                               |
| `ManagementInterfacePort`                | TCP port for the HTTP management interface. It is set in `COMPEL.json`, which holds its default.                                                                                                                                                                                                                                                         |

The logical processors COMPEL may use are those its processor affinity allows, not a setting in `COMPEL.json`. To limit them, start COMPEL with a processor affinity, with `taskset` on Linux or `start /affinity` on Windows: the Uptime Sentry Service passes it on to COMPEL, which passes it on to the match server manager and its match servers.

## Running

```
dotnet run --project source/COMPEL
```

The release archives ship with a default `COMPEL.json` next to the executable; when it is missing, COMPEL writes one on first run and exits. Set at least `UserName` and `Password`; set `ManagementInterfaceAuthenticationToken` to enable remote management, and, for a local setup, set `Gateway` and `MasterServer` to the local host's addresses. Then run COMPEL, which waits for the master server that `MasterServer` names: while it does not answer, COMPEL logs that it is not reachable yet and tries again at growing intervals, up to a limit, for as long as it takes, and Ctrl+C, or the stop signal a container sends, ends the wait. Logs are written to the console and to a single `COMPEL.log` beside the executable.

COMPEL does not require elevated privileges. It needs write access to its installation directory, because it mirrors the match server distribution into it and rewrites its own files during a self-update, and it refuses to start when that directory is not writable. No match server is bound to a processor of its own: the operating system schedules each of them across all the logical processors COMPEL may use. Neither COMPEL nor the match server manager assigns a process priority either, so no privileged operation is involved. The match server manager and its match servers write their runtime artefacts in the user directory COMPEL passes the match server manager with `-config`, which `RuntimeArtefactsPath` sets, on every platform, so COMPEL also refuses to start when it cannot write there.

## Crashes And Stopping

COMPEL starts as two processes in one console window. Running its executable starts the Uptime Sentry Service, which starts the real COMPEL as its child in the same terminal and waits for it. The service has no settings, no HTTP interface, and no output but a line, in the terminal and in `COMPEL.log`, each time it starts COMPEL again, and another if that start fails.

- **A crash of the match server manager** ends no match. COMPEL starts a new manager after its usual backoff, and passes it the processes of the installation that are still running. Each match server that survived is taken back by the new manager, so its match carries on and its players can rejoin.
- **A crash of COMPEL** ends no match either. The Uptime Sentry Service starts COMPEL again after a delay that grows while COMPEL keeps failing soon after its start, and the new COMPEL takes the matches back in the same way. The delays are held in `source/COMPEL/Services/Uptime/SentryDecision.cs`.
- **The console log and, on Linux, the error stream file** of a crashed match server manager, of one that exited with code 0 while COMPEL meant it to run, or of one that a COMPEL restarted after its own crash ended, are kept beside the new manager's under names with the time of its end. Those of a match server manager that exited with code 0 are kept under names of their own, as that code does not say whether it crashed, and only the most recent of each file under each kind of name are kept. The error stream file itself stays in place, since the match servers that survived keep writing to it once the new manager has emptied it. `source/COMPEL/Services/Supervision/KeptManagerLog.cs` holds the names and how many.
- **A deliberate end** is any end COMPEL chooses itself: a stop, a first run that wrote `COMPEL.json`, a configuration that fails its checks, a self-update, or a COMPEL refused because another one runs from the same directory. The Uptime Sentry Service ends with it and starts nothing again. A refused COMPEL leaves the installation alone, so the matches of the COMPEL that runs there play on. `source/COMPEL/Constants/ExitCodes.cs` holds the exit codes.

### Stopping

Ctrl+C, Ctrl+Break, closing the console window, and a stop signal each stop COMPEL, and a stop ends everything: the match server manager, every match server (matches in progress included), and the Uptime Sentry Service. A stop and a restart end the installation's processes in this order:

1. COMPEL asks the match server manager to quit through the engine's control plane. The manager orders its match servers to shut down, and exits only once every process it started has exited.
2. Once the manager has answered, COMPEL waits for it to exit, for as long as it takes, so a match server still finishing its match's replay holds the stop. If the manager does not answer, COMPEL kills it instead, with its process tree.
3. COMPEL then sweeps every process of the installation that is left, which ends whatever a manager that failed while ending left behind.

The limit on the manager's answer is held in `source/COMPEL/Services/Supervision/ManagerEnding.cs`. Closing the console window, a hang-up, and logging off force the end instead: everything ends within a few seconds, so a match's replay may be cut short, and closing the window ends a stop that a match server which never exits holds. A stop records no player leaves for the matches it ends. Killing the Uptime Sentry Service by force is not supported.

On Windows, COMPEL must run in a console, because Windows can send Ctrl+C only to a program that has one; running it without one is not supported. On Linux, stop signals need no terminal.

On Linux, the match server manager runs apart from COMPEL's terminal, as on Windows it runs in a console window of its own: the terminal shows only COMPEL's lines, and the keys typed there, Ctrl+C included, reach only COMPEL. `console.sh`, which the match server distribution puts in COMPEL's installation directory, lists and reaches the match server manager, its fork server, and each match server. Their own lines are in their log files, and what any of them writes straight to its error stream, such as a library's own messages, is kept in the error stream file beside the match server manager's console log. A dropped SSH session is a hang-up, which forces the end as above, unless COMPEL runs under a terminal multiplexer, such as `tmux`, or as a service.

### Synchronisation While Match Servers Run

The synchronisation at start-up, and the check for a newer COMPEL, are skipped while any process of the installation runs, so that the match server manager and every match server always run one build. COMPEL logs the skip and reports it in `/status`, and `/sync` refuses while any process of the installation runs, after it waits for any stop in progress to finish. The build that runs stays until the operator's next stop and start, or a synchronisation after a stop. After a skip, COMPEL advertises a version to the master server only when the local build matches the CDN's, and otherwise advertises none.

### Several Installations

Several installations may run on one machine, each from its own directory. A second installation needs its own:

- `PortRangeOffset`, larger than the first installation's `Instances`, so that its ping port, which comes first, stays clear of the first installation's match server ports;
- host account (`UserName` and `Password`), because NEXUS tells match server managers and match servers apart by their host account, so two installations that share one replace each other's sessions;
- `ManagementInterfacePort`, which `PortRangeOffset` does not move;
- `RuntimeArtefactsPath`, because by default two installations under one user write into the same user directory.

Nothing checks `ManagementInterfacePort` or `RuntimeArtefactsPath`: two installations that share them fail to bind or overwrite each other's logs. The engine's control plane sockets of each installation are kept apart by the installation's directory.

## Management Interface

| Method | Route                                                       | Authentication | Purpose                                                                                           |
| ------ | ----------------------------------------------------------- | -------------- | ------------------------------------------------------------------------------------------------- |
| `GET`  | `/ping`                                                     | none           | Latency probe.                                                                                    |
| `GET`  | `/health`, `/alive`                                         | none           | Readiness and liveness.                                                                           |
| `GET`  | `/status`                                                   | bearer         | Configuration, ports, distribution version, sync state, match server manager/proxy state, uptime. |
| `POST` | `/sync`                                                     | bearer         | Trigger a CDN re-synchronisation.                                                                 |
| `POST` | `/instances/start`, `/instances/stop`, `/instances/restart` | bearer         | Manage match server lifecycles.                                                                   |
| `POST` | `/proxy/restart`                                            | bearer         | Restart the UDP proxy forwarders.                                                                 |

Authenticate management requests with `Authorization: Bearer <ManagementInterfaceAuthenticationToken>`, using the `ManagementInterfaceAuthenticationToken` from `COMPEL.json`.

## Building & Publishing

Requires the .NET 11 SDK. A native, self-contained release is produced per platform via the publish profiles, or locally with the helper script (PowerShell 7+; on Windows, the Visual Studio C++ build tools are required for the Native AOT link step):

```
pwsh scripts/Publish-Native-AOT-Release.ps1
```

Tagged pushes (`vX.Y.Z`) trigger `.github/workflows/publish-releases.yml`, which builds all four platform targets (Windows and Linux, each × x64 and arm64) and attaches one zip per platform, each containing the binary and a default `COMPEL.json`, to a single GitHub Release.

## Testing

```
dotnet test --solution source/COMPEL.slnx
```

The `COMPEL.Tests` project (TUnit) covers the port arithmetic, match server manager arguments, configuration validation and loading, the ping and proxy-challenge wire formats, and the proxy relay over loopback. The `global.json` at the repository root selects the Microsoft Testing Platform runner that TUnit requires. `.github/workflows/run-unit-tests.yml` runs the suite on Windows and Linux for every pull request to `main`.

## Solution Layout

```
scripts/    Native AOT release helper
source/     COMPEL.slnx, Directory.Build.props/.targets, .editorconfig, the COMPEL project, and the COMPEL.Tests project
```

<br/>
