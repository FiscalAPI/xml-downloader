using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Fiscalapi.XmlDownloader.Common.Http;

namespace Fiscalapi.XmlDownloader.Tests;

/// <summary>
/// In-memory stand-in for the SAT mass download web services: answers every request itself and never touches the
/// network. Records each envelope it receives and sends so tests can look for them in the logs.
/// </summary>
internal sealed class FakeSat
{
    private const string TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";

    private int _authentications;

    public TimeSpan TokenLifetime { get; init; } = TimeSpan.FromMinutes(5);

    public TimeSpan AuthenticationDelay { get; init; } = TimeSpan.Zero;

    public TimeSpan ClockSkew { get; init; } = TimeSpan.Zero;

    public bool AuthenticationFails { get; set; }

    public string VerifyStatusCode { get; set; } = "5000";

    public bool VerifyFailsWithServerError { get; set; }

    public string DownloadStatusCode { get; set; } = "5000";

    public string PackageBase64 { get; } = Convert.ToBase64String(Encoding.UTF8.GetBytes($"fake-package-{Guid.NewGuid():N}"));

    public int Authentications => Volatile.Read(ref _authentications);

    public ConcurrentBag<string> Envelopes { get; } = [];

    public ConcurrentBag<string> IssuedTokens { get; } = [];

    public HttpClient CreateClient() => new(new Handler(this));

    private async Task<HttpResponseMessage> AnswerAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var action = request.Headers.GetValues("SOAPAction").Single();
        Envelopes.Add(await request.Content!.ReadAsStringAsync(cancellationToken));

        var (status, body) = action switch
        {
            ServiceEndpoints.AuthAction => await AuthenticateAsync(cancellationToken),
            ServiceEndpoints.VerifyAction => Verify(),
            ServiceEndpoints.DownloadAction => (HttpStatusCode.OK, Download()),
            _ => throw new InvalidOperationException($"The fake SAT does not answer {action}.")
        };

        Envelopes.Add(body);
        return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "text/xml") };
    }

    private async Task<(HttpStatusCode, string)> AuthenticateAsync(CancellationToken cancellationToken)
    {
        var number = Interlocked.Increment(ref _authentications);
        await Task.Delay(AuthenticationDelay, cancellationToken);

        if (AuthenticationFails)
            return (HttpStatusCode.InternalServerError, string.Empty);

        var token = $"fake-sat-token-{number}-{Guid.NewGuid():N}";
        IssuedTokens.Add(token);

        var created = DateTime.UtcNow + ClockSkew;
        var expires = created + TokenLifetime;

        return (HttpStatusCode.OK, $"""
            <s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/" xmlns:u="http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd">
              <s:Header>
                <o:Security s:mustUnderstand="1" xmlns:o="http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd">
                  <u:Timestamp u:Id="_0">
                    <u:Created>{created.ToString(TimestampFormat)}</u:Created>
                    <u:Expires>{expires.ToString(TimestampFormat)}</u:Expires>
                  </u:Timestamp>
                </o:Security>
              </s:Header>
              <s:Body>
                <AutenticaResponse xmlns="http://DescargaMasivaTerceros.gob.mx">
                  <AutenticaResult>{token}</AutenticaResult>
                </AutenticaResponse>
              </s:Body>
            </s:Envelope>
            """);
    }

    private (HttpStatusCode, string) Verify() => VerifyFailsWithServerError
        ? (HttpStatusCode.InternalServerError, string.Empty)
        : (HttpStatusCode.OK, $"""
        <s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/">
          <s:Body xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
            <VerificaSolicitudDescargaResponse xmlns="http://DescargaMasivaTerceros.sat.gob.mx">
              <VerificaSolicitudDescargaResult CodEstatus="{VerifyStatusCode}" EstadoSolicitud="3" CodigoEstadoSolicitud="5000" NumeroCFDIs="1" Mensaje="Respuesta del SAT simulado">
                <IdsPaquetes>fake-package-01</IdsPaquetes>
              </VerificaSolicitudDescargaResult>
            </VerificaSolicitudDescargaResponse>
          </s:Body>
        </s:Envelope>
        """);

    private string Download() => $"""
        <s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/">
          <s:Header>
            <h:respuesta CodEstatus="{DownloadStatusCode}" Mensaje="Solicitud Aceptada" xmlns:h="http://DescargaMasivaTerceros.sat.gob.mx" xmlns="http://DescargaMasivaTerceros.sat.gob.mx" xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"/>
          </s:Header>
          <s:Body xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
            <RespuestaDescargaMasivaTercerosSalida xmlns="http://DescargaMasivaTerceros.sat.gob.mx">
              <Paquete>{PackageBase64}</Paquete>
            </RespuestaDescargaMasivaTercerosSalida>
          </s:Body>
        </s:Envelope>
        """;

    private sealed class Handler(FakeSat sat) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken) => sat.AnswerAsync(request, cancellationToken);
    }
}
