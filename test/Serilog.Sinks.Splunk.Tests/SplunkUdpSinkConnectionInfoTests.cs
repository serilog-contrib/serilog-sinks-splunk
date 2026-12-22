using Serilog.Sinks.Splunk;
using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace Serilog.Sinks.Splunk.Tests
{
    public class SplunkUdpSinkConnectionInfoTests
    {
        [Theory]
        [InlineData(null, 100_000)]
        [InlineData(250, 250)]
        public async Task UdpDeliversWithDefaultOrExplicitQueueLimit(int? limit, int expected)
        {
            using var receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            var endpoint = (IPEndPoint)receiver.Client.LocalEndPoint;
            var connection = new SplunkUdpSinkConnectionInfo(endpoint.Address, endpoint.Port);
            if (limit.HasValue)
                connection.QueueSizeLimit = limit.Value;

            Assert.Equal(expected, connection.QueueSizeLimit);
            using var logger = new LoggerConfiguration()
                .WriteTo.SplunkViaUdp(connection)
                .CreateLogger();

            logger.Information("udp-marker");
            var packet = await receiver.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Contains("udp-marker", Encoding.UTF8.GetString(packet.Buffer));
        }
    }
}
