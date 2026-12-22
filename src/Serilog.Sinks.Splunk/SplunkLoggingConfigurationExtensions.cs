// Copyright 2018 Serilog Contributors
// 
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
// 
//     http://www.apache.org/licenses/LICENSE-2.0
// 
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.


using Serilog.Configuration;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting;
using Serilog.Sinks.Splunk;
using System;
using System.ComponentModel;
using System.Net.Http;
using System.Runtime.CompilerServices;

namespace Serilog
{
    /// <summary>
    ///     Fluent configuration methods for Logger configuration
    /// </summary>
    public static class SplunkLoggingConfigurationExtensions
    {
        /// <summary>
        ///     Adds a sink that writes log events as to a Splunk instance via the HTTP Event Collector.
        /// </summary>
        /// <param name="configuration">The logger config</param>
        /// <param name="splunkHost">The Splunk host that is configured with an Event Collector</param>
        /// <param name="eventCollectorToken">The token provided to authenticate to the Splunk Event Collector</param>
        /// <param name="uriPath">Change the default endpoint of the Event Collector e.g. services/collector/event</param>
        /// <param name="index">The Splunk index to log to</param>
        /// <param name="source">The source of the event</param>
        /// <param name="sourceType">The source type of the event</param>
        /// <param name="host">The host of the event</param>
        /// <param name="restrictedToMinimumLevel">The minimum log event level required in order to write an event to the sink.</param>
        /// <param name="formatProvider">Supplies culture-specific formatting information, or null.</param>
        /// <param name="renderTemplate">If true, the message template will be rendered</param>
        /// <param name="renderMessage">Include "RenderedMessage" parameter in output JSON message.</param>
        /// <param name="batchIntervalInSeconds">The interval in seconds for buffering events</param>
        /// <param name="batchSizeLimit">The size of the batch</param>
        /// <param name="queueLimit">Maximum queued events. Omit for an unbounded queue.</param>
        /// <param name="messageHandler">The handler used to send HTTP requests</param>
        /// <param name="levelSwitch">A switch allowing the pass-through minimum level to be changed at runtime.</param>
        /// <param name="subSecondPrecision">Timestamp sub-second precision. Splunk props.conf setup is required.</param>
        /// <param name="includeHost">If true and host is not explicitly set, automatically uses the machine name as the host value.</param>
        /// <param name="retryTimeLimitInSeconds">Approximate time budget for retrying failed batches. Omit to use Serilog's default. Zero disables retries.</param>
        /// <param name="eagerlyEmitFirstEvent">Send the first event without waiting for the batch to fill. Defaults to true.</param>
        public static LoggerConfiguration EventCollector(
            this LoggerSinkConfiguration configuration,
            string splunkHost,
            string eventCollectorToken,
            string uriPath = ConfigurationDefaults.DefaultEventCollectorPath,
            string source = ConfigurationDefaults.DefaultSource,
            string sourceType = ConfigurationDefaults.DefaultSourceType,
            string host = ConfigurationDefaults.DefaultHost,
            string index = ConfigurationDefaults.DefaultIndex,
            LogEventLevel restrictedToMinimumLevel = LevelAlias.Minimum,
            IFormatProvider formatProvider = null,
            bool renderTemplate = true,
            bool renderMessage = true,
            int batchIntervalInSeconds = 2,
            int batchSizeLimit = 100,
            int? queueLimit = null,
            HttpMessageHandler messageHandler = null,
            LoggingLevelSwitch levelSwitch = null,
            SubSecondPrecision subSecondPrecision = SubSecondPrecision.Milliseconds,
            bool includeHost = false,
            int? retryTimeLimitInSeconds = null,
            bool eagerlyEmitFirstEvent = true)
        {
            if (configuration == null) throw new ArgumentNullException(nameof(configuration));

            if (includeHost && string.IsNullOrWhiteSpace(host))
                host = Environment.MachineName;

            var batchingOptions = CreateBatchingOptions(batchIntervalInSeconds, batchSizeLimit, queueLimit,
                retryTimeLimitInSeconds, eagerlyEmitFirstEvent);

            var eventCollectorSink = new EventCollectorSink(
                splunkHost,
                eventCollectorToken,
                uriPath,
                source,
                sourceType,
                host,
                index,
                formatProvider,
                renderTemplate,
                renderMessage,
                messageHandler: messageHandler,
                subSecondPrecision: subSecondPrecision);

            return configuration.Sink(eventCollectorSink, batchingOptions, restrictedToMinimumLevel, levelSwitch);
        }

        /// <summary>
        ///     Adds a sink that writes log events as to a Splunk instance via the HTTP Event Collector.
        /// </summary>
        /// <param name="configuration">The logger config</param>
        /// <param name="splunkHost">The Splunk host that is configured with an Event Collector</param>
        /// <param name="eventCollectorToken">The token provided to authenticate to the Splunk Event Collector</param>
        /// <param name="jsonFormatter">The text formatter used to render log events into a JSON format for consumption by Splunk</param>
        /// <param name="uriPath">Change the default endpoint of the Event Collector e.g. services/collector/event</param>
        /// <param name="restrictedToMinimumLevel">The minimum log event level required in order to write an event to the sink.</param>
        /// <param name="batchIntervalInSeconds">The interval in seconds for buffering events</param>
        /// <param name="batchSizeLimit">The size of the batch</param>
        /// <param name="queueLimit">Maximum queued events. Omit for an unbounded queue.</param>
        /// <param name="messageHandler">The handler used to send HTTP requests</param>
        /// <param name="levelSwitch">A switch allowing the pass-through minimum level to be changed at runtime.</param>
        /// <param name="retryTimeLimitInSeconds">Approximate time budget for retrying failed batches. Omit to use Serilog's default. Zero disables retries.</param>
        /// <param name="eagerlyEmitFirstEvent">Send the first event without waiting for the batch to fill. Defaults to true.</param>
        // Keep long positional calls with a default URI bound to the standard overload.
        [OverloadResolutionPriority(-1)]
        public static LoggerConfiguration EventCollector(
            this LoggerSinkConfiguration configuration,
            string splunkHost,
            string eventCollectorToken,
            ITextFormatter jsonFormatter,
            string uriPath = ConfigurationDefaults.DefaultEventCollectorPath,
            LogEventLevel restrictedToMinimumLevel = LevelAlias.Minimum,
            int batchIntervalInSeconds = 2,
            int batchSizeLimit = 100,
            int? queueLimit = null,
            HttpMessageHandler messageHandler = null,
            LoggingLevelSwitch levelSwitch = null,
            int? retryTimeLimitInSeconds = null,
            bool eagerlyEmitFirstEvent = true)
        {
            if (configuration == null) throw new ArgumentNullException(nameof(configuration));
            if (jsonFormatter == null) throw new ArgumentNullException(nameof(jsonFormatter));

            var batchingOptions = CreateBatchingOptions(batchIntervalInSeconds, batchSizeLimit, queueLimit,
                retryTimeLimitInSeconds, eagerlyEmitFirstEvent);

            var eventCollectorSink = new EventCollectorSink(
                splunkHost,
                eventCollectorToken,
                uriPath,
                jsonFormatter,
                messageHandler);

            return configuration.Sink(eventCollectorSink, batchingOptions, restrictedToMinimumLevel, levelSwitch);
        }


        /// <summary>
        ///     Adds a sink that writes log events as to a Splunk instance via the HTTP Event Collector.
        /// </summary>
        /// <param name="configuration">The logger config</param>
        /// <param name="splunkHost">The Splunk host that is configured with an Event Collector</param>
        /// <param name="eventCollectorToken">The token provided to authenticate to the Splunk Event Collector</param>
        /// <param name="uriPath">Change the default endpoint of the Event Collector e.g. services/collector/event</param>
        /// <param name="index">The Splunk index to log to</param>
        /// <param name="source">The source of the event</param>
        /// <param name="sourceType">The source type of the event</param>
        /// <param name="host">The host of the event</param>
        /// <param name="restrictedToMinimumLevel">The minimum log event level required in order to write an event to the sink.</param>
        /// <param name="formatProvider">Supplies culture-specific formatting information, or null.</param>
        /// <param name="renderTemplate">If true, the message template will be rendered</param>
        /// <param name="batchIntervalInSeconds">The interval in seconds for buffering events</param>
        /// <param name="batchSizeLimit">The size of the batch</param>
        /// <param name="queueLimit">Maximum queued events. Omit for an unbounded queue.</param>
        /// <param name="messageHandler">The handler used to send HTTP requests</param>
        /// <param name="levelSwitch">A switch allowing the pass-through minimum level to be changed at runtime.</param>
        /// <param name="fields">Customfields that will be indexed in splunk with this event</param>
        /// <param name="renderMessage">Include "RenderedMessage" parameter in output JSON message.</param>
        /// <param name="subSecondPrecision">Timestamp sub-second precision. Splunk props.conf setup is required.</param>
        /// <param name="includeHost">If true and host is not explicitly set, automatically uses the machine name as the host value.</param>
        /// <param name="retryTimeLimitInSeconds">Approximate time budget for retrying failed batches. Omit to use Serilog's default. Zero disables retries.</param>
        /// <param name="eagerlyEmitFirstEvent">Send the first event without waiting for the batch to fill. Defaults to true.</param>
        public static LoggerConfiguration EventCollector(
            this LoggerSinkConfiguration configuration,
            string splunkHost,
            string eventCollectorToken,
            CustomFields fields,
            string uriPath = ConfigurationDefaults.DefaultEventCollectorPath,
            string source = ConfigurationDefaults.DefaultSource,
            string sourceType = ConfigurationDefaults.DefaultSourceType,
            string host = ConfigurationDefaults.DefaultHost,
            string index = ConfigurationDefaults.DefaultIndex,
            LogEventLevel restrictedToMinimumLevel = LevelAlias.Minimum,
            IFormatProvider formatProvider = null,
            bool renderTemplate = true,
            bool renderMessage = true,
            int batchIntervalInSeconds = 2,
            int batchSizeLimit = 100,
            int? queueLimit = null,
            HttpMessageHandler messageHandler = null,
            LoggingLevelSwitch levelSwitch = null,
            SubSecondPrecision subSecondPrecision = SubSecondPrecision.Milliseconds,
            bool includeHost = false,
            int? retryTimeLimitInSeconds = null,
            bool eagerlyEmitFirstEvent = true)
        {
            if (configuration == null) throw new ArgumentNullException(nameof(configuration));

            if (includeHost && string.IsNullOrWhiteSpace(host))
                host = Environment.MachineName;

            var batchingOptions = CreateBatchingOptions(batchIntervalInSeconds, batchSizeLimit, queueLimit,
                retryTimeLimitInSeconds, eagerlyEmitFirstEvent);

            var eventCollectorSink = new EventCollectorSink(
               splunkHost,
               eventCollectorToken,
               uriPath,
               source,
               sourceType,
               host,
               index,
               fields,
               formatProvider,
               renderTemplate,
               renderMessage,
               messageHandler,
               subSecondPrecision: subSecondPrecision
               );

            return configuration.Sink(eventCollectorSink, batchingOptions, restrictedToMinimumLevel, levelSwitch);
        }

        private static BatchingOptions CreateBatchingOptions(int batchIntervalInSeconds, int batchSizeLimit,
            int? queueLimit, int? retryTimeLimitInSeconds, bool eagerlyEmitFirstEvent)
        {
            if (retryTimeLimitInSeconds < 0)
                throw new ArgumentOutOfRangeException(nameof(retryTimeLimitInSeconds));

            var options = new BatchingOptions
            {
                BatchSizeLimit = batchSizeLimit,
                BufferingTimeLimit = TimeSpan.FromSeconds(batchIntervalInSeconds),
                EagerlyEmitFirstEvent = eagerlyEmitFirstEvent,
                QueueLimit = queueLimit
            };

            if (retryTimeLimitInSeconds.HasValue)
                options.RetryTimeLimit = TimeSpan.FromSeconds(retryTimeLimitInSeconds.Value);

            return options;
        }

        // Keep the 5.2 signatures for binary compatibility. Requiring all arguments here
        // lets source callers omit optional arguments without ambiguous overloads.
        /// <summary>Preserves the entry point for applications compiled against earlier versions.</summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static LoggerConfiguration EventCollector(
            this LoggerSinkConfiguration configuration, string splunkHost, string eventCollectorToken,
            string uriPath, string source, string sourceType, string host, string index,
            LogEventLevel restrictedToMinimumLevel, IFormatProvider formatProvider, bool renderTemplate,
            bool renderMessage, int batchIntervalInSeconds, int batchSizeLimit, int? queueLimit,
            HttpMessageHandler messageHandler, LoggingLevelSwitch levelSwitch,
            SubSecondPrecision subSecondPrecision, bool includeHost) =>
            EventCollector(
                configuration, splunkHost, eventCollectorToken, uriPath, source, sourceType, host, index,
                restrictedToMinimumLevel, formatProvider, renderTemplate, renderMessage,
                batchIntervalInSeconds, batchSizeLimit, queueLimit, messageHandler, levelSwitch,
                subSecondPrecision, includeHost, retryTimeLimitInSeconds: null, eagerlyEmitFirstEvent: true);

        /// <summary>Preserves the entry point for applications compiled against earlier versions.</summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static LoggerConfiguration EventCollector(
            this LoggerSinkConfiguration configuration, string splunkHost, string eventCollectorToken,
            ITextFormatter jsonFormatter, string uriPath, LogEventLevel restrictedToMinimumLevel,
            int batchIntervalInSeconds, int batchSizeLimit, int? queueLimit, HttpMessageHandler messageHandler,
            LoggingLevelSwitch levelSwitch) =>
            EventCollector(
                configuration, splunkHost, eventCollectorToken, jsonFormatter, uriPath,
                restrictedToMinimumLevel, batchIntervalInSeconds, batchSizeLimit, queueLimit, messageHandler,
                levelSwitch, retryTimeLimitInSeconds: null, eagerlyEmitFirstEvent: true);

        /// <summary>Preserves the entry point for applications compiled against earlier versions.</summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static LoggerConfiguration EventCollector(
            this LoggerSinkConfiguration configuration, string splunkHost, string eventCollectorToken,
            CustomFields fields, string uriPath, string source, string sourceType, string host, string index,
            LogEventLevel restrictedToMinimumLevel, IFormatProvider formatProvider, bool renderTemplate,
            bool renderMessage, int batchIntervalInSeconds, int batchSizeLimit, int? queueLimit,
            HttpMessageHandler messageHandler, LoggingLevelSwitch levelSwitch,
            SubSecondPrecision subSecondPrecision, bool includeHost) =>
            EventCollector(
                configuration, splunkHost, eventCollectorToken, fields, uriPath, source, sourceType, host,
                index, restrictedToMinimumLevel, formatProvider, renderTemplate, renderMessage,
                batchIntervalInSeconds, batchSizeLimit, queueLimit, messageHandler, levelSwitch,
                subSecondPrecision, includeHost, retryTimeLimitInSeconds: null, eagerlyEmitFirstEvent: true);
    }
}
