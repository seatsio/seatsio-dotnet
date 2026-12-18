using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SeatsioDotNet.Test.Retries;

public sealed class FakeServer : IDisposable
{
    public enum AfterReply
    {
        KeepConnectionOpen,
        CloseConnection,
        CloseConnectionGracefully
    }

    public delegate Task<AfterReply> Reply(Stream stream);

    public delegate Task<Reply> Dispatcher(RecordedRequest request, int requestCountSoFar);

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly object _lock = new();
    private readonly Queue<Reply> _replies = new();
    private readonly List<RecordedRequest> _requests = new();
    private readonly List<Socket> _sockets = new();
    private Reply _always;

    public FakeServer()
    {
        _listener.Start();
        _ = Task.Run(AcceptAsync);
    }

    public string Url => "http://127.0.0.1:" + ((IPEndPoint) _listener.LocalEndpoint).Port;

    public FakeServer Enqueue(Reply reply)
    {
        lock (_lock)
        {
            _replies.Enqueue(reply);
        }

        return this;
    }

    public FakeServer Enqueue(Reply reply, int times)
    {
        for (var i = 0; i < times; i++)
        {
            Enqueue(reply);
        }

        return this;
    }

    public FakeServer Always(Reply reply)
    {
        lock (_lock)
        {
            _always = reply;
        }

        return this;
    }

    public Dispatcher DispatchInsteadOfQueue { get; set; }

    public List<RecordedRequest> Requests
    {
        get
        {
            lock (_lock)
            {
                return _requests.ToList();
            }
        }
    }

    public int RequestCount => Requests.Count;

    public static Reply Json(int status, string body, params (string Name, string Value)[] headers)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var head = new StringBuilder($"HTTP/1.1 {status} Status{status}\r\nContent-Type: application/json\r\nContent-Length: {bytes.Length}\r\n");
        foreach (var (name, value) in headers)
        {
            head.Append(name).Append(": ").Append(value).Append("\r\n");
        }

        head.Append("\r\n");
        return async stream =>
        {
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()).Concat(bytes).ToArray());
            return AfterReply.KeepConnectionOpen;
        };
    }

    public static Reply Ok(string body = "{}") => Json(200, body);

    public static Reply Errors(int status, string code, params (string Name, string Value)[] headers) =>
        Json(status, "{\"errors\": [{\"code\": \"" + code + "\", \"message\": \"" + code + " message\"}], \"requestId\": \"aRequestId\"}", headers);

    public static (string Name, string Value) KeyStatus(string status) => ("Idempotency-Key-Status", status);

    public static Reply ServerError(params (string Name, string Value)[] headers) => Errors(500, "INTERNAL_ERROR", headers);

    public static Reply ExecutedServerError() => ServerError(KeyStatus("executed"));

    public static Reply KeyInUse(params (string Name, string Value)[] headers) => Errors(409, "IDEMPOTENCY_KEY_IN_USE", headers);

    public static Reply Html(int status, string body) => async stream =>
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status} Status{status}\r\nContent-Type: text/html\r\nContent-Length: {bytes.Length}\r\n\r\n")
            .Concat(bytes).ToArray());
        return AfterReply.KeepConnectionOpen;
    };

    public static Reply RateLimited(params (string Name, string Value)[] headers) => Errors(429, "RATE_LIMIT_EXCEEDED", headers);

    public static Reply Redirect(string location) => async stream =>
    {
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 302 Found\r\nLocation: {location}\r\nContent-Length: 0\r\n\r\n"));
        return AfterReply.KeepConnectionOpen;
    };

    public static Reply ClosesWithoutAnswer() => _ => Task.FromResult(AfterReply.CloseConnection);

    public static Reply ClosesGracefullyWithoutAnswer() => _ => Task.FromResult(AfterReply.CloseConnectionGracefully);

    public static Reply TruncatedBody() => async stream =>
    {
        await stream.WriteAsync(Encoding.ASCII.GetBytes(
            "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 100\r\n\r\n{\"a\": \"cut"));
        await stream.FlushAsync();
        return AfterReply.CloseConnection;
    };

    public static Reply AnswersAfter(TimeSpan delay) => async stream =>
    {
        await Task.Delay(delay);
        return await Ok()(stream);
    };

    public static IEnumerable<object[]> LostResponses() => new[]
    {
        new object[] { "closes without answer" },
        new object[] { "truncated body" }
    };

    public static Reply LostResponse(string name) => name switch
    {
        "closes without answer" => ClosesWithoutAnswer(),
        "truncated body" => TruncatedBody(),
        _ => throw new ArgumentException(name)
    };

    public static string UrlNobodyListensOn()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint) listener.LocalEndpoint).Port;
        listener.Stop();
        return "http://127.0.0.1:" + port;
    }

    private async Task AcceptAsync()
    {
        while (true)
        {
            Socket socket;
            try
            {
                socket = await _listener.AcceptSocketAsync();
            }
            catch (Exception)
            {
                return;
            }

            lock (_lock)
            {
                _sockets.Add(socket);
            }

            _ = Task.Run(() => ServeAsync(socket));
        }
    }

    private async Task ServeAsync(Socket socket)
    {
        try
        {
            await using var stream = new NetworkStream(socket, true);
            while (true)
            {
                var request = await ReadRequest(stream);
                if (request == null)
                {
                    return;
                }

                Reply reply;
                int count;
                lock (_lock)
                {
                    _requests.Add(request);
                    count = _requests.Count;
                    reply = _replies.Count > 0 ? _replies.Dequeue() : _always ?? Json(404, "\"no reply queued\"");
                }

                if (DispatchInsteadOfQueue != null)
                {
                    reply = await DispatchInsteadOfQueue(request, count);
                }

                var afterReply = await reply(stream);
                if (afterReply == AfterReply.CloseConnection)
                {
                    socket.LingerState = new LingerOption(true, 0);
                    return;
                }

                if (afterReply == AfterReply.CloseConnectionGracefully)
                {
                    socket.Shutdown(SocketShutdown.Both);
                    return;
                }
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or SocketException)
        {
        }
    }

    private static async Task<RecordedRequest> ReadRequest(Stream stream)
    {
        var buffer = new byte[1];
        var head = new StringBuilder();
        while (!head.ToString().EndsWith("\r\n\r\n"))
        {
            if (await stream.ReadAsync(buffer) == 0)
            {
                return null;
            }

            head.Append((char) buffer[0]);
        }

        var lines = head.ToString().Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var requestLine = lines[0].Split(' ');
        var headers = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':');
            var name = line[..colon];
            if (!headers.TryGetValue(name, out var values))
            {
                headers[name] = values = new List<string>();
            }

            values.Add(line[(colon + 1)..].Trim());
        }

        var length = headers.TryGetValue("Content-Length", out var lengths) ? int.Parse(lengths[0]) : 0;
        var body = new byte[length];
        for (var read = 0; read < length;)
        {
            var n = await stream.ReadAsync(body.AsMemory(read));
            if (n == 0)
            {
                return null;
            }

            read += n;
        }

        return new RecordedRequest(requestLine[0], requestLine[1], headers, Encoding.UTF8.GetString(body));
    }

    public void Dispose()
    {
        _listener.Stop();
        lock (_lock)
        {
            foreach (var socket in _sockets)
            {
                socket.Dispose();
            }
        }
    }
}

public sealed record RecordedRequest(string Method, string Path, Dictionary<string, List<string>> Headers, string Body)
{
    public string Header(string name) => Headers.TryGetValue(name, out var values) ? values.Single() : null;

    public List<string> HeaderValues(string name) => Headers.TryGetValue(name, out var values) ? values : new List<string>();

    public string IdempotencyKey => Header("Idempotency-Key");
}
