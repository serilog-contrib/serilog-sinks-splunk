using Serilog.Events;
using Serilog.Parsing;
using Serilog.Sinks.Splunk;
using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace Serilog.Sinks.Splunk.Tests
{
    public class UdpSinkTests
    {
        private static LogEvent CreateEvent(string message) => new(DateTimeOffset.Now, LogEventLevel.Information, null,
            new MessageTemplateParser().Parse(message), []);

        [Fact]
        public async Task OversizedEventIsDroppedAndTheOthersAreSentOnce()
        {
            using var receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            var endpoint = (IPEndPoint)receiver.Client.LocalEndPoint;
            using var sink = new UdpSink(new SplunkUdpSinkConnectionInfo(endpoint.Address, endpoint.Port));

            await sink.EmitBatchAsync([CreateEvent("first-marker"), CreateEvent(new string('x', 70_000)), CreateEvent("last-marker")]);

            foreach (var marker in new[] { "first-marker", "last-marker" })
            {
                var packet = await receiver.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(10));
                Assert.Contains(marker, Encoding.UTF8.GetString(packet.Buffer));
            }
            Assert.Equal(0, receiver.Available);
        }
    }
}