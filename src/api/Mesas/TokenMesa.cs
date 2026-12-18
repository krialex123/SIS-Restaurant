using System.Security.Cryptography;

namespace SisRestaurant.Api.Mesas;

// El identificador permite consultar una mesa. No concede permiso para pedir.
public static class TokenMesa
{
    public static string Generar() =>
        Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    public static byte[] CalcularHash(string token)
    {
        if (!EsValido(token))
            throw new ArgumentException("Formato de token inválido.", nameof(token));
        return SHA256.HashData(Convert.FromHexString(token));
    }

    public static bool Coincide(string? token, ReadOnlySpan<byte> hash, bool qrActivo, bool mesaActiva)
    {
        if (!qrActivo || !mesaActiva || hash.Length != 32 || !EsValido(token))
            return false;
        return CryptographicOperations.FixedTimeEquals(CalcularHash(token!), hash);
    }

    internal static bool EsValido(string? token) =>
        token is { Length: 64 } && token.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}
