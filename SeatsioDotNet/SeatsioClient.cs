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

        internal SharedIdempotencyState SharedIdempotencyState => RestClient.State;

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

        public SeatsioClient WithIdempotencyKey(Guid idempotencyKey)
        {
            if (!IsRandomUuid(idempotencyKey))
            {
                throw new ArgumentException("The idempotency key must be a version 4 (random) UUID, but was " + idempotencyKey, nameof(idempotencyKey));
            }

            return new SeatsioClient(RestClient.Derive(idempotencyKey, null));
        }

        public SeatsioClient WithIdempotencyKey(SeatsioException exception)
        {
            ArgumentNullException.ThrowIfNull(exception);
            if (!exception.IsSafeToRetryWithSameKey)
            {
                throw new ArgumentException("Retrying with the idempotency key of this exception is not safe: the request could execute twice.", exception);
            }

            return new SeatsioClient(RestClient.Derive(exception.IdempotencyKey!.Value, exception.WindowToInherit, exception.IgnoredCountWhenThrown));
        }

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
                Timeout = SeatsioRestClient.RequestTimeout
            };
            var client = new SeatsioRestClient(options, httpClient ?? SeatsioRestClient.CreateHttpClient(),
                new SharedIdempotencyState(SeatsioRestClient.DefaultMaxRetries, clock), null, null);
            client.AddDefaultHeader("X-Client-Lib", ".NET");

            if (!string.IsNullOrEmpty(workspaceKey))
            {
                client.AddDefaultHeader("X-Workspace-Key", workspaceKey.ToString());
            }

            return client;
        }
    }
}

[Obsolete("Retries are built into SeatsioClient, whatever HttpClient it uses: set their number with " +
          "SeatsioClient.SetMaxRetries(n), and pass an HttpClient whose handler has AllowAutoRedirect = false and a ConnectTimeout.")]
public class SeatsioMessageHandler : HttpClientHandler
{
    private readonly int _maxRetries;

    public SeatsioMessageHandler(int maxRetries)
    {
        _maxRetries = maxRetries;
        AllowAutoRedirect = false;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        HandlerMaxRetries.Report(_maxRetries);
        return base.SendAsync(request, cancellationToken);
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