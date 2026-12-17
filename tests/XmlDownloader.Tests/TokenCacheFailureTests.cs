using Fiscalapi.XmlDownloader.Common.Http;

namespace Fiscalapi.XmlDownloader.Tests;

public class TokenCacheFailureTests
{
    private static readonly ServiceEndpoints Cfdi = ServiceEndpoints.Cfdi();

    [Fact]
    public async Task Concurrent_jobs_share_one_failed_authentication()
    {
        var sat = new FakeSat { AuthenticationDelay = TimeSpan.FromMilliseconds(300), AuthenticationFails = true };
        var downloaders = new DownloaderFactory(sat, new CapturedLogs());
        var fiel = TestFiel.Create("AAA010101AAA");

        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ =>
            Task.Run(() => downloaders.Create().AuthenticateAsync(fiel.ToCredential(), Cfdi))));

        Assert.Equal(1, sat.Authentications);
        Assert.All(responses, response =>
        {
            Assert.False(response.Succeeded);
            Assert.Null(response.Token);
        });
    }

    [Fact]
    public async Task A_failed_authentication_is_not_cached()
    {
        var sat = new FakeSat { AuthenticationFails = true };
        var downloaders = new DownloaderFactory(sat, new CapturedLogs());
        var fiel = TestFiel.Create("AAA010101AAA");

        var failed = await downloaders.Create().AuthenticateAsync(fiel.ToCredential(), Cfdi);
        sat.AuthenticationFails = false;
        var retried = await downloaders.Create().AuthenticateAsync(fiel.ToCredential(), Cfdi);

        Assert.False(failed.Succeeded);
        Assert.True(retried.Succeeded);
        Assert.Equal(2, sat.Authentications);
    }

    [Fact]
    public async Task A_caller_that_gives_up_does_not_cancel_the_shared_authentication()
    {
        var sat = new FakeSat { AuthenticationDelay = TimeSpan.FromMilliseconds(500) };
        var downloaders = new DownloaderFactory(sat, new CapturedLogs());
        var fiel = TestFiel.Create("AAA010101AAA");
        using var impatient = new CancellationTokenSource();

        var first = downloaders.Create().AuthenticateAsync(fiel.ToCredential(), Cfdi, impatient.Token);
        await Task.Delay(50);
        var second = downloaders.Create().AuthenticateAsync(fiel.ToCredential(), Cfdi);
        impatient.CancelAfter(50);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.True((await second).Succeeded);
        Assert.Equal(1, sat.Authentications);
    }

    [Fact]
    public async Task A_server_error_without_CodEstatus_discards_the_token()
    {
        var sat = new FakeSat { VerifyFailsWithServerError = true };
        var downloaders = new DownloaderFactory(sat, new CapturedLogs());
        var fiel = TestFiel.Create("AAA010101AAA");
        var downloader = downloaders.Create();

        var first = await downloader.AuthenticateAsync(fiel.ToCredential(), Cfdi);
        await downloader.VerifyAsync("fake-request");
        var renewed = await downloaders.Create().AuthenticateAsync(fiel.ToCredential(), Cfdi);

        Assert.Equal(2, sat.Authentications);
        Assert.NotEqual(first.TokenValue, renewed.TokenValue);
    }

    [Fact]
    public async Task An_unknown_CodEstatus_keeps_the_token()
    {
        var sat = new FakeSat { DownloadStatusCode = "9999" };
        var downloaders = new DownloaderFactory(sat, new CapturedLogs());
        var fiel = TestFiel.Create("AAA010101AAA");
        var downloader = downloaders.Create();

        var first = await downloader.AuthenticateAsync(fiel.ToCredential(), Cfdi);
        var download = await downloader.DownloadAsync("fake-package-01");
        var second = await downloaders.Create().AuthenticateAsync(fiel.ToCredential(), Cfdi);

        Assert.False(download.Succeeded);
        Assert.Equal("9999", download.SatStatusCode);
        Assert.Equal(1, sat.Authentications);
        Assert.Equal(first.TokenValue, second.TokenValue);
    }

    [Fact]
    public async Task A_late_rejection_of_an_old_token_keeps_the_renewed_one()
    {
        var sat = new FakeSat { VerifyStatusCode = "300" };
        var downloaders = new DownloaderFactory(sat, new CapturedLogs());
        var fiel = TestFiel.Create("AAA010101AAA");
        var early = downloaders.Create();
        var late = downloaders.Create();

        await early.AuthenticateAsync(fiel.ToCredential(), Cfdi);
        await late.AuthenticateAsync(fiel.ToCredential(), Cfdi);
        await early.VerifyAsync("fake-request");
        var renewed = await downloaders.Create().AuthenticateAsync(fiel.ToCredential(), Cfdi);
        await late.VerifyAsync("fake-request");
        var afterLateRejection = await downloaders.Create().AuthenticateAsync(fiel.ToCredential(), Cfdi);

        Assert.Equal(2, sat.Authentications);
        Assert.Equal(renewed.TokenValue, afterLateRejection.TokenValue);
    }

    [Fact]
    public async Task The_lifetime_comes_from_the_SAT_when_the_local_clock_runs_ahead()
    {
        var sat = new FakeSat { TokenLifetime = TimeSpan.FromMinutes(5), ClockSkew = TimeSpan.FromMinutes(-10) };
        var downloaders = new DownloaderFactory(sat, new CapturedLogs());
        var fiel = TestFiel.Create("AAA010101AAA");

        var first = await downloaders.Create().AuthenticateAsync(fiel.ToCredential(), Cfdi);
        var second = await downloaders.Create().AuthenticateAsync(fiel.ToCredential(), Cfdi);

        Assert.Equal(1, sat.Authentications);
        Assert.Equal(first.TokenValue, second.TokenValue);
    }

    [Fact]
    public async Task The_lifetime_comes_from_the_SAT_when_the_local_clock_runs_behind()
    {
        var sat = new FakeSat { TokenLifetime = TimeSpan.FromSeconds(30), ClockSkew = TimeSpan.FromMinutes(10) };
        var downloaders = new DownloaderFactory(sat, new CapturedLogs());
        var fiel = TestFiel.Create("AAA010101AAA");

        await downloaders.Create().AuthenticateAsync(fiel.ToCredential(), Cfdi);
        await downloaders.Create().AuthenticateAsync(fiel.ToCredential(), Cfdi);

        Assert.Equal(2, sat.Authentications);
    }
}
