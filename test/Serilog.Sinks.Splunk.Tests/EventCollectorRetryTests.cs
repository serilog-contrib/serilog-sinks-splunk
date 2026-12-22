using Microsoft.Extensions.Configuration;
using Serilog.Sinks.Splunk;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Serilog.Sinks.Splunk.Tests
{
    public class EventCollectorRetryTests
    {
        private const string Host = "http://127.0.0.1:1";
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(12);

        // Serilog.Settings.Configuration resolves this property from the JSON messageHandler argument.
        private static readonly AsyncLocal<HttpMessageHandler> CurrentHandler = new();
        public static HttpMessageHandler Handler => CurrentHandler.Value;
        public static CompactSplunkJsonFormatter Formatter => new(renderTemplate: true, source: "formatter-marker");

        private sealed class ScriptedHandler : HttpMessageHandler
        {
            public ConcurrentQueue<string> Requests { get; } = new();
            public TaskCompletionSource<bool> FirstAttempt { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public TaskCompletionSource<bool> Delivered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public HttpStatusCode FirstStatus { get; init; } = HttpStatusCode.InternalServerError;
            public bool FailFirstConnection { get; init; }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var body = await request.Content.ReadAsStringAsync(cancellationToken);
                Requests.Enqueue(body);
                if (FirstAttempt.TrySetResult(true))
                {
                    if (FailFirstConnection)
                        throw new HttpRequestException("Simulated connection failure.");
                    return new HttpResponseMessage(FirstStatus);
                }

                Delivered.TrySetResult(true);
                return new HttpResponseMessage(HttpStatusCode.OK);
            }
        }

        [Theory]
        [InlineData(null, true)]
        [InlineData(0, false)]
        [InlineData(1, false)]
        [InlineData(60, true)]
        [InlineData(0, false, "formatter-marker")]
        [InlineData(0, false, "field-marker")]
        public async Task JsonRetryBudgetControlsWhichEventIsSentAfterFailure(int? seconds, bool expectRetry, string marker = null)
        {
            var handler = new ScriptedHandler();
            CurrentHandler.Value = handler;
            try
            {
                var setting = seconds.HasValue ? $"\"retryTimeLimitInSeconds\": {seconds}," : "";
                var extra = marker switch
                {
                    "formatter-marker" => """
                        "jsonFormatter": "Serilog.Sinks.Splunk.Tests.EventCollectorRetryTests::Formatter, Serilog.Sinks.Splunk.Tests",
                        """,
                    "field-marker" => """
                        "fields": { "CustomFieldList": [{ "Name": "key", "ValueList": ["field-marker"] }] },
                        """,
                    _ => ""
                };
                var json = $$"""
                    {
                      "Serilog": {
                        "Using": ["Serilog.Sinks.Splunk"],
                        "WriteTo": [{
                          "Name": "EventCollector",
                          "Args": {
                            "splunkHost": "{{Host}}",
                            "eventCollectorToken": "test",
                            "batchIntervalInSeconds": 1,
                            "batchSizeLimit": 1,
                            {{setting}}
                            {{extra}}
                            "messageHandler": "Serilog.Sinks.Splunk.Tests.EventCollectorRetryTests::Handler, Serilog.Sinks.Splunk.Tests"
                          }
                        }]
                      }
                    }
                    """;
                using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
                var config = new ConfigurationBuilder().AddJsonStream(stream).Build();
                using var logger = new LoggerConfiguration().ReadFrom.Configuration(config).CreateLogger();

                logger.Information("original-marker");
                await handler.FirstAttempt.Task.WaitAsync(Timeout);
                logger.Information("next-marker");
                await handler.Delivered.Task.WaitAsync(Timeout);

                var requests = handler.Requests.ToArray();
                Assert.Contains("original-marker", requests[0]);
                if (marker != null)
                    Assert.Contains(marker, requests[0]);
                Assert.Contains(expectRetry ? "original-marker" : "next-marker", requests[1]);
            }
            finally
            {
                CurrentHandler.Value = null;
            }
        }

        [Theory]
        [InlineData(HttpStatusCode.BadRequest, false, false)]
        [InlineData(HttpStatusCode.Forbidden, false, false)]
        [InlineData(HttpStatusCode.MethodNotAllowed, false, false)]
        [InlineData(HttpStatusCode.ServiceUnavailable, false, true)]
        [InlineData(HttpStatusCode.OK, true, true)]
        public async Task OnlyTransientFailuresAreRetriedByDefault(HttpStatusCode status, bool failConnection, bool expectRetry)
        {
            var handler = new ScriptedHandler { FirstStatus = status, FailFirstConnection = failConnection };
            using var logger = new LoggerConfiguration()
                .WriteTo.EventCollector(Host, "test", batchIntervalInSeconds: 1, batchSizeLimit: 1, messageHandler: handler)
                .CreateLogger();

            logger.Information("original-marker");
            await handler.FirstAttempt.Task.WaitAsync(Timeout);
            logger.Information("next-marker");
            await handler.Delivered.Task.WaitAsync(Timeout);

            var requests = handler.Requests.ToArray();
            Assert.Contains("original-marker", requests[0]);
            Assert.Contains(expectRetry ? "original-marker" : "next-marker", requests[1]);
        }

#if NET9_0_OR_GREATER
        // C# 13 honors overload priority when a bare default could also mean a formatter.
        [Fact]
        public void LegacyPositionalCallsStillSelectTheUriAndFieldsOverloads()
        {
            var config = new LoggerConfiguration();
            Assert.Same(config, config.WriteTo.EventCollector(Host, "test", default, "source",
                default, default, default, default, null, default, default));
            Assert.Same(config, config.WriteTo.EventCollector(Host, "test", default, default,
                default, default, default, default, default, default, default, true));
            using var logger = config.CreateLogger();
        }
#endif

        [Fact]
        public void NegativeRetryBudgetIsRejectedByAllOverloads()
        {
            var writeTo = new LoggerConfiguration().WriteTo;
            Assert.Throws<ArgumentOutOfRangeException>("retryTimeLimitInSeconds", () =>
                writeTo.EventCollector(Host, "test", retryTimeLimitInSeconds: -1));
            Assert.Throws<ArgumentOutOfRangeException>("retryTimeLimitInSeconds", () =>
                writeTo.EventCollector(Host, "test", new CompactSplunkJsonFormatter(), retryTimeLimitInSeconds: -1));
            Assert.Throws<ArgumentOutOfRangeException>("retryTimeLimitInSeconds", () =>
                writeTo.EventCollector(Host, "test", new CustomFields(), retryTimeLimitInSeconds: -1));
        }

        [Fact]
        public async Task FirstEventCanWaitForAFullBatch()
        {
            var handler = new ScriptedHandler { FirstStatus = HttpStatusCode.OK };
            using var logger = new LoggerConfiguration()
                .WriteTo.EventCollector(Host, "test", batchIntervalInSeconds: 60, batchSizeLimit: 2,
                    messageHandler: handler, eagerlyEmitFirstEvent: false)
                .CreateLogger();

            logger.Information("first-marker");
            var early = await Task.WhenAny(handler.FirstAttempt.Task, Task.Delay(TimeSpan.FromSeconds(1)));
            Assert.NotSame(handler.FirstAttempt.Task, early);

            logger.Information("second-marker");
            await handler.FirstAttempt.Task.WaitAsync(Timeout);

            var body = Assert.Single(handler.Requests);
            Assert.Contains("first-marker", body);
            Assert.Contains("second-marker", body);
        }
    }
}
