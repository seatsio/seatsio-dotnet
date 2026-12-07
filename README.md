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

This exception contains a message string describing what went wrong, and also two other properties:

- `Errors`: a list of errors that the server returned. In most cases, this list will contain only one element.
- `RequestId`: the identifier of the request you made. Please mention this to us when you have questions, as it will make debugging easier.


## Retries and idempotent requests

Every write (POST, PUT, PATCH, DELETE) is sent with an `Idempotency-Key` header: a random UUID, the same for every retry of that call. The server uses it to make sure a retried write is executed only once.

The client retries a request automatically, up to 5 times with exponential backoff and jitter, when:

- the server answers `429 - Too Many Requests` (a `Retry-After` header is honored, up to 30 seconds);
- the server answers `409` with error code `IDEMPOTENCY_KEY_IN_USE` (another attempt with the same key is still running);
- the request could not reach the server at all (the host was not found, or the connection or TLS handshake failed or timed out), for up to 30 seconds;
- a write failed in a way that leaves its outcome unknown (e.g. a timeout or a reset connection), but only when the server has already shown that it honors idempotency keys for that URL, and only within 5 minutes of the first attempt.

Other errors, including `5xx` responses, are not retried.

We throw a `RateLimitExceededException` (which is a subclass of `SeatsioException`) when the retries for a `429` eventually fail.

To change the maximum number of retries, create the `SeatsioClient` as follows:

```csharp
var client = new SeatsioClient(Region.EU(), "<WORKSPACE SECRET KEY>").SetMaxRetries(3);
```

Passing in 0 disables retries completely. In that case, the client will never retry a failed request.

### When the client gives up

A `SeatsioException` tells you whether the request may have been executed:

- `OutcomeIsUnknown` is `false`: the request was not executed.
- `OutcomeIsUnknown` is `true` and `IsSafeToRetryWithSameKey` is `true`: repeat the call with the same idempotency key. The server executes it at most once. This is only possible within 5 minutes of the first attempt: after that, the call fails before it is sent, with a `SeatsioException` whose `IsSafeToRetryWithSameKey` is `false`. It also fails that way, without being sent, if the server has answered `Idempotency-Key-Status: ignored` to any write since `e` was thrown, because the key can no longer be trusted.

  ```csharp
  try
  {
      await client.Events.BookAsync(eventKey, new[] { "A-1" });
  }
  catch (SeatsioException e) when (e.OutcomeIsUnknown && e.IsSafeToRetryWithSameKey)
  {
      await client.WithIdempotencyKey(e).Events.BookAsync(eventKey, new[] { "A-1" });
  }
  ```

- `OutcomeIsUnknown` is `true` and `IsSafeToRetryWithSameKey` is `false`: check the state yourself before trying again, because a blind retry could execute the request twice.

`Replayed` is `true` when the server answered with the stored result of an earlier attempt with the same key.

You can also choose the key yourself. Every write made through the returned client sends it, and the original client keeps sending a new key for each write:

```csharp
var keyedClient = client.WithIdempotencyKey(Guid.NewGuid());
```

The key's 5-minute window starts at the first write through that client that may have reached the server. When several writes go through it at once, the one that started first sets the window, whichever is answered first, and even while it is still waiting for its answer. Later writes through it count as retries with the same key: the client retries them only within that window, and once it has closed, they fail before they are sent. A client made with `WithIdempotencyKey(e)` from the exception of one of these writes keeps that window too.

A client returned by `WithIdempotencyKey` shares its maximum number of retries with the original client: calling `SetMaxRetries` on either one changes it for both.

## Using a custom HttpClient

You can pass in a custom `HttpClient` (e.g. one that was created by a `IHttpClientFactory`):

```csharp
services.AddHttpClient("seatsio")
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        ConnectTimeout = TimeSpan.FromSeconds(5)
    });

var httpClient = factory.CreateClient("seatsio");
new SeatsioClient(Region.EU(), "<secret key>", httpClient);
```

The client sends idempotency keys and retries requests with a custom `HttpClient` too, provided its handler is set up as above:

- It must not follow redirects automatically (`AllowAutoRedirect = false`, which is not the .NET default): the client follows redirects itself for reads, and must not follow them for writes. A write that the handler redirected anyway fails with a `SeatsioException` whose `OutcomeIsUnknown` is `true`.
- It needs a `ConnectTimeout` shorter than the 10-second request timeout (the .NET default is infinite). It covers the TLS handshake too. Without one, a connection attempt that hangs ends as a request timeout: the client can't tell that the request never reached the server, so it doesn't retry it, and reports a write as `OutcomeIsUnknown`.

`SeatsioMessageHandler` is obsolete, but code that uses it still works. It no longer retries by itself: the client retries up to the handler's `maxRetries` times instead, unless you call `SetMaxRetries`, which wins. It does not follow redirects, but it has no `ConnectTimeout`, so prefer a `SocketsHttpHandler` set up as above, with `SetMaxRetries` for the number of retries.

If you add your own retry logic on top, turn the built-in retries off with `SetMaxRetries(0)`, or the two multiply. There's an example in [CustomHttpClientTest.cs](SeatsioDotNet.Test/CustomHttpClientTest.cs).