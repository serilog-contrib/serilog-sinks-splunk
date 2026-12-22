# Serilog.Sinks.Splunk

![Build Status](https://github.com/serilog-contrib/serilog-sinks-splunk/actions/workflows/ci.yml/badge.svg?branch=dev)
[![NuGet Version](https://img.shields.io/nuget/v/Serilog.Sinks.Splunk.svg)](https://www.nuget.org/packages/Serilog.Sinks.Splunk)
[![GitHub Discussions](https://img.shields.io/github/discussions/serilog-contrib/serilog-sinks-splunk)](https://github.com/serilog-contrib/serilog-sinks-splunk/discussions)
 
The HTTP Event Collector, TCP, and UDP sinks write Serilog events to [Splunk](https://splunk.com). All three packages target .NET 8, 9, 10, and 11 and .NET Standard 2.0 and 2.1. The minimum Serilog version is 4.2.0.

[![Package Logo](https://serilog.net/images/serilog-sink-nuget.png)](https://nuget.org/packages/serilog.sinks.splunk)

**Package** - [Serilog.Sinks.Splunk](https://nuget.org/packages/serilog.sinks.splunk)

## Getting started

To get started install the *Serilog.Sinks.Splunk* package:

```powershell
PM> Install-Package Serilog.Sinks.Splunk
```

OR

```bash
$ dotnet add package Serilog.Sinks.Splunk
```

If using the `TCP` or `UDP` sinks install the following packages

* TCP: `Serilog.Sinks.Splunk.TCP`
* UDP: `Serilog.Sinks.Splunk.UDP`

To start using the Splunk Event Collector (Splunk 6.3 and above), logging can be setup as follows.

```csharp
var log = new LoggerConfiguration()
    .WriteTo.EventCollector("https://mysplunk:8088/services/collector/event", "myeventcollectortoken")
    .CreateLogger();
```

If using `appsettings.json` for configuration the following example illustrates using the Event Collector and Console sinks.

```javascript
{
    "Serilog": {
        "Using": ["Serilog.Sinks.Console", "Serilog.Sinks.Splunk"],
        "MinimumLevel": "Information",
        "WriteTo": [{
                "Name": "Console"
            },
            {
                "Name": "EventCollector",
                "Args": {
                    "splunkHost": "http://splunk:8088",
                    "uriPath": "services/collector/event",
                    "eventCollectorToken": "00112233-4455-6677-8899-AABBCCDDEEFF"
                }
            }
        ],
        "Properties": {
            "Application": "Serilog Splunk Console Sample"
        }
    }
}
```

### HTTP Event Collector retries and buffering

The sink queues events in memory and sends batches in the background. Creating the logger does not contact Splunk. Serilog retries transient failures such as HTTP 500 and connection errors with increasing delays. The sink discards HTTP 400, 403, and 405 responses and reports them through Serilog's `SelfLog`.

All five settings are optional. Use them in the Event Collector's `Args` in `appsettings.json` or as named arguments to `WriteTo.EventCollector()`.

| Setting | Default | Effect |
| --- | --- | --- |
| `retryTimeLimitInSeconds` | Serilog default (600 seconds in 4.2) | Approximate time budget for retries after a failure, including backoff. Waiting for a batch to fill can delay the last attempt slightly beyond it. Zero disables retries. |
| `batchIntervalInSeconds` | 2 | Maximum time to wait for a batch to fill during normal operation. |
| `batchSizeLimit` | 100 | Maximum events per batch. |
| `eagerlyEmitFirstEvent` | `true` | Send the first event without waiting for a full batch. |
| `queueLimit` | Unbounded | Set a positive event count to limit the waiting queue. New events are dropped when the queue is full. |

For example, this configuration limits the queue to 20,000 waiting events and allows about two minutes for retries.

```json
{
  "Name": "EventCollector",
  "Args": {
    "splunkHost": "https://splunk:8088",
    "eventCollectorToken": "your-token",
    "queueLimit": 20000,
    "retryTimeLimitInSeconds": 120
  }
}
```

Choose a queue size based on event rate, event size, and available memory. An unbounded queue can exhaust memory during an outage. A retry that would exceed the time budget can cause Serilog to drop the batch. Repeated failures or shutdown can also discard pending events. A lost response can lead to duplicate delivery.

### Automatic host name

Use the `includeHost` option to automatically set the Splunk `host` metadata field to the machine name. This is opt-in and defaults to `false`.

```csharp
var log = new LoggerConfiguration()
    .WriteTo.EventCollector(
        "https://mysplunk:8088",
        "myeventcollectortoken",
        includeHost: true)
    .CreateLogger();
```

Or via `appsettings.json`:

```javascript
{
    "Name": "EventCollector",
    "Args": {
        "splunkHost": "http://splunk:8088",
        "eventCollectorToken": "00112233-4455-6677-8899-AABBCCDDEEFF",
        "includeHost": true
    }
}
```

If `host` is explicitly set, it takes precedence over `includeHost`.

More information about Serilog is available on the [wiki](https://github.com/serilog-contrib/serilog-sinks-splunk/wiki).

_Serilog is copyright &copy; 2013-2026 Serilog Contributors - Provided under the [Apache License, Version 2.0](http://apache.org/licenses/LICENSE-2.0.html). Needle and thread logo a derivative of work by [Kenneth Appiah](http://www.kensets.com/)._
