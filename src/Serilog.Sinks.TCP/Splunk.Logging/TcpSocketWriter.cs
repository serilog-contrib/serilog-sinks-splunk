/*
 * Copyright 2014 Splunk, Inc.
 *
 * Licensed under the Apache License, Version 2.0 (the "License"): you may
 * not use this file except in compliance with the License. You may obtain
 * a copy of the License at
 *
 *     http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS, WITHOUT
 * WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied. See the
 * License for the specific language governing permissions and limitations
 * under the License.
 */
using Serilog.Debugging;
using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Splunk.Logging
{
    /// <summary>
    /// TcpSocketWriter encapsulates queueing strings to be written to a TCP socket
    /// and handling reconnections (according to a TcpConnectionPolicy object passed
    /// to it) when a TCP session drops.
    /// </summary>
    /// <remarks>
    /// TcpSocketWriter maintains a fixed sized queue of strings to be sent via
    /// the TCP port and, while the socket is open, sends them as quickly as possible.
    /// 
    /// If the TCP session drops, TcpSocketWriter will stop pulling strings off the
    /// queue until it can reestablish a connection. Any SocketErrors emitted during this
    /// process will be passed as arguments to invocations of LoggingFailureHandler.
    /// If the TcpConnectionPolicy.Connect method throws an exception (in particular,
    /// TcpReconnectFailure to indicate that the policy has reached a point where it 
    /// will no longer try to establish a connection) then the LoggingFailureHandler 
    /// event is invoked, and no further attempt to log anything will be made.
    /// </remarks>
    public class TcpSocketWriter : IDisposable
    {
        // Longest time that the constructor waits for the first connection attempt, and that
        // Dispose waits without a connection being made or data being sent.
        private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(5);

        private FixedSizeQueue<string> eventQueue;
        private Thread queueListener;
        private ITcpReconnectionPolicy reconnectPolicy;
        private CancellationTokenSource tokenSource; // Must be private or Dispose will not function properly.
        private readonly CancellationTokenSource abort = new CancellationTokenSource();
        private Func<IPAddress, int, Socket> tryOpenSocket;
        private TaskCompletionSource<bool> disposed = new TaskCompletionSource<bool>();

        private volatile Socket socket;
        private int progress; // Changes when the first connection is made and when data is sent.
        private IPAddress host;
        private int port;

        /// <summary>
        /// Event that is invoked when connecting or sending fails. Failures are also written to Serilog's SelfLog.
        /// </summary>
        public event Action<Exception> LoggingFailureHandler = (ex) => { };

        /// <summary>
        /// Construct a TCP socket writer that writes to the given host and port.
        /// </summary>
        /// <remarks>
        /// Waits up to five seconds for the first connection attempt. If it fails or takes longer,
        /// entries are queued while the policy keeps trying to connect in the background.
        /// </remarks>
        /// <param name="host">IPAddress of the host to open a TCP socket to.</param>
        /// <param name="port">TCP port to use on the target host.</param>
        /// <param name="policy">A TcpConnectionPolicy object defining reconnect behavior.</param>
        /// <param name="maxQueueSize">The maximum number of log entries to queue before starting to drop entries.</param>
        /// <param name="connect">An optional function to establish a socket connection. If null, a default implementation is used.</param>
        public TcpSocketWriter(IPAddress host, int port, ITcpReconnectionPolicy policy,
            int maxQueueSize, Func<IPAddress, int, Socket> connect = null)
        {
            this.host = host;
            this.port = port;
            this.reconnectPolicy = policy;
            this.eventQueue = new FixedSizeQueue<string>(maxQueueSize);
            this.tokenSource = new CancellationTokenSource();

            var openSocket = connect ?? OpenSocket;
            var firstAttemptFinished = new TaskCompletionSource<bool>();

            this.tryOpenSocket = (h, p) =>
            {
                try
                {
                    return openSocket(h, p);
                }
                catch (SocketException e)
                {
                    ReportFailure(e);
                    firstAttemptFinished.TrySetResult(false);
                    throw;
                }
            };

            queueListener = new Thread(() =>
            {
                string entry = null;
                try
                {
                    this.socket = this.reconnectPolicy.Connect(tryOpenSocket, host, port, tokenSource.Token);
                    firstAttemptFinished.TrySetResult(true);
                    Interlocked.Increment(ref progress);

                    while (this.socket != null) // null indicates that the thread has been cancelled and cleaned up.
                    {
                        if (entry == null)
                        {
                            try
                            {
                                entry = eventQueue.Dequeue(tokenSource.Token);
                            }
                            catch (OperationCanceledException)
                            {
                                // Disposing: accept no more entries, then send the ones already queued.
                                eventQueue.CompleteAdding();
                                if (eventQueue.Count == 0)
                                {
                                    break;
                                }
                                entry = eventQueue.Dequeue();
                            }
                        }

                        try
                        {
                            // Sent in parts so that Dispose can tell a slow connection from a stalled one.
                            var data = Encoding.UTF8.GetBytes(entry);
                            for (var sent = 0; sent < data.Length;)
                            {
                                abort.Token.ThrowIfCancellationRequested();
                                sent += this.socket.Send(data, sent, Math.Min(data.Length - sent, 65_536), SocketFlags.None);
                                Interlocked.Increment(ref progress);
                            }
                            entry = null;
                        }
                        catch (SocketException ex) when (!abort.IsCancellationRequested)
                        {
                            ReportFailure(ex);
                            this.socket.Dispose();
                            this.socket = this.reconnectPolicy.Connect(tryOpenSocket, host, port, tokenSource.Token);
                        }
                    }
                }
                catch (Exception e)
                {
                    // Stopping with nothing left to send is a normal shutdown.
                    if (!tokenSource.IsCancellationRequested || entry != null || eventQueue.Count > 0)
                    {
                        ReportFailure(e);
                    }
                }
                finally
                {
                    firstAttemptFinished.TrySetResult(false);
                    if (socket != null)
                    {
                        socket.Close();
                        socket.Dispose();
                    }

                    disposed.SetResult(true);
                }
            });
            queueListener.IsBackground = true; // Prevent the thread from blocking the process from exiting.
            queueListener.Start();
            firstAttemptFinished.Task.Wait(WaitLimit);
        }

        private Socket OpenSocket(IPAddress host, int port)
        {
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
            try
            {
                using (abort.Token.Register(socket.Dispose))
                {
                    socket.Connect(host, port);
                }
                return socket;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        private void ReportFailure(Exception exception)
        {
            // An exception from either handler must not end the process from the writer thread.
            try
            {
                SelfLog.WriteLine("Failed to connect or send to Splunk over TCP at {0}:{1}: {2}", host, port, exception);
            }
            catch { }

            try
            {
                LoggingFailureHandler(exception);
            }
            catch { }
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            // The following operations are idempotent. Issue a cancellation to tell the
            // writer thread to stop the queue from accepting entries and write what it has
            // before cleaning up, then wait until that cleanup is finished.
            this.tokenSource.Cancel();

            var lastProgress = Volatile.Read(ref progress);
            var idle = Stopwatch.StartNew();
            while (idle.Elapsed < WaitLimit)
            {
                if (disposed.Task.Wait(100)) return;

                var currentProgress = Volatile.Read(ref progress);
                if (currentProgress != lastProgress)
                {
                    lastProgress = currentProgress;
                    idle.Restart();
                }
            }

            // Splunk has stopped responding. Closing the socket ends a connection attempt or send that is still blocked.
            this.abort.Cancel();
            this.socket?.Dispose();
            disposed.Task.Wait(WaitLimit);
        }

        /// <summary>
        /// Push a string onto the queue to be written.
        /// </summary>
        /// <param name="entry">The string to be written to the TCP socket.</param>
        public void Enqueue(string entry)
        {
            this.eventQueue.Enqueue(entry);
        }
    }
}

