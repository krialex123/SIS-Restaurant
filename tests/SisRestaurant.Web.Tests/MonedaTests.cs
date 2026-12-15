using SisRestaurant.Web.Models;
using SisRestaurant.Web.Services;
using Xunit;

namespace SisRestaurant.Web.Tests;

public class MonedaTests
{
    [Theory]
    [InlineData(0, "S/ 0.00")]
    [InlineData(16.5, "S/ 16.50")]
    [InlineData(1234.567, "S/ 1234.57")]
    public void Formato_UsaSolesConDosDecimalesSinDependerDeLaCultura(double valor, string esperado)
    {
        Assert.Equal(esperado, Moneda.Formato((decimal)valor));
    }

    [Fact]
    public void Ilustraciones_UsaEmojiPorNombreOGenerico()
    {
        Assert.Equal("🥩", Ilustraciones.Emoji(Soporte.Producto(nombre: "Lomo saltado")));
        Assert.Equal("🍽️", Ilustraciones.Emoji(Soporte.Producto(nombre: "Plato misterioso")));
    }

    [Fact]
    public void MediosPago_SoloAceptaCajaYOnline_YSiempreMarcaDemo()
    {
        Assert.True(MediosPago.EsValido(MediosPago.Caja));
        Assert.True(MediosPago.EsValido(MediosPago.Online));
        Assert.False(MediosPago.EsValido("efectivo"));
        Assert.Contains("DEMO", MediosPago.Etiqueta(MediosPago.Caja));
        Assert.Contains("DEMO", MediosPago.Etiqueta(MediosPago.Online));
    }
}
