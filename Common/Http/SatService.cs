/*
 * ============================================================================
 * Mozilla Public License 2.0 (MPL-2.0)
 * Autor: FISCAL API S. DE R.L. DE C.V. - https://fiscalapi.com
 * ============================================================================
 *
 * Este código está sujeto a los términos de la Mozilla Public License v2.0.
 * Licencia completa: https://mozilla.org/MPL/2.0
 *
 * AVISO: Este software se proporciona "tal como está" sin garantías de ningún
 * tipo. Al usar, modificar o distribuir este código debe mantener esta
 * atribución y las referencias al autor.
 *
 * ============================================================================
 */

using System.Diagnostics;
using System.Net;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Fiscalapi.XmlDownloader.Common.Http;

/// <summary>
/// Abstract base HTTP client for sending soap requests.
/// </summary>
public abstract class SatService : IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly ILogger _logger;
    private bool _disposed;

    protected bool IsDebugEnabled { get; set; }

    /// <summary>
    /// Constructor for dependency injection scenarios
    /// </summary>
    protected SatService(HttpClient httpClient, ILogger logger)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _ownsHttpClient = false;
    }

    /// <summary>
    /// Constructor for direct instantiation scenarios
    /// </summary>
    protected SatService(ILogger logger)
    {
        _httpClient = new HttpClient();
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _ownsHttpClient = true;
    }

    /// <summary>
    /// Sends a soap XML request to the specified endpoint and action with the provided payload and optional auth token.
    /// </summary>
    /// <param name="url">Endpoint URL</param>
    /// <param name="action">SOAP action</param>
    /// <param name="payload">XML content to send</param>
    /// <param name="token">Authorization token</param>
    /// <param name="cancellationToken">CancellationToken</param>
    /// <returns>SatResponse from server; a network failure or timeout comes back as an unsuccessful response</returns>
    /// <exception cref="OperationCanceledException">The caller canceled <paramref name="cancellationToken"/>.</exception>
    protected async Task<SatResponse> SendRequestAsync(string url, string action, string payload,
        string? token = null, CancellationToken cancellationToken = default)
    {
        var content = new StringContent(payload, Encoding.UTF8, "text/xml");
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = content
        };

        request.Headers.Add("SOAPAction", action);

        if (!string.IsNullOrEmpty(token))
        {
            request.Headers.Add("Authorization", $@"WRAP access_token=""{token}""");
        }

        var startedAt = Stopwatch.GetTimestamp();

        try
        {
            _logger.LogDebug("SAT {Operation} request envelope: {RawRequest}", OperationName(action), payload);

            // Use ResponseHeadersRead to complete as soon as headers are received, allowing early error detection
            // This prevents waiting for the entire response body before detecting HTTP errors, which can help
            // reduce timeout issues when the SAT server is slow to generate/transmit large ZIP packages
            using var response =
                await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            var responseContent = await response.Content.ReadAsStringAsync(cancellationToken);

            LogResponse(response, responseContent.Length, url, action, Stopwatch.GetElapsedTime(startedAt));
            _logger.LogDebug("SAT {Operation} response envelope: {RawResponse}", OperationName(action), responseContent);

            return new SatResponse
            {
                IsSuccessStatusCode = response.IsSuccessStatusCode,
                HttpStatusCode = response.StatusCode,
                ReasonPhrase = response.ReasonPhrase,
                RawResponse = responseContent,
                RawRequest = payload
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The caller canceled: it is not a SAT failure, so it must not look like one.
            throw;
        }
        catch (Exception ex)
        {
            LogError(ex, url, action, Stopwatch.GetElapsedTime(startedAt));
            
            _logger.LogError(ex, "Error sending SOAP request to {Url} with action {Action}", url, action);

            return new SatResponse
            {
                IsSuccessStatusCode = false,
                HttpStatusCode = HttpStatusCode.InternalServerError,
                ReasonPhrase = ex.Message,
                RawRequest = payload
            };
        }
    }

    /// <summary>
    /// Logs the outcome of a SOAP call. Its envelopes carry the token, the certificate and taxpayer data, so they are
    /// only logged at Debug.
    /// </summary>
    private void LogResponse(HttpResponseMessage response, int responseLength, string url, string soapAction,
        TimeSpan elapsed)
    {
        var operation = OperationName(soapAction);
        var statusCode = (int)response.StatusCode;

        if (response.IsSuccessStatusCode)
        {
            _logger.LogInformation(
                "SAT {Operation} responded HTTP {StatusCode} in {ElapsedMs} ms. Endpoint: {Url}, ResponseLength: {ResponseLength}",
                operation, statusCode, (long)elapsed.TotalMilliseconds, url, responseLength);
        }
        else
        {
            _logger.LogError(
                "SAT {Operation} responded HTTP {StatusCode} {ReasonPhrase} in {ElapsedMs} ms. Endpoint: {Url}, ResponseLength: {ResponseLength}",
                operation, statusCode, response.ReasonPhrase, (long)elapsed.TotalMilliseconds, url, responseLength);
        }
    }

    private static string OperationName(string soapAction) => soapAction[(soapAction.LastIndexOf('/') + 1)..];

    private void LogError(Exception ex, string url, string soapAction, TimeSpan elapsed)
    {
        try
        {
            var serverDateTime = DateTime.Now;
            var serverTimeZone = TimeZoneInfo.Local;
            var timestamp = $"{serverDateTime:yyyy-MM-dd HH:mm:ss} {serverTimeZone.Id}";
            var innerExceptionMessage = ex.InnerException != null ? ex.InnerException.Message : null;
            
            _logger.LogError(ex, "SOAP Error - Endpoint: {Url}, SOAP Action: {SoapAction}, Timestamp: {Timestamp}, ElapsedMs: {ElapsedMs}, Exception Type: {ExceptionType}, Message: {Message}, Inner Exception: {InnerException}",
                url, soapAction, timestamp, (long)elapsed.TotalMilliseconds, ex.GetType().Name, ex.Message, innerExceptionMessage);
        }
        catch (Exception logEx)
        {
            _logger.LogError(logEx, "Error logging exception");
        }
    }

    /// <summary>
    /// Disposes the service, releasing resources.
    /// </summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Disposes the service, releasing resources.
    /// </summary>
    /// <param name="disposing"></param>
    protected virtual void Dispose(bool disposing)
    {
        if (!_disposed && disposing && _ownsHttpClient)
        {
            _httpClient?.Dispose();
        }

        _disposed = true;
    }
}