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

using System.Collections.Concurrent;
using Fiscalapi.Credentials.Core;
using Fiscalapi.XmlDownloader.Auth.Models;
using Fiscalapi.XmlDownloader.Common.Enums;
using Fiscalapi.XmlDownloader.Common.Http;

namespace Fiscalapi.XmlDownloader.Auth;

/// <summary>
/// Process-wide cache of SAT tokens. A token is reused only by the same certificate (RFC and serial number)
/// against the same authentication endpoint, for the lifetime the SAT reported (Expires − Created) minus
/// <see cref="ExpirationMargin"/>, counted from when the response arrived.
/// Concurrent callers for the same key wait for a single authentication.
/// </summary>
internal sealed class SatTokenCache
{
    // Leaves room for the request that carries the token to reach the SAT before it expires, and for clock drift.
    internal static readonly TimeSpan ExpirationMargin = TimeSpan.FromSeconds(60);

    internal static SatTokenCache Shared { get; } = new();

    private readonly ConcurrentDictionary<Key, CachedToken> _tokens = new();
    private readonly ConcurrentDictionary<Key, Lazy<Task<Outcome>>> _flights = new();

    /// <summary>
    /// Returns a still-valid cached token for the credential and endpoint, or authenticates once and caches the result.
    /// Callers that arrive while an authentication for the same key is in flight get that same outcome, failures included.
    /// </summary>
    public async Task<(AuthResponse Response, bool Reused)> GetOrAuthenticateAsync(ICredential credential,
        ServiceEndpoints endpoints, Func<CancellationToken, Task<AuthResponse>> authenticate,
        CancellationToken cancellationToken)
    {
        var key = Key.For(credential, endpoints);

        if (TryGetFresh(key, out var cached))
            return (cached.ToResponse(), true);

        Lazy<Task<Outcome>>? candidate = null;
        candidate = new Lazy<Task<Outcome>>(() => FlyAsync(key, candidate!, authenticate));
        var flight = _flights.GetOrAdd(key, candidate);

        var outcome = await flight.Value.WaitAsync(cancellationToken);
        return (Copy(outcome.Response), outcome.FromCache);
    }

    /// <summary>
    /// Discards the cached token for the credential and endpoint if it is still <paramref name="tokenValue"/>,
    /// so a token renewed meanwhile by another caller survives.
    /// </summary>
    public void Invalidate(ICredential credential, ServiceEndpoints endpoints, string tokenValue)
    {
        var key = Key.For(credential, endpoints);

        if (_tokens.TryGetValue(key, out var cached) && cached.Value == tokenValue)
            _tokens.TryRemove(new KeyValuePair<Key, CachedToken>(key, cached));
    }

    private async Task<Outcome> FlyAsync(Key key, Lazy<Task<Outcome>> flight,
        Func<CancellationToken, Task<AuthResponse>> authenticate)
    {
        try
        {
            if (TryGetFresh(key, out var cached))
                return new Outcome(cached.ToResponse(), true);

            // Shared by every waiting caller, so no single caller's cancellation may abort it.
            var response = await authenticate(CancellationToken.None);

            if (CachedToken.TryCreate(response, DateTime.UtcNow, out var created))
                _tokens[key] = created;

            return new Outcome(response, false);
        }
        finally
        {
            _flights.TryRemove(new KeyValuePair<Key, Lazy<Task<Outcome>>>(key, flight));
        }
    }

    // A new instance per caller: AuthResponse and Token are mutable and must not be shared between callers.
    private static AuthResponse Copy(AuthResponse response) => new()
    {
        Succeeded = response.Succeeded,
        SatStatus = response.SatStatus,
        SatStatusCode = response.SatStatusCode,
        SatMessage = response.SatMessage,
        TokenValue = response.TokenValue,
        ValidFrom = response.ValidFrom,
        ValidTo = response.ValidTo,
        Tin = response.Tin,
        RawRequest = response.RawRequest,
        RawResponse = response.RawResponse
    };

    private bool TryGetFresh(Key key, out CachedToken token)
    {
        if (!_tokens.TryGetValue(key, out token!))
            return false;

        if (token.IsFresh)
            return true;

        _tokens.TryRemove(new KeyValuePair<Key, CachedToken>(key, token));
        return false;
    }

    private readonly record struct Key(string AuthUrl, string Rfc, string CertificateSerialNumber)
    {
        public static Key For(ICredential credential, ServiceEndpoints endpoints) =>
            new(endpoints.AuthUrl, credential.Certificate.Rfc, credential.Certificate.SerialNumber);
    }

    private sealed record Outcome(AuthResponse Response, bool FromCache);

    private sealed record CachedToken(string Value, DateTime ValidFrom, DateTime ValidTo, string Tin, DateTime FreshUntilUtc)
    {
        public bool IsFresh => DateTime.UtcNow < FreshUntilUtc;

        // The lifetime comes from the SAT's own clock (Expires − Created), anchored to the local receipt time, so local clock skew neither stretches nor cuts it.
        public static bool TryCreate(AuthResponse response, DateTime receivedAtUtc, out CachedToken token)
        {
            token = null!;

            if (!response.Succeeded || string.IsNullOrWhiteSpace(response.TokenValue) ||
                response.ValidFrom is not { } validFrom || validFrom == default ||
                response.ValidTo is not { } validTo || validTo == default ||
                string.IsNullOrWhiteSpace(response.Tin))
                return false;

            var lifetime = validTo.ToUniversalTime() - validFrom.ToUniversalTime();
            if (lifetime <= TimeSpan.Zero)
                return false;

            token = new CachedToken(response.TokenValue, validFrom, validTo, response.Tin,
                receivedAtUtc + lifetime - ExpirationMargin);
            return token.IsFresh;
        }

        public AuthResponse ToResponse() => new()
        {
            Succeeded = true,
            SatStatus = SatStatus.RequestSucceeded,
            SatStatusCode = SatStatus.RequestSucceeded.ToEnumCode(),
            SatMessage = "",
            TokenValue = Value,
            ValidFrom = ValidFrom,
            ValidTo = ValidTo,
            Tin = Tin
        };
    }
}
