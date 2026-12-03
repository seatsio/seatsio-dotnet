using System;
using System.Net.Http;
using System.Threading.Tasks;

namespace SeatsioDotNet.Test.Idempotency;

public abstract class IdempotencyTestBase
{
    internal const string BaseUrl = "http://api.seatsio.test";

    internal readonly FakeHandler Handler = new();
    internal readonly FakeClock Clock = new();
    internal readonly SeatsioClient Client;

    protected IdempotencyTestBase()
    {
        Client = new SeatsioClient("secret", "workspace-key", BaseUrl, new HttpClient(Handler), Clock);
    }

    protected Task Write(SeatsioClient client = null) => (client ?? Client).Charts.CreateAsync();

    protected Task Read(SeatsioClient client = null) => (client ?? Client).Charts.RetrieveAsync("chartKey");

    protected static async Task<SeatsioException> Fails(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (SeatsioException e)
        {
            return e;
        }

        throw new Exception("Expected a SeatsioException");
    }
}
