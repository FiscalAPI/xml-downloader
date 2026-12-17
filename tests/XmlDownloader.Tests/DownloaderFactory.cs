using Fiscalapi.XmlDownloader.Auth;
using Fiscalapi.XmlDownloader.Download;
using Fiscalapi.XmlDownloader.FileStorage;
using Fiscalapi.XmlDownloader.Query;
using Fiscalapi.XmlDownloader.Verify;
using Microsoft.Extensions.Logging;

namespace Fiscalapi.XmlDownloader.Tests;

/// <summary>
/// Builds an <see cref="XmlDownloaderService"/> whose HTTP clients all talk to the fake SAT, as a new scope of the
/// host would: every call is an independent job with its own service instance.
/// </summary>
internal sealed class DownloaderFactory(FakeSat sat, CapturedLogs logs)
{
    private readonly ILoggerFactory _loggers = logs.CreateFactory();

    public XmlDownloaderService Create() => new(
        new AuthService(sat.CreateClient(), _loggers.CreateLogger<AuthService>()),
        new QueryService(sat.CreateClient(), _loggers.CreateLogger<QueryService>()),
        new VerifyService(sat.CreateClient(), _loggers.CreateLogger<VerifyService>()),
        new DownloadService(sat.CreateClient(), _loggers.CreateLogger<DownloadService>()),
        new FileStorageService(),
        _loggers.CreateLogger<XmlDownloaderService>());
}
