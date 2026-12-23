using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Playwright;

namespace TexasVisaChecker.Services;

public sealed class BrowserManager : IAsyncDisposable
{
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private IPlaywright? _playwright;
    private IBrowser? _headlessBrowser;
    private IBrowser? _headedBrowser;

    public async Task<IBrowserContext> CreateIsolatedContextAsync(
        string allowedOrigin,
        bool interactiveHeaded,
        string? configuredExecutablePath,
        CancellationToken ct)
    {
        var browser = await EnsureBrowserAsync(interactiveHeaded, configuredExecutablePath, ct);

        var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            AcceptDownloads = false,
            IgnoreHTTPSErrors = false,
            ViewportSize = new ViewportSize { Width = 1280, Height = 900 },
            Locale = "en-US",
            RecordVideoDir = null
        });

        var normalizedOrigin = allowedOrigin.Trim().TrimEnd('/');

        // Strict domain allowlist: abort any external request outside exact government origin
        await context.RouteAsync("**/*", async route =>
        {
            var reqUrl = route.Request.Url;
            if (!Uri.TryCreate(reqUrl, UriKind.Absolute, out var uri))
            {
                await route.AbortAsync();
                return;
            }

            var reqOrigin = $"{uri.Scheme}://{uri.Authority}";
            if (!string.Equals(reqOrigin, normalizedOrigin, StringComparison.OrdinalIgnoreCase))
            {
                await route.AbortAsync();
                return;
            }

            await route.ContinueAsync();
        });

        return context;
    }

    private async Task<IBrowser> EnsureBrowserAsync(
        bool interactiveHeaded,
        string? configuredExecutablePath,
        CancellationToken ct)
    {
        var cached = interactiveHeaded ? _headedBrowser : _headlessBrowser;
        if (cached is { IsConnected: true }) return cached;

        await _initLock.WaitAsync(ct);
        try
        {
            cached = interactiveHeaded ? _headedBrowser : _headlessBrowser;
            if (cached is { IsConnected: true }) return cached;

            _playwright ??= await Playwright.CreateAsync();

            var args = interactiveHeaded
                ? new[]
                  {
                      "--disable-dev-shm-usage",
                      "--window-size=1280,900"
                  }
                : new[]
                  {
                      "--no-sandbox",
                      "--disable-setuid-sandbox",
                      "--disable-dev-shm-usage",
                      "--disable-gpu"
                  };

            var launchOptions = new BrowserTypeLaunchOptions
            {
                Headless = !interactiveHeaded,
                Args = args
            };

            if (!string.IsNullOrWhiteSpace(configuredExecutablePath) && File.Exists(configuredExecutablePath))
            {
                launchOptions.ExecutablePath = configuredExecutablePath;
            }

            IBrowser launched;
            try
            {
                launched = await _playwright.Chromium.LaunchAsync(launchOptions);
            }
            catch (PlaywrightException) when (string.IsNullOrWhiteSpace(launchOptions.ExecutablePath))
            {
                var fallbackExe = FindLocalChromiumOrChromeExecutable();
                if (string.IsNullOrWhiteSpace(fallbackExe))
                {
                    throw;
                }

                launchOptions.ExecutablePath = fallbackExe;
                launched = await _playwright.Chromium.LaunchAsync(launchOptions);
            }

            if (interactiveHeaded)
            {
                _headedBrowser = launched;
            }
            else
            {
                _headlessBrowser = launched;
            }

            return launched;
        }
        finally
        {
            _initLock.Release();
        }
    }

    public static string? FindLocalChromiumOrChromeExecutable()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var linuxCandidates = new[]
            {
                "/usr/bin/google-chrome",
                "/usr/bin/chromium",
                "/usr/bin/chromium-browser"
            };
            return linuxCandidates.FirstOrDefault(File.Exists);
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var playwrightDir = Path.Combine(localAppData, "ms-playwright");
        if (Directory.Exists(playwrightDir))
        {
            var chromiumExe = Directory
                .GetDirectories(playwrightDir, "chromium-*")
                .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)
                .Select(d => Path.Combine(d, "chrome-win64", "chrome.exe"))
                .FirstOrDefault(File.Exists);

            if (!string.IsNullOrWhiteSpace(chromiumExe))
            {
                return chromiumExe;
            }
        }

        var windowsCandidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft", "Edge", "Application", "msedge.exe")
        };

        return windowsCandidates.FirstOrDefault(File.Exists);
    }

    public async ValueTask DisposeAsync()
    {
        if (_headlessBrowser != null)
        {
            await _headlessBrowser.CloseAsync();
            _headlessBrowser = null;
        }
        if (_headedBrowser != null)
        {
            await _headedBrowser.CloseAsync();
            _headedBrowser = null;
        }
        _playwright?.Dispose();
        _playwright = null;
        _initLock.Dispose();
    }
}
