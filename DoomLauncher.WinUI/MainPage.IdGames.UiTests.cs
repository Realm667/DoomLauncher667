using System.Net;
using System.Net.Sockets;
using System.Text;
using DoomLauncher.WinUI.Services;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private async Task CheckIdGamesBrowserAsync(string root, Action<bool, string> check)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var caseRoot = Path.Combine(root, "browser-test-" + Guid.NewGuid().ToString("N")[..8]);
        using var browser = new IdGamesBrowser(() => _app.MainWindow, _app.Localization, caseRoot);
        var uri = new Uri($"http://{listener.LocalEndpoint}/idgames/api/api.php?action=latestfiles");
        const string apiBody = """{"content":{"file":{"id":42}}}""";
        const string sessionCookie = "fixture-session=verified";

        // Chromium can open speculative connections that send no HTTP request.
        using var idle = new TcpClient();
        await idle.ConnectAsync((IPEndPoint)listener.LocalEndpoint, cancellation.Token);
        var server = ServeAsync();
        try
        {
            var json = await browser.GetJsonAsync(uri, interactive: true, cancellation.Token);
            check(json == apiBody, "Native WebView2 returns API JSON after verification with an idle connection open");
            json = await browser.GetJsonAsync(uri, interactive: false, cancellation.Token);
            check(json == apiBody, "Native WebView2 reuses the established browser session with the verification window hidden");
        }
        finally
        {
            cancellation.Cancel();
            try { await server; }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        }

        async Task ServeAsync()
        {
            var requests = new List<Task>();
            try
            {
                while (true)
                {
                    var client = await listener.AcceptTcpClientAsync(cancellation.Token).ConfigureAwait(false);
                    requests.Add(HandleAsync(client));
                }
            }
            finally { await Task.WhenAll(requests).ConfigureAwait(false); }
        }

        async Task HandleAsync(TcpClient client)
        {
            using (client)
            {
                try
                {
                    using var stream = client.GetStream();
                    using var reader = new StreamReader(stream, leaveOpen: true);
                    var request = await reader.ReadLineAsync(cancellation.Token).ConfigureAwait(false);
                    if (request is null)
                        return;

                    var verified = false;
                    while (await reader.ReadLineAsync(cancellation.Token).ConfigureAwait(false) is { Length: > 0 } header)
                    {
                        if (header.StartsWith("Cookie:", StringComparison.OrdinalIgnoreCase))
                            verified |= header.Contains(sessionCookie, StringComparison.Ordinal);
                    }

                    var api = request.StartsWith("GET " + uri.PathAndQuery + " ", StringComparison.Ordinal);
                    var challenge = api && !verified;
                    var body = challenge
                        ? """<html><head><meta http-equiv="refresh" content="1"></head><body>Verification fixture</body></html>""" + new string(' ', 512)
                        : api ? apiBody : "";
                    var status = challenge ? "403 Forbidden" : api ? "200 OK" : "404 Not Found";
                    var headers = challenge
                        ? $"Content-Type: text/html\r\ncf-mitigated: challenge\r\nSet-Cookie: {sessionCookie}; Path=/idgames/api; HttpOnly\r\n"
                        : "Content-Type: application/json\r\n";
                    var response = $"HTTP/1.1 {status}\r\n{headers}Cache-Control: no-store\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(response), cancellation.Token).ConfigureAwait(false);
                }
                catch (IOException)
                {
                    // The WebView can close a speculative connection before sending its request.
                }
            }
        }
    }
}
