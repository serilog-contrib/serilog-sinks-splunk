using Serilog.Sinks.Splunk;
using Splunk.Logging;
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Serilog.Sinks.Splunk.Tests
{
    public class TcpSocketWriterTests
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

        private static async Task<(TcpSocketWriter Writer, TcpClient Client)> Connect(int maxQueueSize)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Server.ReceiveBufferSize = 65_536; // Small enough for sends to block when nothing is read.
            listener.Start();
            try
            {
                var accept = listener.AcceptTcpClientAsync();
                var port = ((IPEndPoint)listener.LocalEndpoint).Port;
                var writer = await Task.Run(() => new TcpSocketWriter(IPAddress.Loopback, port,
                    new ExponentialBackoffTcpReconnectionPolicy(), maxQueueSize)).WaitAsync(Timeout);
                return (writer, await accept.WaitAsync(Timeout));
            }
            finally
            {
                listener.Stop();
            }
        }

        [Fact]
        public async Task FullQueueDoesNotBlockCallers()
        {
            var (writer, client) = await Connect(maxQueueSize: 1);
            using (client)
            {
                var reading = client.GetStream().CopyToAsync(Stream.Null);
                var elapsed = Stopwatch.StartNew();
                var producers = new Task[2];
                for (var i = 0; i < producers.Length; i++)
                {
                    producers[i] = Task.Factory.StartNew(() =>
                    {
                        // The pause lets the writer empty the queue while another entry is being added.
                        while (elapsed.ElapsedMilliseconds < 2000)
                        {
                            writer.Enqueue("entry");
                            Thread.SpinWait(20);
                        }
                    }, TaskCreationOptions.LongRunning);
                }

                await Task.WhenAll(producers).WaitAsync(Timeout);
                await Task.Run(writer.Dispose).WaitAsync(Timeout);
                await reading.WaitAsync(Timeout);
            }
        }

        [Fact]
        public async Task DisposeDoesNotWaitForeverWhenSplunkStopsReading()
        {
            var (writer, client) = await Connect(maxQueueSize: 1000);
            using (client)
            {
                var failures = 0;
                writer.LoggingFailureHandler += _ => Interlocked.Increment(ref failures);
                var entry = new string('x', 100_000);
                for (var i = 0; i < 200; i++) writer.Enqueue(entry);

                await Task.Run(writer.Dispose).WaitAsync(Timeout);
                Assert.Equal(1, failures);
            }
        }

        [Theory]
        [InlineData(12, 1_000_000)]
        [InlineData(1, 12_000_000)]
        public async Task DisposeSendsEverythingToASlowReceiver(int count, int size)
        {
            var (writer, client) = await Connect(maxQueueSize: 1000);
            using (client)
            {
                var entry = new string('x', size);
                for (var i = 0; i < count; i++) writer.Enqueue(entry);
                var dispose = Task.Run(writer.Dispose);

                // Takes longer in total than Dispose waits without progress.
                var stream = client.GetStream();
                var buffer = new byte[500_000];
                long received = 0;
                int read;
                while ((read = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false).AsTask().WaitAsync(Timeout)) > 0)
                {
                    received += read;
                    await Task.Delay(300);
                }

                await dispose.WaitAsync(Timeout);
                Assert.Equal((long)count * size, received);
            }
        }
    }
}