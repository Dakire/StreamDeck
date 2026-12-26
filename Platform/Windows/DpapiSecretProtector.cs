using System;
using System.Security.Cryptography;
using System.Text;

namespace StreamDak.Platform.Windows;

/// <summary>Chiffrement DPAPI d'une valeur de <c>config.json</c> pour l'utilisateur Windows courant (ADR 0050), en base 64 « url » (aucun caractère échappé en JSON).</summary>
internal sealed class DpapiSecretProtector : ISecretProtector
{
    // Fait partie du chiffrement des valeurs déjà enregistrées : ne jamais la changer
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("StreamDak.config.v1");

    public string Protect(string value) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), Entropy, DataProtectionScope.CurrentUser)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public string Unprotect(string value)
    {
        var base64 = value.Replace('-', '+').Replace('_', '/');
        return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(base64.PadRight((base64.Length + 3) / 4 * 4, '=')), Entropy, DataProtectionScope.CurrentUser));
    }
}
