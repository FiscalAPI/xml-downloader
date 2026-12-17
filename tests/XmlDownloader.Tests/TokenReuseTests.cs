using Fiscalapi.XmlDownloader.Common.Http;

namespace Fiscalapi.XmlDownloader.Tests;

public class TokenReuseTests
{
    private static readonly ServiceEndpoints Cfdi = ServiceEndpoints.Cfdi();

    [Fact]
    public async Task Reuses_the_token_of_the_same_RFC_while_it_is_valid()
    {
        var sat = new FakeSat();
        var downloaders = new DownloaderFactory(sat, new CapturedLogs());
        var fiel = TestFiel.Create("AAA010101AAA");

        var first = await downloaders.Create().AuthenticateAsync(fiel.ToCredential(), Cfdi);
        var second = await downloaders.Create().AuthenticateAsync(fiel.ToCredential(), Cfdi);

        Assert.Equal(1, sat.Authentications);
        Assert.True(second.Succeeded);
        Assert.Equal(first.TokenValue, second.TokenValue);
        Assert.Equal(first.ValidTo, second.ValidTo);
        Assert.Equal("AAA010101AAA", second.Tin);
        Assert.True(second.Token!.IsValid);
    }

    [Fact]
    public async Task Authenticates_again_once_the_token_is_within_the_expiration_margin()
    {
        var sat = new FakeSat { TokenLifetime = TimeSpan.FromSeconds(30) };
        var downloaders = new DownloaderFactory(sat, new CapturedLogs());
        var fiel = TestFiel.Create("AAA010101AAA");

        var first = await downloaders.Create().AuthenticateAsync(fiel.ToCredential(), Cfdi);
        var second = await downloaders.Create().AuthenticateAsync(fiel.ToCredential(), Cfdi);

        Assert.Equal(2, sat.Authentications);
        Assert.NotEqual(first.TokenValue, second.TokenValue);
    }

    [Fact]
    public async Task Never_hands_the_token_of_one_RFC_to_another()
    {
        var sat = new FakeSat();
        var downloaders = new DownloaderFactory(sat, new CapturedLogs());

        var first = await downloaders.Create().AuthenticateAsync(TestFiel.Create("AAA010101AAA").ToCredential(), Cfdi);
        var second = await downloaders.Create().AuthenticateAsync(TestFiel.Create("BBB010101BBB").ToCredential(), Cfdi);

        Assert.Equal(2, sat.Authentications);
        Assert.NotEqual(first.TokenValue, second.TokenValue);
        Assert.Equal("BBB010101BBB", second.Tin);
    }

    [Fact]
    public async Task Keeps_the_tokens_of_each_certificate_and_service_apart()
    {
        var sat = new FakeSat();
        var downloaders = new DownloaderFactory(sat, new CapturedLogs());
        var fiel = TestFiel.Create("AAA010101AAA");
        var renewedFiel = TestFiel.Create("AAA010101AAA");

        var cfdi = await downloaders.Create().AuthenticateAsync(fiel.ToCredential(), Cfdi);
        var retenciones = await downloaders.Create().AuthenticateAsync(fiel.ToCredential(), ServiceEndpoints.Retenciones());
        var renewed = await downloaders.Create().AuthenticateAsync(renewedFiel.ToCredential(), Cfdi);

        Assert.Equal(3, sat.Authentications);
        Assert.Equal(3, new[] { cfdi.TokenValue, retenciones.TokenValue, renewed.TokenValue }.Distinct().Count());
    }

    [Fact]
    public async Task Concurrent_jobs_of_one_RFC_share_a_single_authentication()
    {
        var sat = new FakeSat { AuthenticationDelay = TimeSpan.FromMilliseconds(300) };
        var downloaders = new DownloaderFactory(sat, new CapturedLogs());
        var fiel = TestFiel.Create("AAA010101AAA");

        var responses = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ =>
            Task.Run(() => downloaders.Create().AuthenticateAsync(fiel.ToCredential(), Cfdi))));

        Assert.Equal(1, sat.Authentications);
        Assert.All(responses, response =>
        {
            Assert.True(response.Succeeded);
            Assert.Equal(responses[0].TokenValue, response.TokenValue);
        });
    }

    [Fact]
    public async Task Discards_the_token_the_SAT_rejects()
    {
        var sat = new FakeSat { VerifyStatusCode = "300" };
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
    public async Task Keeps_the_token_the_SAT_accepts()
    {
        var sat = new FakeSat();
        var downloaders = new DownloaderFactory(sat, new CapturedLogs());
        var fiel = TestFiel.Create("AAA010101AAA");
        var downloader = downloaders.Create();

        var first = await downloader.AuthenticateAsync(fiel.ToCredential(), Cfdi);
        await downloader.VerifyAsync("fake-request");
        var second = await downloaders.Create().AuthenticateAsync(fiel.ToCredential(), Cfdi);

        Assert.Equal(1, sat.Authentications);
        Assert.Equal(first.TokenValue, second.TokenValue);
    }
}
