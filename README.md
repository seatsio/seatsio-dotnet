# seatsio-dotnet, the official Seats.io .NET SDK

[![Build](https://github.com/seatsio/seatsio-dotnet/workflows/Build/badge.svg)](https://github.com/seatsio/seatsio-dotnet/actions/workflows/build.yml)
[![NuGet version](https://badge.fury.io/nu/seatsiodotnet.svg)](https://badge.fury.io/nu/seatsiodotnet)

The official Seats.io library, supporting .NET 8 and newer.

## Installing seatsio-dotnet

From the command line:

	nuget install SeatsioDotNet

From Package Manager:

	PM> Install-Package SeatsioDotNet
	
Using the dotnet command:

    dotnet add package SeatsioDotNet

From within Visual Studio:

- Open the Solution Explorer.
- Right-click on a project within your solution.
- Click on Manage NuGet Packages...
- Click on the Browse tab and search for "SeatsioDotNet". 
- Install the package.

This is the homepage of our NuGet package:

https://www.nuget.org/packages/SeatsioDotNet/
    
## Versioning

seatsio-dotnet follows semver since v70.2.0.
	
## Usage

### General instructions

To use this library, you'll need to create a `SeatsioClient`:

```csharp
using SeatsioDotNet;

var client = new SeatsioClient(Region.EU(), "<WORKSPACE SECRET KEY>");
...
```

You can find your _workspace secret key_ in the [settings section of the workspace](https://app.seats.io/workspace-settings).

The region should correspond to the region of your account:

- `Region.EU()`: Europe
- `Region.NA()`: North-America
- `Region.SA()`: South-America
- `Region.OC()`: Oceania

If you're unsure about your region, have a look at your [company settings page](https://app.seats.io/company-settings).

### Creating a chart and an event

```csharp
using SeatsioDotNet;
using SeatsioDotNet.Charts;
using SeatsioDotNet.Events;

var client = new SeatsioClient(Region.EU(), "<WORKSPACE SECRET KEY>");
var chart = await client.Charts.CreateAsync();
var evnt = await client.Events.CreateAsync(chart.Key);
```

### Booking objects

```csharp
using SeatsioDotNet;

var client = new SeatsioClient(Region.EU(), "<WORKSPACE SECRET KEY>");
await client.Events.BookAsync(<EVENT KEY>, new [] { "A-1", "A-2"});
```

### Releasing objects

```csharp
using SeatsioDotNet;

var client = new SeatsioClient(Region.EU(), "<WORKSPACE SECRET KEY>");
await client.Events.ReleaseAsync(<EVENT KEY>, new [] { "A-1", "A-2"});
```

### Booking objects that have been held

```csharp
using SeatsioDotNet;

var client = new SeatsioClient(Region.EU(), "<WORKSPACE SECRET KEY>");
await client.Events.BookAsync(<EVENT KEY>, new [] { "A-1", "A-2"}, <A HOLD TOKEN>);
```

### Changing object status

```csharp
using SeatsioDotNet;

var client = new SeatsioClient(Region.EU(), "<WORKSPACE SECRET KEY>");
await client.Events.ChangeObjectStatusAsync(""<EVENT KEY>"", new [] { "A-1", "A-2"}, "unavailable");
```

### Retrieving the published version of a chart (i.e. the actual drawing, containing the venue type, categories etc.)

```csharp
using SeatsioDotNet;

var client = new SeatsioClient(Region.EU(), "<WORKSPACE SECRET KEY>");
var drawing = await client.Charts.RetrievePublishedVersionAsync(<CHART KEY>);
Console.WriteLine(drawing.VenueType);
```

### Retrieving object category and status (and other information)

```csharp
using SeatsioDotNet;

var client = new SeatsioClient(Region.EU(), "<WORKSPACE SECRET KEY>");
var objectInfos = await Client.Events.RetrieveObjectInfosAsync(evnt.Key, new string[] {"A-1", "A-2"});

Console.WriteLine(objectInfos["A-1"].CategoryKey);
Console.WriteLine(objectInfos["A-1"].CategoryLabel);
Console.WriteLine(objectInfos["A-1"].Status);

Console.WriteLine(objectInfos["A-2"].CategoryKey);
Console.WriteLine(objectInfos["A-2"].CategoryLabel);
Console.WriteLine(objectInfos["A-2"].Status);
```

### Listing a chart's categories

```csharp
var client = new SeatsioClient(Region.EU(), "<WORKSPACE SECRET KEY>");
IEnumerable<Category> categoryList = await client.Charts.ListCategoriesAsync(<chart key>);
foreach (var category in categoryList)
{
    Console.Write(category.Label);
}
```

### Updating a category

```csharp
var client = new SeatsioClient(Region.EU(), "<WORKSPACE SECRET KEY>");
await Client.Charts.UpdateCategoryAsync(chart.Key, 1, new CategoryUpdateParams("Updated label", "#bbbbbb", true));```
```

### Listing all charts

```csharp
using SeatsioDotNet;

var client = new SeatsioClient(Region.EU(), "<WORKSPACE SECRET KEY>");

var charts = await client.Charts.ListAllAsync();
foreach (var chart in charts)
{
  Console.WriteLine("Chart " + chart.Key);
}
```

Note: `listAllAsync()` returns an IAsyncEnumerable`, which under the hood calls the seats.io API to fetch charts page by page. So multiple API calls may be done underneath to fetch all charts.

### Listing charts page by page

E.g. to show charts in a paginated list on a dashboard.

```csharp
// ... user initially opens the screen ...

var firstPage = await client.Charts.ListFirstPageAsync();
foreach (var chart in firstPage.Items)
{
  Console.WriteLine("Chart " + chart.Key);
}
```

```csharp
// ... user clicks on 'next page' button ...

var nextPage = await client.Charts.ListPageAfterAsync(firstPage.NextPageStartsAfter);
foreach (var chart in nextPage.Items)
{
  Console.WriteLine("Chart " + chart.Key);
}
```

```csharp
// ... user clicks on 'previous page' button ...

var previousPage = await client.Charts.ListPageBeforeAsync(nextPage.PreviousPageEndsBefore);
foreach (var chart in previousPage.Items)
{
  Console.WriteLine("Chart " + chart.Key);
}
```

### Creating a workspace

```csharp
using SeatsioDotNet;

var client = new SeatsioClient(Region.EU(), "<COMPANY ADMIN KEY>");
await client.Workspaces.CreateAsync("a workspace");
```

### Creating a chart and an event with the company admin key

```csharp
using SeatsioDotNet;

var client = new SeatsioClient(Region.EU(), "<COMPANY ADMIN KEY>", "<WORKSPACE PUBLIC KEY>"); // workspace public key can be found on https://app.seats.io/workspace-settings
var chart = await client.Charts.CreateAsync();
var evnt = await client.Events.CreateAsync(chart.Key);
```

## Error handling

When an API call results in a 4xx or 5xx error (e.g. when a chart could not be found), a SeatsioException is thrown.

This exception contains a message string describing what went wrong, and also these properties:

- `Errors`: a list of errors that the server returned. In most cases, this list will contain only one element.
- `RequestId`: the identifier of the request you made. Please mention this to us when you have questions, as it will make debugging easier.
- `IdempotencyKey`: the `Idempotency-Key` (a `Guid`) sent with a write (see [Idempotency](#idempotency)), or `null` for other requests.
- `OutcomeIsUnknown`: `true` when a write may or may not have been executed. See [Unknown outcome](#unknown-outcome).
- `Status`: the HTTP status of the response, or `null` when no response arrived.

If the server returns an error response without an error code (for example, an empty `errors` list), the message contains the HTTP status and the response body. When no response arrived at all, the exception has the underlying exception as its `InnerException`; a timeout is a `SeatsioTimeoutException` (a subclass of `SeatsioException`).

## Idempotency

Every write (any request other than `GET`, `HEAD` or `OPTIONS`; in this SDK, every `POST` and `DELETE`) is sent with an `Idempotency-Key` header, a v4 UUID generated by the client. When idempotency is turned on for your company, the server executes a request with a given key at most once, and replays the original response when it receives the same request with the same key again. The server keeps a key for 10 minutes. When idempotency is off, the server ignores the key and says so in the `Idempotency-Key-Status: ignored` response header. Idempotency can be turned on or off at any time, so the client never assumes that the server honours the key.

## Automatic retries

The client retries a request automatically, with the same idempotency key, when:

- the request didn't reach the server (for example, the connection was refused, or connecting timed out);
- the server was rate limiting (`429 - Too Many Requests`);
- an earlier request with the same key was still being executed (`409` with error code `IDEMPOTENCY_KEY_IN_USE`);
- the server had an internal error (`5xx`): a `GET` always, a `POST` or `DELETE` only when the response has `Idempotency-Key-Status: executed`, which means the server ran the write under its key and will replay or run it once on a retry;
- the response to a `GET` was lost (for example, a connection reset). A `GET` that hits the client's timeout is not retried: a query that took too long once will most likely take too long again.

A `POST` or `DELETE` is not retried after a lost response (for example, a timeout or a connection reset), or after a `5xx` without `Idempotency-Key-Status: executed` (for example, a `502` or `504` from a load balancer, or a `5xx` marked `ignored`). The write may have run, and if the server didn't honour the key, a retry would run it again. The client throws at once, with `OutcomeIsUnknown` set to `true`. For the same reason, once a `POST` or `DELETE` may have run, the client stops retrying it as soon as a response says `Idempotency-Key-Status: ignored`, even a `429`.

Other errors are not retried. A redirect on a write is not followed: it results in a `SeatsioException`.

The wait between retries grows exponentially and is randomized (jitter), so that concurrent clients don't retry in lockstep. When the response has a `Retry-After` header in seconds, the client waits at least that long. If `Retry-After` is more than 30 seconds (for example, when a daily limit was reached), the client doesn't wait and throws right away.

By default the client retries 5 times before giving up (after 6 to 12 seconds of waiting, unless `Retry-After` asks for longer). Only a `429` or an `IDEMPOTENCY_KEY_IN_USE` can use all 5 retries. Any other failure (a request that didn't reach the server, a `5xx` or a lost response) is retried at most 2 times, so that a call makes at most 3 attempts while the server is having problems. Both kinds of retry count towards the 5. The waits of one request add up to at most 60 seconds: when that limit is reached, the client gives up even if retries are left. It also stops retrying when the `CancellationToken` you passed is cancelled. When it gives up, it throws the exception for the last attempt: a `RateLimitExceededException` (a subclass of `SeatsioException`) for a `429`, a `SeatsioException` otherwise.

To change the maximum number of retries, create the `SeatsioClient` as follows. The maximum can't be more than 5: a higher value counts as 5, so every retry of a write is sent well within the 10 minutes the server keeps its key. A maximum below 2 also lowers the retries after other failures; a higher maximum doesn't raise them.

```csharp
var client = new SeatsioClient(Region.EU(), "<WORKSPACE SECRET KEY>").SetMaxRetries(3);
```

Passing in 0 turns off the client's own retries. The `HttpClient` can still resend a `GET` by itself when a connection it reused closes before the answer arrives. It never does that for a `POST` or `DELETE`.

### Unknown outcome

If a `SeatsioException` has `OutcomeIsUnknown` set to `true`, the `POST` or `DELETE` may or may not have been executed. Check whether it was (for example, look the event up) before you call it again: a new call gets a new key, so the server executes it again.

`OutcomeIsUnknown` is `true` when an attempt's response was lost, or was a `5xx`, a redirect or `IDEMPOTENCY_KEY_IN_USE`, and no later attempt got a definite answer from a server that honoured the key. It is `false` when the server decided on the request (for example, a validation error), or when no attempt can have reached the server. A `401`, `403` or `407` on a retry leaves it `true`: an authentication check or a proxy answered before the request reached the write. So does any other `4xx` on a retry that has no `Idempotency-Key-Status` header, or has it set to `ignored`: such an answer doesn't come from a server that checked the key, so it says nothing about the earlier attempt. `GET` requests always have it set to `false`.

## Using a custom HttpClient

You can pass in a custom `HttpClient` (e.g. one that was created by a `IHttpClientFactory`):

```csharp
var httpClient = factory.CreateClient();
new SeatsioClient(Region.EU(), "<secret key>", httpClient);
```

Idempotency keys and automatic retries work the same with a custom `HttpClient`. Its handler must not follow redirects, and should give up connecting before the request times out (after 10 seconds), so that a connection that can't be made counts as never sent:

```csharp
var httpClient = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(5) });
```

A write that a custom `HttpClient` redirects anyway fails with a `SeatsioException` whose `OutcomeIsUnknown` is `true`.

`SeatsioMessageHandler` is obsolete: the client retries by itself, so the handler only turns off redirects. Its `maxRetries` argument is ignored; use `SetMaxRetries` instead. If you passed `0` to turn retries off, call `SetMaxRetries(0)`: otherwise the client now retries failed requests itself.
