using Serilog.Debugging;
using Serilog.Sinks.Splunk;
using Splunk.Logging;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Serilog.Sinks.Splunk.Tests
{
    public class TcpSinkTests
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

        private static async Task<string> ReceiveAll(TcpListener listener)
        {
            using var client = await listener.AcceptTcpClientAsync();
            using var reader = new StreamReader(client.GetStream());
            return await reader.ReadToEndAsync();
        }

        private static Core.Logger CreateLogger(int port) => new LoggerConfiguration()
            .WriteTo.SplunkViaTcp(new SplunkTcpSinkConnectionInfo(IPAddress.Loopback, port))
            .CreateLogger();

        [Theory]
        [InlineData(1)]
        [InlineData(5)]
        public async Task DisposingLoggerSendsAllQueuedEvents(int count)
        {
            // Repeated because losing events on shutdown depends on timing.
            for (var run = 0; run < 20; run++)
            {
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                try
                {
                    var received = ReceiveAll(listener);
                    var port = ((IPEndPoint)listener.LocalEndpoint).Port;
                    var logger = await Task.Run(() => CreateLogger(port)).WaitAsync(Timeout);
                    for (var i = 0; i < count; i++)
                        logger.Information($"marker-{i}.");
                    await Task.Run(logger.Dispose).WaitAsync(Timeout);

                    var body = await received.WaitAsync(Timeout);
                    for (var i = 0; i < count; i++)
                        Assert.Contains($"marker-{i}.", body);
                }
                finally
                {
                    listener.Stop();
                }
            }
        }

        [Fact]
        public async Task UnavailableSplunkDoesNotBlockStartupAndQueuedEventsAreSentLater()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();

            var errors = new ConcurrentQueue<string>();
            SelfLog.Enable(errors.Enqueue);
            try
            {
                var logger = await Task.Run(() => CreateLogger(port)).WaitAsync(Timeout);
                Assert.Contains(errors, e => e.Contains($"127.0.0.1:{port}"));
                logger.Information("queued-marker");

                listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
                using var client = await listener.AcceptTcpClientAsync().WaitAsync(Timeout);
                using var reader = new StreamReader(client.GetStream());
                Assert.Contains("queued-marker", await reader.ReadLineAsync().WaitAsync(Timeout));
                await Task.Run(logger.Dispose).WaitAsync(Timeout);
            }
            finally
            {
                SelfLog.Disable();
                listener.Stop();
            }
        }

        [Fact]
        public async Task DisposingWhileSplunkIsUnavailableDoesNotBlock()
        {
            var attempts = 0;
            var writer = await Task.Run(() => new TcpSocketWriter(IPAddress.Loopback, 1,
                new ExponentialBackoffTcpReconnectionPolicy(), 10, (_, _) =>
                {
                    Interlocked.Increment(ref attempts);
                    throw new SocketException((int)SocketError.ConnectionRefused);
                })).WaitAsync(Timeout);

            writer.Enqueue("queued");
            await Task.Run(writer.Dispose).WaitAsync(Timeout);
            Assert.True(attempts > 0);
        }

        [Fact]
        public async Task UnreachableHostDoesNotBlockStartupOrDispose()
        {
            // Reserved for documentation (RFC 5737), so connection attempts normally go unanswered.
            var connection = new SplunkTcpSinkConnectionInfo("192.0.2.1", 9997);
            var limit = TimeSpan.FromSeconds(12);
            var logger = await Task.Run(() => new LoggerConfiguration().WriteTo.SplunkViaTcp(connection).CreateLogger()).WaitAsync(limit);
            logger.Information("queued");
            await Task.Run(logger.Dispose).WaitAsync(limit);
        }

        [Fact]
        public async Task SlowConnectionAttemptDoesNotBlockStartup()
        {
            using var finish = new ManualResetEventSlim();
            var create = Task.Run(() => new TcpSocketWriter(IPAddress.Loopback, 1,
                new ExponentialBackoffTcpReconnectionPolicy(), 10, (_, _) =>
                {
                    finish.Wait();
                    throw new SocketException((int)SocketError.TimedOut);
                }));
            try
            {
                var writer = await create.WaitAsync(Timeout);
                finish.Set();
                await Task.Run(writer.Dispose).WaitAsync(Timeout);
            }
            finally
            {
                finish.Set();
            }
        }

        [Fact]
        public async Task ExceptionsFromFailureHandlersDoNotStopReconnecting()
        {
            var attempts = 0;
            var handled = 0;
            using var retriedAfterHandlerThrew = new ManualResetEventSlim();
            var writer = await Task.Run(() => new TcpSocketWriter(IPAddress.Loopback, 1,
                new ExponentialBackoffTcpReconnectionPolicy(), 10, (_, _) =>
                {
                    if (Interlocked.Increment(ref attempts) == 3) retriedAfterHandlerThrew.Set();
                    throw new SocketException((int)SocketError.ConnectionRefused);
                })).WaitAsync(Timeout);

            writer.LoggingFailureHandler += _ =>
            {
                Interlocked.Increment(ref handled);
                throw new InvalidOperationException("handler");
            };
            Assert.True(await Task.Run(() => retriedAfterHandlerThrew.Wait(Timeout)));
            Assert.True(handled > 0);
            await Task.Run(writer.Dispose).WaitAsync(Timeout);
        }
    }
}
