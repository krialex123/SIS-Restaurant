using SisRestaurant.Api.Mesas;
using Xunit;

namespace SisRestaurant.Api.Tests;

public class TokenMesaTests
{
    [Fact]
    public void ReconoceSoloElTokenActivo()
    {
        var token = TokenMesa.Generar();
        var hash = TokenMesa.CalcularHash(token);
        Assert.Equal(32, hash.Length);
        Assert.True(TokenMesa.Coincide(token, hash, true, true));
        Assert.False(TokenMesa.Coincide(token, hash, false, true));
        Assert.False(TokenMesa.Coincide(token, hash, true, false));
        Assert.False(TokenMesa.Coincide(token, TokenMesa.CalcularHash(TokenMesa.Generar()), true, true));
        Assert.False(TokenMesa.Coincide(token, Array.Empty<byte>(), true, true));
    }

    [Fact]
    public void RechazaEntradasInvalidasSinExponerElValor()
    {
        var hash = TokenMesa.CalcularHash(TokenMesa.Generar());
        foreach (var valor in new string?[] { null, "", "mesa-5", new string('A', 64),
            new string('x', 64), new string('0', 65) })
        {
            Assert.False(TokenMesa.Coincide(valor, hash, true, true));
            Assert.Throws<ArgumentException>(() => TokenMesa.CalcularHash(valor!));
        }
    }
}
