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
        using var browser = new IdGamesBrowser(() => _app.MainWindow, _app.Localization, Path.Combine(root, "browser-test"));
        var uri = new Uri($"http://{listener.LocalEndpoint}/idgames/api/api.php?action=latestfiles");
        const string apiBody = """{"content":{"file":{"id":42}}}""";
        var server = ServeAsync();
        try
        {
            var json = await browser.GetJsonAsync(uri, interactive: true, cancellation.Token);
            check(json == apiBody, "Native WebView2 returns API JSON after a simulated verification page");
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
            var challenged = false;
            while (true)
            {
                using var client = await listener.AcceptTcpClientAsync(cancellation.Token);
                using var stream = client.GetStream();
                using var reader = new StreamReader(stream, leaveOpen: true);
                var request = await reader.ReadLineAsync(cancellation.Token);
                while (await reader.ReadLineAsync(cancellation.Token) is { Length: > 0 }) { }
                var api = request?.StartsWith("GET " + uri.PathAndQuery + " ", StringComparison.Ordinal) == true;
                var first = api && !challenged;
                challenged |= api;
                var body = first
                    ? """<html><head><meta http-equiv="refresh" content="1"></head><body>Verification fixture</body></html>""" + new string(' ', 512)
                    : api ? apiBody : "";
                var status = first ? "403 Forbidden" : api ? "200 OK" : "404 Not Found";
                var headers = first ? "Content-Type: text/html\r\ncf-mitigated: challenge\r\n" : "Content-Type: application/json\r\n";
                var response = $"HTTP/1.1 {status}\r\n{headers}Cache-Control: no-store\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(response), cancellation.Token);
            }
        }
    }
}
