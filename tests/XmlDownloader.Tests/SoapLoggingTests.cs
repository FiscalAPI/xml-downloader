using Fiscalapi.XmlDownloader.Common.Http;
using Microsoft.Extensions.Logging;

namespace Fiscalapi.XmlDownloader.Tests;

public class SoapLoggingTests
{
    private const string Envelope = "<s:Envelope";

    [Fact]
    public async Task Above_debug_logs_operation_status_and_duration_without_envelopes_tokens_or_certificates()
    {
        var sat = new FakeSat();
        var logs = new CapturedLogs(LogLevel.Information);
        var fiel = TestFiel.Create("AAA010101AAA");

        await RunFullCycleAsync(sat, logs, fiel);

        var log = string.Join(Environment.NewLine, logs.Entries);
        Assert.DoesNotContain(Envelope, log);
        Assert.DoesNotContain(sat.IssuedTokens.Single(), log);
        Assert.DoesNotContain(fiel.Base64Cer, log);
        Assert.DoesNotContain(sat.PackageBase64, log);
        Assert.Contains("SAT Autentica responded HTTP 200", log);
        Assert.Contains("SAT VerificaSolicitudDescarga result. CodEstatus: 5000", log);
        Assert.Contains("SAT Descargar responded HTTP 200", log);
        Assert.Contains("ElapsedMs=", log);
    }

    [Fact]
    public async Task Logs_the_envelopes_only_at_debug()
    {
        var sat = new FakeSat();
        var logs = new CapturedLogs(LogLevel.Debug);

        await RunFullCycleAsync(sat, logs, TestFiel.Create("AAA010101AAA"));

        var withEnvelope = logs.Entries.Where(entry => entry.Contains(Envelope)).ToList();
        Assert.Contains(withEnvelope, entry => entry.Contains("request envelope"));
        Assert.Contains(withEnvelope, entry => entry.Contains("response envelope"));
        Assert.All(withEnvelope, entry => Assert.StartsWith($"{LogLevel.Debug}:", entry));
    }

    private static async Task RunFullCycleAsync(FakeSat sat, CapturedLogs logs, TestFiel fiel)
    {
        var downloader = new DownloaderFactory(sat, logs).Create();

        await downloader.AuthenticateAsync(fiel.ToCredential(), ServiceEndpoints.Cfdi());
        await downloader.VerifyAsync("fake-request");
        var download = await downloader.DownloadAsync("fake-package-01");

        Assert.True(download.Succeeded);
    }
}
