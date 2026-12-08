using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace DoomLauncher.WinUI.Services;

internal sealed class IdGamesBrowser(Func<Window?> owner, UiLocalization localization, string? profileDirectory = null) : IDisposable
{
    private readonly SemaphoreSlim _navigation = new(1);
    private readonly CancellationTokenSource _closed = new();
    private Window? _window;
    private WebView2? _view;

    internal async Task<string?> GetJsonAsync(Uri uri, bool interactive, CancellationToken token)
    {
        var dispatcher = owner()?.DispatcherQueue;
        if (dispatcher is null)
            return null;

        using var request = CancellationTokenSource.CreateLinkedTokenSource(token, _closed.Token);
        await _navigation.WaitAsync(request.Token).ConfigureAwait(false);
        try
        {
            var result = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!dispatcher.TryEnqueue(async () =>
            {
                try
                {
                    result.TrySetResult(await NavigateAsync(uri, interactive, request.Token));
                }
                catch (Exception exception)
                {
                    result.TrySetException(exception);
                }
            }))
                return null;
            return await result.Task.WaitAsync(_closed.Token).ConfigureAwait(false);
        }
        finally
        {
            _navigation.Release();
        }
    }

    private async Task<string?> NavigateAsync(Uri uri, bool interactive, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_view is null && !interactive)
            return null;

        using var initialization = CancellationTokenSource.CreateLinkedTokenSource(token);
        initialization.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            if (_view is null)
                await InitializeAsync(initialization.Token);
        }
        catch (Exception exception) when (exception is COMException
            or InvalidOperationException or IOException or UnauthorizedAccessException
            || exception is OperationCanceledException && !token.IsCancellationRequested)
        {
            System.Diagnostics.Debug.WriteLine(exception);
            throw new HttpRequestException(localization.Get("IdGamesBrowserUnavailable"));
        }

        token.ThrowIfCancellationRequested();
        var window = _window!;
        var browser = _view!.CoreWebView2;
        var result = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var challenged = false;
        var cancelled = false;
        ulong? navigationId = null;

        void OnClose(object sender, WindowEventArgs args)
        {
            args.Handled = !_closed.IsCancellationRequested;
            cancelled = true;
            result.TrySetResult(null);
        }

        void OnNavigationStarting(CoreWebView2 sender, CoreWebView2NavigationStartingEventArgs args)
        {
            if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out var target) || target.Scheme != uri.Scheme
                || target.Authority != uri.Authority || target.UserInfo.Length != 0
                || (target.AbsolutePath != uri.AbsolutePath && !target.AbsolutePath.StartsWith("/cdn-cgi/", StringComparison.Ordinal)))
            {
                args.Cancel = true;
                result.TrySetResult(null);
            }
            else
                navigationId = args.NavigationId;
        }

        void OnNavigationCompleted(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
        {
            if (args.NavigationId == navigationId && !args.IsSuccess && args.HttpStatusCode == 0)
                result.TrySetResult(null);
        }

        async void OnResponse(CoreWebView2 sender, CoreWebView2WebResourceResponseReceivedEventArgs args)
        {
            if (timeout.IsCancellationRequested || result.Task.IsCompleted
                || !Uri.TryCreate(args.Request.Uri, UriKind.Absolute, out var received)
                || !uri.IsBaseOf(received) || received.AbsolutePath != uri.AbsolutePath
                || (received.Query != uri.Query && !received.Query.StartsWith(uri.Query + "&__cf_chl_", StringComparison.Ordinal)))
                return;

            try
            {
                var response = args.Response;
                if (response.Headers.Contains("cf-mitigated")
                    && response.Headers.GetHeader("cf-mitigated").Equals("challenge", StringComparison.OrdinalIgnoreCase))
                {
                    if (interactive && !challenged)
                    {
                        timeout.CancelAfter(TimeSpan.FromMinutes(3));
                        window.Activate();
                    }
                    if (!interactive)
                        result.TrySetResult(null);
                    challenged = true;
                    return;
                }

                if (response.StatusCode is >= 300 and < 400)
                    return;
                if (response.StatusCode != 200 || !response.Headers.Contains("Content-Type")
                    || !response.Headers.GetHeader("Content-Type").StartsWith("application/json", StringComparison.OrdinalIgnoreCase))
                {
                    result.TrySetResult(null);
                    return;
                }

                using var body = await response.GetContentAsync();
                if (body is null)
                {
                    result.TrySetResult(null);
                    return;
                }
                using var reader = new StreamReader(body.AsStreamForRead());
                result.TrySetResult(await reader.ReadToEndAsync(timeout.Token));
            }
            catch (Exception exception) when (exception is COMException or InvalidOperationException or IOException or OperationCanceledException)
            {
                result.TrySetResult(null);
            }
        }

        window.Closed += OnClose;
        browser.NavigationStarting += OnNavigationStarting;
        browser.NavigationCompleted += OnNavigationCompleted;
        browser.WebResourceResponseReceived += OnResponse;
        try
        {
            // Keep the request and its browser verification in the same WebView2 session.
            browser.Navigate(uri.AbsoluteUri);
            var json = await result.Task.WaitAsync(timeout.Token);
            if (json is null && (cancelled || challenged) && interactive)
                throw new HttpRequestException(localization.Get("IdGamesVerificationIncomplete"));
            return json;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            if (challenged && interactive)
                throw new HttpRequestException(localization.Get("IdGamesVerificationIncomplete"));
            return null;
        }
        finally
        {
            timeout.Cancel();
            window.Closed -= OnClose;
            browser.NavigationStarting -= OnNavigationStarting;
            browser.NavigationCompleted -= OnNavigationCompleted;
            browser.WebResourceResponseReceived -= OnResponse;
            if (!_closed.IsCancellationRequested)
            {
                browser.Stop();
                window.AppWindow.Hide();
                if (interactive && challenged)
                    owner()?.Activate();
            }
        }
    }

    private async Task InitializeAsync(CancellationToken token)
    {
        var profile = profileDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DoomLauncher667.WebView2", "idgames");
        var environment = await CoreWebView2Environment.CreateWithOptionsAsync(
            string.Empty, profile, new CoreWebView2EnvironmentOptions()).AsTask(token);

        var view = new WebView2();
        var window = new Window
        {
            Title = localization.Get("IdGamesVerificationTitle"),
            Content = view,
        };
        window.AppWindow.Resize(new SizeInt32(800, 560));
        try
        {
            await view.EnsureCoreWebView2Async(environment).AsTask(token);
            token.ThrowIfCancellationRequested();
            var browser = view.CoreWebView2;
            browser.Settings.AreHostObjectsAllowed = false;
            browser.Settings.IsWebMessageEnabled = false;
            browser.NewWindowRequested += (_, args) => args.Handled = true;
            browser.DownloadStarting += (_, args) => args.Cancel = true;
            _view = view;
            _window = window;
        }
        catch
        {
            view.Close();
            window.Close();
            throw;
        }
    }

    public void Dispose()
    {
        _closed.Cancel();
        _view?.Close();
        _window?.Close();
    }
}
