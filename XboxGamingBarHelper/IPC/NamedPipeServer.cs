using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NLog;

namespace XboxGamingBarHelper.IPC
{
    /// <summary>
    /// Named Pipe server for IPC with the widget(s).
    /// Uses proper ACLs to allow UWP apps to connect (even when helper is elevated).
    ///
    /// The helper has admin rights and does what it is asked here, so only the widget may ask:
    /// a new connection is closed unless <see cref="WidgetIdentity"/> recognizes it.
    ///
    /// Multi-client (task #12): with the desktop app and the Game Bar widget
    /// split into separate processes, BOTH connect here. Property pushes are
    /// broadcast to every client (which keeps the two UIs in sync for free);
    /// request responses are routed back to the client that sent the request
    /// via a RequestId → client map, so no call site had to change. Widget-side
    /// RequestIds are seeded per process so two clients can't collide.
    /// </summary>
    public class NamedPipeServer : IDisposable
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

        /// <summary>
        /// Pipe name - simple name without LOCAL\ prefix
        /// The ACLs handle UWP access permissions
        /// </summary>
        public const string PipeName = "GoTweaksHelper";

        /// <summary>
        /// Full pipe path for display/debugging
        /// </summary>
        public static readonly string FullPipePath = $"\\\\.\\pipe\\{PipeName}";

        /// <summary>
        /// Widget + desktop app + one spare for reconnect churn.
        /// </summary>
        private const int MaxClients = 4;

        /// <summary>
        /// The widget sends its first request right after connecting. Who the client is can't be
        /// checked before that, and a silent one must not keep one of the few connections.
        /// </summary>
        private const int FirstMessageTimeoutMs = 30000;

        private sealed class ClientConnection
        {
            public int Id;
            public NamedPipeServerStream Stream;
            public StreamReader Reader;
            public StreamWriter Writer;
            public readonly object WriteLock = new object();
        }

        private readonly List<ClientConnection> _clients = new List<ClientConnection>();
        private readonly object _clientsLock = new object();
        private int _nextClientId;

        // RequestId → client that sent it, so SendMessage can route the
        // response without any call-site changes. Bounded: entries are removed
        // when the response goes out, and the queue prunes leaks from requests
        // that never get a reply.
        private readonly ConcurrentDictionary<int, ClientConnection> _pendingRequestClients = new ConcurrentDictionary<int, ClientConnection>();
        private readonly ConcurrentQueue<int> _pendingRequestOrder = new ConcurrentQueue<int>();
        private const int MaxPendingRequestEntries = 512;

        private static readonly Regex RequestIdRegex = new Regex(@"""RequestId""\s*:\s*(\d+)", RegexOptions.Compiled);

        private CancellationTokenSource _cancellationTokenSource;
        private Task _listenerTask;
        private bool _isDisposed;

        /// <summary>
        /// Event raised when a message is received from a widget client
        /// </summary>
        public event EventHandler<PipeMessageEventArgs> MessageReceived;

        /// <summary>
        /// Event raised when a widget client connects
        /// </summary>
        public event EventHandler Connected;

        /// <summary>
        /// Event raised when a widget client disconnects
        /// </summary>
        public event EventHandler Disconnected;

        /// <summary>
        /// Whether at least one client is currently connected
        /// </summary>
        public bool IsConnected
        {
            get
            {
                lock (_clientsLock)
                {
                    return _clients.Any(c => c.Stream?.IsConnected == true);
                }
            }
        }

        /// <summary>
        /// Starts the pipe server and begins listening for connections
        /// </summary>
        public void Start()
        {
            if (_listenerTask != null)
            {
                Logger.Warn("Pipe server already started");
                return;
            }

            _cancellationTokenSource = new CancellationTokenSource();
            _listenerTask = Task.Run(() => AcceptLoop(_cancellationTokenSource.Token));
            Logger.Info($"Named pipe server started: {FullPipePath}");
        }

        /// <summary>
        /// Stops the pipe server
        /// </summary>
        public void Stop()
        {
            Logger.Info("Stopping pipe server...");
            _cancellationTokenSource?.Cancel();

            List<ClientConnection> clients;
            lock (_clientsLock)
            {
                clients = new List<ClientConnection>(_clients);
                _clients.Clear();
            }
            foreach (var client in clients)
            {
                CloseClient(client, notify: false);
            }

            try
            {
                _listenerTask?.Wait(TimeSpan.FromSeconds(2));
            }
            catch { }

            _listenerTask = null;
            Logger.Info("Pipe server stopped");
        }

        /// <summary>
        /// Sends a message to widget clients. Messages carrying a RequestId we
        /// saw arrive from a specific client are routed back to that client
        /// only (request/response); everything else is broadcast to all
        /// connected clients (property pushes — keeps multiple UIs in sync).
        /// </summary>
        public bool SendMessage(string message)
        {
            // Response routing: match the RequestId back to its source client.
            var match = RequestIdRegex.Match(message);
            if (match.Success
                && int.TryParse(match.Groups[1].Value, out int requestId)
                && requestId > 0
                && _pendingRequestClients.TryRemove(requestId, out var sourceClient))
            {
                if (SendToClient(sourceClient, message))
                {
                    return true;
                }
                // Source client died before its response — nothing useful to do.
                Logger.Debug($"Response for request {requestId} dropped (client {sourceClient.Id} gone)");
                return false;
            }

            // Broadcast path.
            List<ClientConnection> clients;
            lock (_clientsLock)
            {
                clients = new List<ClientConnection>(_clients);
            }

            if (clients.Count == 0)
            {
                Logger.Debug("Cannot send message - not connected");
                return false;
            }

            bool anySent = false;
            foreach (var client in clients)
            {
                anySent |= SendToClient(client, message);
            }
            return anySent;
        }

        /// <summary>
        /// Broadcasts to every connected client EXCEPT the given one, skipping
        /// the RequestId response routing. Used to forward one client's
        /// property Set to the other client(s) so multiple UIs stay in sync —
        /// the property layer suppresses its own remote-sync on pipe-originated
        /// Sets (echo-loop prevention), so without this the second UI never
        /// hears about changes made in the first.
        /// </summary>
        public void BroadcastExcept(int excludeClientId, string message)
        {
            List<ClientConnection> clients;
            lock (_clientsLock)
            {
                clients = new List<ClientConnection>(_clients);
            }

            foreach (var client in clients)
            {
                if (client.Id == excludeClientId)
                {
                    continue;
                }
                SendToClient(client, message);
            }
        }

        private bool SendToClient(ClientConnection client, string message)
        {
            if (client?.Stream?.IsConnected != true)
            {
                return false;
            }

            try
            {
                lock (client.WriteLock)
                {
                    client.Writer?.WriteLine(message);
                    client.Writer?.Flush();
                }
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error($"Error sending message to client {client.Id}: {ex.Message}");
                RemoveClient(client);
                return false;
            }
        }

        /// <summary>
        /// Accept loop — keeps a listening pipe instance available and spawns a
        /// read task per connected client.
        /// </summary>
        private void AcceptLoop(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                NamedPipeServerStream pipe = null;
                try
                {
                    pipe = CreatePipeWithSecurity();
                    Logger.Info("Waiting for widget connection...");
                    pipe.WaitForConnection();

                    if (cancellationToken.IsCancellationRequested)
                    {
                        pipe.Dispose();
                        break;
                    }

                    var client = new ClientConnection
                    {
                        Id = Interlocked.Increment(ref _nextClientId),
                        Stream = pipe,
                        Reader = new StreamReader(pipe, Encoding.UTF8),
                        Writer = new StreamWriter(pipe, Encoding.UTF8) { AutoFlush = false },
                    };

                    Task.Run(() => ServeClient(client, cancellationToken));
                }
                catch (OperationCanceledException)
                {
                    try { pipe?.Dispose(); } catch { }
                    break;
                }
                catch (IOException ex)
                {
                    try { pipe?.Dispose(); } catch { }
                    if (cancellationToken.IsCancellationRequested) break;
                    // NOT just shutdown: "all pipe instances are busy" lands here when
                    // zombie clients (suspended UWP widgets whose streams never close, so
                    // ReadLine blocks forever and RemoveClient never runs) have consumed
                    // every instance. This used to be a Debug log with no sleep — a silent
                    // tight spin where the helper looked alive but no widget could ever
                    // connect again (field wedge 2026-07-27). Log it visibly, reclaim
                    // instances, and pace the loop.
                    Logger.Warn($"Pipe server cannot listen ({ex.Message}); reclaiming instances");
                    ReclaimPipeInstances();
                    Thread.Sleep(1000);
                }
                catch (Exception ex)
                {
                    Logger.Error($"Pipe server accept error: {ex.Message}");
                    try { pipe?.Dispose(); } catch { }
                    // Brief delay so a persistent failure can't spin the loop.
                    if (!cancellationToken.IsCancellationRequested)
                    {
                        Thread.Sleep(500);
                    }
                }
            }
            Logger.Info("Pipe server accept loop exited");
        }

        /// <summary>
        /// Frees pipe instances when a new listener can't be created: first closes clients
        /// whose stream already reads as disconnected, and if none were found while the
        /// client list is full, closes the OLDEST client — a suspended UWP widget reads as
        /// "connected" forever, while a genuinely live client just reconnects within
        /// seconds (the widget retries on disconnect). Closing the stream also unblocks
        /// that client's stuck ReadLine so its read task can exit.
        /// </summary>
        private void ReclaimPipeInstances()
        {
            List<ClientConnection> toClose = new List<ClientConnection>();
            lock (_clientsLock)
            {
                foreach (var c in _clients)
                {
                    bool connected;
                    try { connected = c.Stream?.IsConnected == true; }
                    catch { connected = false; }
                    if (!connected) toClose.Add(c);
                }
                if (toClose.Count == 0 && _clients.Count >= MaxClients - 1 && _clients.Count > 0)
                {
                    toClose.Add(_clients[0]); // oldest — most likely the zombie
                }
            }
            foreach (var c in toClose)
            {
                Logger.Warn($"Reclaiming pipe instance from client {c.Id}");
                RemoveClient(c);
            }
        }

        /// <summary>
        /// Restarts the accept loop if it exited without a shutdown being requested (an
        /// unforeseen escape from AcceptLoop would otherwise leave the helper permanently
        /// unreachable while every other subsystem keeps running). Called periodically from
        /// the helper's heartbeat path; cheap when healthy.
        /// </summary>
        public void EnsureListening()
        {
            if (_isDisposed) return;
            var task = _listenerTask;
            var cts = _cancellationTokenSource;
            if (task == null || cts == null || cts.IsCancellationRequested) return;
            if (!task.IsCompleted) return;

            Logger.Error("Pipe server listener task exited unexpectedly; restarting accept loop");
            _listenerTask = Task.Run(() => AcceptLoop(cts.Token));
        }

        /// <summary>
        /// Creates a named pipe server instance with security that allows UWP apps to connect
        /// </summary>
        private NamedPipeServerStream CreatePipeWithSecurity()
        {
            var pipeSecurity = new PipeSecurity();
            using (var identity = WindowsIdentity.GetCurrent())
            {
                // Full control includes offering this pipe to clients. The owner is the
                // Administrators group while the helper has admin rights.
                pipeSecurity.AddAccessRule(new PipeAccessRule(identity.Owner, PipeAccessRights.FullControl, AccessControlType.Allow));

                // The widget runs in a sandbox. It needs both: the user's right to connect, and
                // that of its own sandbox. This doesn't let other sandboxed apps in.
                pipeSecurity.AddAccessRule(new PipeAccessRule(identity.User, PipeAccessRights.ReadWrite, AccessControlType.Allow));
                pipeSecurity.AddAccessRule(new PipeAccessRule(WidgetIdentity.GetAccount(), PipeAccessRights.ReadWrite, AccessControlType.Allow));
            }

            return new NamedPipeServerStream(
                PipeName,
                PipeDirection.InOut,
                MaxClients,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous,
                4096, // inBufferSize
                4096, // outBufferSize
                pipeSecurity);
        }

        /// <summary>
        /// Checks who connected and then handles the messages, if it is the widget.
        /// </summary>
        private void ServeClient(ClientConnection client, CancellationToken cancellationToken)
        {
            string firstLine;
            try
            {
                firstLine = ReadFirstLine(client);
                if (firstLine == null)
                {
                    // Another helper only looks whether this one still answers (IncumbentPipeResponds).
                    Logger.Debug($"Client {client.Id} disconnected without a request");
                    DisposeStreams(client);
                    return;
                }
                if (!WidgetIdentity.IsWidget(client.Stream))
                {
                    Logger.Warn($"Client {client.Id} is not the GoTweaks widget, its request is ignored");
                    DisposeStreams(client);
                    return;
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"Client {client.Id} could not be checked, connection closed: {ex.Message}");
                DisposeStreams(client);
                return;
            }

            int clientCount;
            lock (_clientsLock)
            {
                _clients.Add(client);
                clientCount = _clients.Count;
            }
            Logger.Info($"Widget connected via named pipe (client {client.Id}, {clientCount} connected)");

            try { Connected?.Invoke(this, EventArgs.Empty); }
            catch (Exception ex) { Logger.Error($"Connected handler failed: {ex.Message}"); }

            ReadMessages(client, firstLine, cancellationToken);
        }

        private static string ReadFirstLine(ClientConnection client)
        {
            // Closing the pipe is the only way to end a read that waits.
            using (new Timer(_ => DisposeStreams(client), null, FirstMessageTimeoutMs, Timeout.Infinite))
            {
                return client.Reader.ReadLine();
            }
        }

        /// <summary>
        /// Handles the messages of one connected client, starting with the one already read
        /// </summary>
        private void ReadMessages(ClientConnection client, string line, CancellationToken cancellationToken)
        {
            try
            {
                // Not "while connected": a request sent right before disconnecting counts too.
                for (; line != null && !cancellationToken.IsCancellationRequested; line = client.Reader.ReadLine())
                {
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        Logger.Debug($"Received from client {client.Id}: {line.Substring(0, Math.Min(100, line.Length))}...");
                        TrackRequestSource(client, line);
                        MessageReceived?.Invoke(this, new PipeMessageEventArgs(line, client.Id));
                    }
                }
            }
            catch (IOException)
            {
                // Normal disconnection
            }
            catch (ObjectDisposedException)
            {
                // Closed during shutdown
            }
            catch (Exception ex)
            {
                Logger.Error($"Pipe client {client.Id} read error: {ex.Message}");
            }
            finally
            {
                RemoveClient(client);
            }
        }

        /// <summary>
        /// Remembers which client a RequestId came from so SendMessage can
        /// route the response. Bounded against requests that never get replies.
        /// </summary>
        private void TrackRequestSource(ClientConnection client, string message)
        {
            var match = RequestIdRegex.Match(message);
            if (!match.Success || !int.TryParse(match.Groups[1].Value, out int requestId) || requestId <= 0)
            {
                return;
            }

            _pendingRequestClients[requestId] = client;
            _pendingRequestOrder.Enqueue(requestId);
            while (_pendingRequestOrder.Count > MaxPendingRequestEntries && _pendingRequestOrder.TryDequeue(out int stale))
            {
                // Only remove if it's still the stale entry (a response may have
                // already removed it; an id reuse would have re-added it).
                _pendingRequestClients.TryRemove(stale, out _);
            }
        }

        private void RemoveClient(ClientConnection client)
        {
            bool removed;
            lock (_clientsLock)
            {
                removed = _clients.Remove(client);
            }

            if (!removed)
            {
                return;
            }

            CloseClient(client, notify: true);
        }

        private void CloseClient(ClientConnection client, bool notify)
        {
            Logger.Info($"Widget client {client.Id} disconnected");
            DisposeStreams(client);

            if (notify)
            {
                Disconnected?.Invoke(this, EventArgs.Empty);
            }
        }

        private static void DisposeStreams(ClientConnection client)
        {
            try { client.Reader?.Dispose(); } catch { }
            try { client.Writer?.Dispose(); } catch { }
            try { client.Stream?.Dispose(); } catch { }
        }

        public void Dispose()
        {
            if (_isDisposed) return;
            _isDisposed = true;

            Stop();
            _cancellationTokenSource?.Dispose();
        }
    }

    /// <summary>
    /// Event args for pipe messages
    /// </summary>
    public class PipeMessageEventArgs : EventArgs
    {
        public string Message { get; }

        /// <summary>
        /// Id of the pipe client the message arrived from (0 = unknown). Lets
        /// handlers forward Sets to the OTHER clients for multi-UI sync.
        /// </summary>
        public int SourceClientId { get; }

        public PipeMessageEventArgs(string message, int sourceClientId = 0)
        {
            Message = message;
            SourceClientId = sourceClientId;
        }
    }
}
