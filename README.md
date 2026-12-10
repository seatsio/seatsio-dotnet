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
- `OutcomeIsUnknown`: `true` when a write may or may not have been executed: an attempt's response was lost, or the server answered with a `5xx`, a redirect or `IDEMPOTENCY_KEY_IN_USE`, and no later retry got a definite answer. See [Retrying by hand](#retrying-by-hand).

If the server returns an error response without an error code (for example, an empty `errors` list), the message contains the HTTP status and the response body. When no response arrived at all, the exception has the underlying exception as its `InnerException`; a timeout is a `SeatsioTimeoutException` (a subclass of `SeatsioException`).

## Idempotency

Every write (any request other than `GET`, `HEAD` or `OPTIONS`; in this SDK, every `POST` and `DELETE`) is sent with an `Idempotency-Key` header, a v4 UUID generated by the client. The server executes a request with a given key at most once, and replays the original response when it receives the same request with the same key again. The server keeps a key for 10 minutes.

## Automatic retries

The client retries a request automatically, with the same idempotency key, when:

- the request didn't reach the server (for example, the connection was refused);
- the response was lost (for example, a timeout or a connection reset);
- the server was rate limiting (`429 - Too Many Requests`);
- the server had an internal error (`5xx`);
- an earlier request with the same key was still being executed (`409` with error code `IDEMPOTENCY_KEY_IN_USE`).

Other errors are not retried. A redirect on a write is not followed: it results in a `SeatsioException`.

The wait between retries grows exponentially and is randomized (jitter), so that concurrent clients don't retry in lockstep. When the response has a `Retry-After` header in seconds, the client waits at least that long. If `Retry-After` is more than 30 seconds (for example, when a daily limit was reached), the client doesn't wait and throws a `RateLimitExceededException` right away.

By default the client retries 5 times before giving up. It doesn't start a retry more than 5 minutes after the first attempt, and it stops retrying when the `CancellationToken` you passed is cancelled. When it gives up, it throws the exception for the last attempt: a `RateLimitExceededException` (a subclass of `SeatsioException`) for a `429`, a `SeatsioException` otherwise.

To change the maximum number of retries, create the `SeatsioClient` as follows:

```csharp
var client = new SeatsioClient(Region.EU(), "<WORKSPACE SECRET KEY>").SetMaxRetries(3);
```

Passing in 0 disables automatic retries completely.

### Retrying by hand

If the retries ran out and `e.OutcomeIsUnknown` is `true`, the write may or may not have been executed. You can send it again with the same key, and the server will execute it at most once:

```csharp
try
{
    await client.Events.CreateAsync(chartKey);
}
catch (SeatsioException e) when (e.OutcomeIsUnknown)
{
    await client.WithIdempotencyKey(e.IdempotencyKey.Value).Events.CreateAsync(chartKey);
}
```

- Retry within 5 minutes. After 10 minutes the server has forgotten the key, and a retry executes the operation again.
- Use a key for one operation only, and send the same request with it. A different request with the same key is rejected with a `422`.
- Don't send the same key from two threads at once.

You can also supply your own key with `WithIdempotencyKey(Guid)`. It must be a v4 UUID (`Guid.NewGuid()` gives you one), otherwise `WithIdempotencyKey()` throws an `ArgumentException`. The client it returns has the same settings as the one it was made from, including the maximum number of retries.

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

`SeatsioMessageHandler` is obsolete: the client retries by itself, so the handler only turns off redirects. Its `maxRetries` argument is ignored; use `SetMaxRetries` instead.
