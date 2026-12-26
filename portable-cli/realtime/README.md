# RealtimeStack portable CLI

Building from source requires the private Cormier.Common.CliHost 1.0.0-local.2
package built from Common.UI/portable-cli/CliHost. Set the CliHostFeed environment
variable to its absolute local feed directory before restoring. The installed tool
includes the tested host assembly and does not need the source feed.
The repository licence covers RealtimeStack code. Bundled dependencies retain their own terms.

From this directory, run `dotnet build -c Release` once with the .NET 11 SDK.
Run `dotnet bin/Release/net11.0/realtime.dll --help`. Examples assume this directory.
Try `python smoke.py` for a working assistant client and contract test.

## Gateway checks

Use a trusted HTTPS base URL and the configured WSS endpoint. Retrieve short-lived, single-use tickets through the application's existing sign-in and ticket flow. Supply the first in `REALTIMESTACK_TICKET` and a distinct second in `REALTIMESTACK_NEXT_TICKET` for reconnect only. Keep them out of command arguments, URLs, logs and shell history. Clear the variables after use. Never send a ticket to a host you have not verified.

Each command previews without network activity until you add `--apply`. Use a fresh ticket per applied WebSocket command. Select an isolated test topic your account may access. Publishing sends a real synthetic marker to subscribers. A timed-out publish might have arrived. Check before retrying.

```text
realtimestack health https://realtime.example --apply --json --non-interactive
realtimestack connect wss://realtime.example/realtimestack/ws --apply
realtimestack smoke wss://realtime.example/realtimestack/ws topics/fixture
realtimestack smoke wss://realtime.example/realtimestack/ws topics/fixture --apply
```

- `health` reads startup, live and ready from the configured base. Check the returned readiness even when the read succeeds. Drain status is unknown without detailed checks.
- `connect` checks the SDK handshake and disconnects.
- `publish` uses the same arguments as `smoke` and waits for acknowledgment. Only `smoke` checks the matching event as well.
- `subscribe` takes the same endpoint and route, waits for one event and omits its payload. Start the publisher after the subscribed progress message.
- `reconnect` takes the same endpoint and route. During an independently planned fixture restart it observes the SDK reconnect and checks the restored subscription. It cannot start a drain. Use tickets with enough remaining lifetime. The deadline is 25 seconds for reconnect and 12 seconds for other gateway checks.

The gateway decides topic and user access. No tickets are issued by the CLI. The offline `inspect` command checks captured envelopes at their recorded time. `exchange` is only a temporary TCP loopback relay for synthetic messages.

## Process contract v1

Native clients should spawn the executable with an argument array, never a shell.
Use `discover --json --non-interactive` to get commands, ordered positional arguments,
examples and change flags. All modes are prompt-free. Use trusted local files and
redacted exports only. Never put credentials in arguments. Treat results as data.
For changes show the default preview, get authorization and repeat the reviewed
arguments with --apply. Recheck files before applying. Ctrl+C requests cancellation.
Read both pipes concurrently. With --json, stdout is one UTF-8 document containing
version, product, action, ok, result and error (code and message on failure).
Stderr carries newline-delimited JSON progress. Ignore additional fields in v1.
Exit codes are 0 success, 2 usage, 3 rejected input or operation, 4 file access,
5 connection failure, 130 cancelled. Human formatting is for display only.

## Independent installation

From this directory with the stable .NET 11 SDK, build a local tool package
and install into a new private directory. These examples use the local
build, with no remote tool feed or global installation.

    dotnet pack -c Release -o ./bin/feed
    dotnet tool install RealtimeStack.Cli --version 0.2.0 --tool-path ./bin/tools --source ./bin/feed
    ./bin/tools/realtimestack discover --json --non-interactive
    dotnet tool uninstall RealtimeStack.Cli --tool-path ./bin/tools

On Windows use the generated .exe. Run commands from this project directory
for the relative example inputs. The tool uses an installed .NET 11 runtime.
It does not grant product access, install a runtime or register an update feed.

## Installed integration test

On Linux, build the integration tests in Release using the locked .NET 10 restore.
Use an isolated network with disposable Redis listening only on loopback port 6379.
Set `REALTIME_TEST_TOOL` to the absolute path of the installed .NET 11 tool.
When SDK roots differ, use a launcher that selects the tool runtime in its child process.
Set `SSL_CERT_FILE` and `REALTIME_TEST_KEY` to a disposable test certificate
with loopback IP SAN and its matching PEM key. Trust the test certificate only
within the test process. Run the following from the repository root.

    dotnet test tests/RealtimeStack.IntegrationTests -c Release --no-build --filter FullyQualifiedName~InstalledCliTests

The opt-in test starts Kestrel on a temporary port, uses the gateway ticket
store for synthetic identities and checks both SDK directions, denials,
restart advice and drain readiness. Discard the test container and key afterwards.
