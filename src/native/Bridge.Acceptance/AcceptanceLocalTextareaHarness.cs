using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace HandyLocalChromeTranslatorBridge.Acceptance;

public sealed class AcceptanceLocalTextareaHarness : IAsyncDisposable
{
    private const int MaximumHeadersBytes = 16 * 1024;
    private const int MaximumValueBytes = 64 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly byte[] PageBytes = StrictUtf8.GetBytes("""
        <!doctype html>
        <html lang="en">
        <head>
          <meta charset="utf-8">
          <meta name="viewport" content="width=device-width,initial-scale=1">
          <meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; form-action 'none'; frame-ancestors 'none'">
          <title>Handy acceptance — local textarea</title>
          <style>body{font:18px Segoe UI,sans-serif;margin:32px;background:#f7f9fc;color:#172033}textarea{box-sizing:border-box;width:100%;height:70vh;padding:18px;border:2px solid #106bd8;border-radius:12px;font:20px Segoe UI,sans-serif}</style>
        </head>
        <body>
          <label for="hdt-target">Handy translated insertion target</label>
          <textarea id="hdt-target" aria-label="Handy translated insertion target" autofocus spellcheck="false"></textarea>
          <script>
            const target=document.getElementById('hdt-target');
            let pending=Promise.resolve();
            const sync=()=>{pending=pending.finally(()=>fetch('/value',{method:'POST',headers:{'Content-Type':'text/plain;charset=UTF-8'},body:target.value,cache:'no-store'}));};
            target.addEventListener('input',sync);
            window.addEventListener('load',()=>{fetch('/value',{cache:'no-store'}).then(r=>r.text()).then(v=>{target.value=v;target.focus();});});
          </script>
        </body>
        </html>
        """);

    private readonly object _sync = new();
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _serveTask;
    private string _value = string.Empty;
    private int _pageRequestCount;

    private AcceptanceLocalTextareaHarness(TcpListener listener)
    {
        _listener = listener;
        var endpoint = (IPEndPoint)listener.LocalEndpoint;
        PageUri = new Uri($"http://127.0.0.1:{endpoint.Port}/", UriKind.Absolute);
        _serveTask = Task.Run(ServeAsync);
    }

    public Uri PageUri { get; }
    public int PageRequestCount => Volatile.Read(ref _pageRequestCount);

    public void SetValue(string value)
    {
        if (StrictUtf8.GetByteCount(value) > MaximumValueBytes)
        {
            throw new InvalidDataException("Local textarea value exceeded its bound.");
        }
        lock (_sync)
        {
            _value = value;
        }
    }

    public static Task<AcceptanceLocalTextareaHarness> StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start(8);
        return Task.FromResult(new AcceptanceLocalTextareaHarness(listener));
    }

    public string ReadValue()
    {
        lock (_sync)
        {
            return _value;
        }
    }

    private async Task ServeAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
                _ = Task.Run(() => HandleClientAsync(client), _stop.Token);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (SocketException) when (_stop.IsCancellationRequested)
        {
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        using (client)
        {
            client.ReceiveTimeout = 5_000;
            client.SendTimeout = 5_000;
            await using var stream = client.GetStream();
            try
            {
                var request = await ReadRequestAsync(stream, _stop.Token).ConfigureAwait(false);
                if (!string.Equals(request.Host, PageUri.Authority, StringComparison.OrdinalIgnoreCase))
                {
                    await WriteResponseAsync(stream, 400, "Bad Request", "text/plain; charset=utf-8", [],
                        _stop.Token).ConfigureAwait(false);
                    return;
                }
                if (request.Method == "GET" && request.Path == "/")
                {
                    Interlocked.Increment(ref _pageRequestCount);
                    await WriteResponseAsync(stream, 200, "OK", "text/html; charset=utf-8", PageBytes,
                        _stop.Token).ConfigureAwait(false);
                    return;
                }
                if (request.Method == "GET" && request.Path == "/value")
                {
                    byte[] body;
                    lock (_sync)
                    {
                        body = StrictUtf8.GetBytes(_value);
                    }
                    await WriteResponseAsync(stream, 200, "OK", "text/plain; charset=utf-8", body,
                        _stop.Token).ConfigureAwait(false);
                    return;
                }
                if (request.Method == "POST" && request.Path == "/value")
                {
                    var value = StrictUtf8.GetString(request.Body);
                    lock (_sync)
                    {
                        _value = value;
                    }
                    await WriteResponseAsync(stream, 204, "No Content", "text/plain; charset=utf-8", [],
                        _stop.Token).ConfigureAwait(false);
                    return;
                }
                await WriteResponseAsync(stream, 404, "Not Found", "text/plain; charset=utf-8", [],
                    _stop.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is InvalidDataException or DecoderFallbackException or IOException)
            {
                if (!_stop.IsCancellationRequested)
                {
                    await WriteResponseAsync(stream, 400, "Bad Request", "text/plain; charset=utf-8", [],
                        _stop.Token).ConfigureAwait(false);
                }
            }
        }
    }

    private static async Task<Request> ReadRequestAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var collected = new List<byte>(1024);
        var buffer = new byte[2048];
        var headerEnd = -1;
        while (headerEnd < 0)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new InvalidDataException("Local textarea request ended before headers.");
            }
            collected.AddRange(buffer.AsSpan(0, read).ToArray());
            if (collected.Count > MaximumHeadersBytes + MaximumValueBytes)
            {
                throw new InvalidDataException("Local textarea request exceeded its bound.");
            }
            headerEnd = FindHeaderEnd(collected);
            if (headerEnd < 0 && collected.Count > MaximumHeadersBytes)
            {
                throw new InvalidDataException("Local textarea headers exceeded their bound.");
            }
        }

        var headerText = Encoding.ASCII.GetString(CollectionsMarshal.AsSpan(collected)[..headerEnd]);
        var lines = headerText.Split("\r\n", StringSplitOptions.None);
        var requestLine = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (requestLine.Length != 3 || requestLine[2] != "HTTP/1.1" ||
            requestLine[0] is not ("GET" or "POST") || !requestLine[1].StartsWith("/", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Local textarea request line is invalid.");
        }
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var separator = line.IndexOf(':');
            if (separator <= 0 || !headers.TryAdd(line[..separator], line[(separator + 1)..].Trim()))
            {
                throw new InvalidDataException("Local textarea request headers are invalid.");
            }
        }
        if (!headers.TryGetValue("Host", out var host))
        {
            throw new InvalidDataException("Local textarea request is missing Host.");
        }
        var contentLength = 0;
        if (headers.TryGetValue("Content-Length", out var rawLength) &&
            (!int.TryParse(rawLength, out contentLength) || contentLength is < 0 or > MaximumValueBytes))
        {
            throw new InvalidDataException("Local textarea request body length is invalid.");
        }
        if (requestLine[0] == "POST" && !headers.TryGetValue("Content-Length", out _))
        {
            throw new InvalidDataException("Local textarea POST requires Content-Length.");
        }

        var bodyOffset = headerEnd + 4;
        while (collected.Count - bodyOffset < contentLength)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new InvalidDataException("Local textarea request body ended early.");
            }
            collected.AddRange(buffer.AsSpan(0, read).ToArray());
        }
        return new Request(requestLine[0], requestLine[1], host,
            CollectionsMarshal.AsSpan(collected).Slice(bodyOffset, contentLength).ToArray());
    }

    private static int FindHeaderEnd(List<byte> bytes)
    {
        for (var index = 0; index <= bytes.Count - 4; index++)
        {
            if (bytes[index] == '\r' && bytes[index + 1] == '\n' &&
                bytes[index + 2] == '\r' && bytes[index + 3] == '\n')
            {
                return index;
            }
        }
        return -1;
    }

    private static async Task WriteResponseAsync(
        NetworkStream stream,
        int status,
        string reason,
        string contentType,
        byte[] body,
        CancellationToken cancellationToken)
    {
        var header = StrictUtf8.GetBytes(
            $"HTTP/1.1 {status} {reason}\r\n" +
            $"Content-Type: {contentType}\r\n" +
            "Cache-Control: no-store\r\n" +
            "Content-Security-Policy: default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; form-action 'none'; frame-ancestors 'none'\r\n" +
            "X-Content-Type-Options: nosniff\r\n" +
            $"Content-Length: {body.Length}\r\n" +
            "Connection: close\r\n\r\n");
        await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        if (body.Length > 0)
        {
            await stream.WriteAsync(body, cancellationToken).ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _listener.Stop();
        try
        {
            await _serveTask.ConfigureAwait(false);
        }
        catch (SocketException)
        {
        }
        _stop.Dispose();
    }

    private sealed record Request(string Method, string Path, string Host, byte[] Body);
}
