using System;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using RestSharp;
using RestSharp.Authenticators;
using RestSharp.Serializers.Json;
using SeatsioDotNet.Idempotency;
using SeatsioDotNet.Reports.Usage;

namespace SeatsioDotNet
{
    public class SeatsioClient
    {
        public Charts.Charts Charts { get; }
        public Events.Events Events { get; }
        public Workspaces.Workspaces Workspaces { get; }
        public HoldTokens.HoldTokens HoldTokens { get; }
        public Reports.Events.EventReports EventReports { get; }
        public Reports.Charts.ChartReports ChartReports { get; }
        public UsageReports UsageReports { get; }
        public Seasons.Seasons Seasons { get; }
        public EventLog.EventLog EventLog { get; }
        public TicketBuyers.TicketBuyers TicketBuyers { get; }

        private readonly SeatsioRestClient RestClient;

        internal IdempotencyState IdempotencyState => RestClient.State;

        static SeatsioClient()
        {
            ServicePointManager.SecurityProtocol = ServicePointManager.SecurityProtocol | SecurityProtocolType.Tls12;
        }

        public SeatsioClient(string secretKey, string workspaceKey, string baseUrl, HttpClient httpClient = null)
            : this(CreateRestClient(secretKey, workspaceKey, baseUrl, httpClient, SystemRetryClock.Instance))
        {
        }

        internal SeatsioClient(string secretKey, string workspaceKey, string baseUrl, HttpClient httpClient, IRetryClock clock)
            : this(CreateRestClient(secretKey, workspaceKey, baseUrl, httpClient, clock))
        {
        }

        private SeatsioClient(SeatsioRestClient restClient)
        {
            RestClient = restClient;
            Charts = new Charts.Charts(RestClient);
            Events = new Events.Events(RestClient);
            Workspaces = new Workspaces.Workspaces(RestClient);
            HoldTokens = new HoldTokens.HoldTokens(RestClient);
            EventReports = new Reports.Events.EventReports(RestClient);
            ChartReports = new Reports.Charts.ChartReports(RestClient);
            UsageReports = new UsageReports(RestClient);
            Seasons = new Seasons.Seasons(RestClient, this);
            EventLog = new EventLog.EventLog(RestClient);
            TicketBuyers = new TicketBuyers.TicketBuyers(RestClient);
        }

        /// <summary>
        /// Returns a new client that sends <paramref name="idempotencyKey"/> with every write. This client is unchanged.
        /// The new client shares retry settings and what it learns about the server with this one.
        /// </summary>
        /// <param name="idempotencyKey">a random (version 4) UUID</param>
        public SeatsioClient WithIdempotencyKey(Guid idempotencyKey)
        {
            if (!IsRandomUuid(idempotencyKey))
            {
                throw new ArgumentException("The idempotency key must be a version 4 (random) UUID, but was " + idempotencyKey, nameof(idempotencyKey));
            }

            return new SeatsioClient(RestClient.Derive(idempotencyKey, null));
        }

        /// <summary>
        /// Returns a new client that repeats a failed write with the idempotency key of <paramref name="exception"/>,
        /// within the idempotency key window of the original request. Only allowed when
        /// <see cref="SeatsioException.IsSafeToRetryWithSameKey"/> is true. This client is unchanged.
        /// </summary>
        public SeatsioClient WithIdempotencyKey(SeatsioException exception)
        {
            ArgumentNullException.ThrowIfNull(exception);
            if (!exception.IsSafeToRetryWithSameKey)
            {
                throw new ArgumentException("Retrying with the idempotency key of this exception is not safe: the request could execute twice.", exception);
            }

            return new SeatsioClient(RestClient.Derive(exception.IdempotencyKey!.Value, exception.IdempotencyKeyWindow));
        }

        /// <summary>
        /// Sets how many times a request is retried. 0 disables retries. Applies to this client and to every client
        /// derived from it or that it was derived from.
        /// </summary>
        public SeatsioClient SetMaxRetries(int maxRetries)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(maxRetries);
            RestClient.State.MaxRetries = maxRetries;
            return this;
        }

        private static bool IsRandomUuid(Guid guid)
        {
            var text = guid.ToString("D");
            return text[14] == '4' && text[19] is '8' or '9' or 'a' or 'b';
        }

        public SeatsioClient(Region region, string secretKey, string workspaceKey, HttpClient httpClient = null) : this(secretKey, workspaceKey,
            region.Url(), httpClient)
        {
        }

        public SeatsioClient(Region region, string secretKey, HttpClient httpClient = null) : this(region, secretKey, null, httpClient)
        {
        }

        private static SeatsioRestClient CreateRestClient(string secretKey, string workspaceKey, string baseUrl, HttpClient httpClient, IRetryClock clock)
        {
            var options = new RestClientOptions(baseUrl)
            {
                Authenticator = new HttpBasicAuthenticator(secretKey, null),
                Timeout = TimeSpan.FromSeconds(10)
            };
            var client = new SeatsioRestClient(options, httpClient ?? SeatsioRestClient.CreateHttpClient(),
                new IdempotencyState(SeatsioRestClient.DefaultMaxRetries, clock), null, null);
            client.AddDefaultHeader("X-Client-Lib", ".NET");

            if (!string.IsNullOrEmpty(workspaceKey))
            {
                client.AddDefaultHeader("X-Workspace-Key", workspaceKey.ToString());
            }

            return client;
        }
    }
}

/// <summary>
/// Retries now happen in <see cref="SeatsioRestClient"/>, for every <see cref="HttpClient"/>. This handler no longer
/// retries and ignores <c>maxRetries</c>: use <see cref="SeatsioClient.SetMaxRetries"/> instead.
/// </summary>
[Obsolete("SeatsioMessageHandler no longer retries and ignores maxRetries. Retries are built into SeatsioClient, " +
          "whatever HttpClient it uses: set their number with SeatsioClient.SetMaxRetries(n), and pass an HttpClient " +
          "whose handler has AllowAutoRedirect = false.")]
public class SeatsioMessageHandler : HttpClientHandler
{
    public SeatsioMessageHandler(int maxRetries)
    {
        AllowAutoRedirect = false;
    }
}

public class ObjectToInferredTypesConverter : JsonConverter<object>
{
    public override object Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType switch
        {
            JsonTokenType.True => true,
            JsonTokenType.False => false,
            JsonTokenType.Number when reader.TryGetInt64(out long l) => l,
            JsonTokenType.Number => reader.GetDouble(),
            JsonTokenType.String => reader.GetString()!,
            _ => JsonDocument.ParseValue(ref reader).RootElement.Clone()
        };

    public override void Write(
        Utf8JsonWriter writer,
        object objectToWrite,
        JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, objectToWrite, objectToWrite.GetType(), options);
}

public class DateOnlyConverter : JsonConverter<DateOnly>
{
    public override DateOnly Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var value = reader.GetString();
        return DateOnly.Parse(value!);
    }

    public override void Write(Utf8JsonWriter writer, DateOnly value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToString("yyyy-MM-dd"));
}