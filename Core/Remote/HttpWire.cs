using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace StreamDak.Remote;

/// <summary>Requête HTTP/1.1 reçue.</summary>
/// <param name="Method">Méthode.</param>
/// <param name="Path">Chemin, sans la chaîne de requête.</param>
/// <param name="Headers">En-têtes, sans distinction de casse.</param>
/// <param name="Body">Corps.</param>
sealed record HttpRequest(string Method, string Path, IReadOnlyDictionary<string, string> Headers, byte[] Body)
{
    public string? Header(string name) => Headers.GetValueOrDefault(name);

    /// <summary>Valeur d'un cookie, ou null.</summary>
    public string? Cookie(string name) => Header("Cookie")?.Split(';', StringSplitOptions.TrimEntries)
        .Where(c => c.StartsWith(name + "=", StringComparison.Ordinal)).Select(c => c[(name.Length + 1)..]).FirstOrDefault();
}

/// <summary>Requête refusée à la lecture : la connexion est fermée après la réponse, car la suite du flux n'est plus fiable.</summary>
sealed class BadRequestException : Exception
{
    public BadRequestException(string message) : base(message) { }
}

/// <summary>
/// Lecture et écriture HTTP/1.1, réduites à ce dont la page du téléphone a besoin. Tout ce qui sort de ce cadre est refusé : ni corps en morceaux
/// (<c>Transfer-Encoding</c>), ni en-tête répété, ni repli de ligne, ce qui écarte les ambiguïtés de découpage des requêtes.
/// </summary>
sealed class HttpWire
{
    /// <summary>Taille maximale de la ligne de requête et des en-têtes.</summary>
    public const int MaxHead = 8 * 1024;
    /// <summary>Taille maximale d'un corps : un code d'appairage ou une demande d'appui.</summary>
    public const int MaxBody = 1024;

    readonly Stream _stream;
    readonly byte[] _buffer = new byte[MaxHead + MaxBody];
    int _length;

    public HttpWire(Stream stream) { _stream = stream; }

    /// <summary>Requête suivante, ou null si le client a fermé la connexion entre deux requêtes.</summary>
    public async Task<HttpRequest?> ReadAsync(CancellationToken cancellation)
    {
        int end;
        while ((end = _buffer.AsSpan(0, _length).IndexOf("\r\n\r\n"u8)) < 0)
        {
            if (_length >= MaxHead) throw new BadRequestException("en-têtes trop longs");
            int read = await _stream.ReadAsync(_buffer.AsMemory(_length, MaxHead - _length), cancellation);
            if (read == 0) return _length == 0 ? null : throw new BadRequestException("requête interrompue");
            _length += read;
        }
        var lines = Encoding.Latin1.GetString(_buffer, 0, end).Split("\r\n");
        var start = lines[0].Split(' ');
        if (start.Length != 3 || start[2] != "HTTP/1.1" || !start[1].StartsWith('/')) throw new BadRequestException("ligne de requête");

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            int colon = line.IndexOf(':');
            if (colon <= 0 || line[..colon].Any(c => c <= ' ' || c > '~') || !headers.TryAdd(line[..colon], line[(colon + 1)..].Trim())) throw new BadRequestException("en-tête");
        }
        if (headers.ContainsKey("Transfer-Encoding")) throw new BadRequestException("corps en morceaux");

        int size = 0;
        if (headers.TryGetValue("Content-Length", out var declared) && (!int.TryParse(declared, NumberStyles.None, CultureInfo.InvariantCulture, out size) || size > MaxBody))
            throw new BadRequestException("taille du corps");
        int bodyStart = end + 4;
        while (_length < bodyStart + size)
        {
            int read = await _stream.ReadAsync(_buffer.AsMemory(_length, bodyStart + size - _length), cancellation);
            if (read == 0) throw new BadRequestException("corps interrompu");
            _length += read;
        }
        var body = _buffer.AsSpan(bodyStart, size).ToArray();
        _length -= bodyStart + size;
        Buffer.BlockCopy(_buffer, bodyStart + size, _buffer, 0, _length);   // début de la requête suivante, déjà reçu

        int query = start[1].IndexOf('?', StringComparison.Ordinal);
        return new HttpRequest(start[0], query < 0 ? start[1] : start[1][..query], headers, body);
    }

    /// <summary>Politique de la page : seulement ses propres fichiers, aucun script en ligne, jamais dans un cadre.</summary>
    const string Policy = "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; font-src 'self'; connect-src 'self'; manifest-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

    static byte[] Head(int status, string? type, long? length, string cache, string? cookie, bool close)
    {
        var reason = status switch { 200 => "OK", 204 => "No Content", 400 => "Bad Request", 401 => "Unauthorized", 403 => "Forbidden", 404 => "Not Found", 405 => "Method Not Allowed", 409 => "Conflict", 415 => "Unsupported Media Type", 421 => "Misdirected Request", _ => "Error" };
        var head = new StringBuilder().Append(CultureInfo.InvariantCulture, $"HTTP/1.1 {status} {reason}\r\n");
        if (type != null) head.Append(CultureInfo.InvariantCulture, $"Content-Type: {type}\r\n");
        if (length != null) head.Append(CultureInfo.InvariantCulture, $"Content-Length: {length}\r\n");
        if (cookie != null) head.Append(CultureInfo.InvariantCulture, $"Set-Cookie: {cookie}\r\n");
        head.Append(CultureInfo.InvariantCulture, $"Cache-Control: {cache}\r\nContent-Security-Policy: {Policy}\r\n")
            .Append("X-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nCross-Origin-Resource-Policy: same-origin\r\nCross-Origin-Opener-Policy: same-origin\r\n")
            .Append(close ? "Connection: close\r\n\r\n" : "Connection: keep-alive\r\n\r\n");
        return Encoding.ASCII.GetBytes(head.ToString());
    }

    /// <summary>Envoie une réponse complète.</summary>
    public async Task WriteAsync(int status, string? type, byte[] body, CancellationToken cancellation, string cache = "no-store", string? cookie = null, bool close = false)
    {
        await _stream.WriteAsync(Head(status, type, status == 204 ? null : body.Length, cache, cookie, close), cancellation);
        if (body.Length > 0) await _stream.WriteAsync(body, cancellation);
        await _stream.FlushAsync(cancellation);
    }

    /// <summary>Commence un flux d'événements (<c>text/event-stream</c>), sans longueur annoncée : il dure jusqu'à la fermeture.</summary>
    public async Task StartEventsAsync(string? cookie, CancellationToken cancellation)
    {
        await _stream.WriteAsync(Head(200, "text/event-stream", null, "no-store", cookie, close: true), cancellation);
        await _stream.FlushAsync(cancellation);
    }

    /// <summary>Envoie un événement, ou un simple signe de vie si <paramref name="data"/> est null (événement nommé : un commentaire serait invisible pour la page, qui surveille le silence).</summary>
    public async Task WriteEventAsync(string? data, CancellationToken cancellation)
    {
        await _stream.WriteAsync(Encoding.UTF8.GetBytes(data == null ? "event: vie\ndata:1\n\n" : $"data: {data}\n\n"), cancellation);
        await _stream.FlushAsync(cancellation);
    }
}
