using System.Globalization;

namespace SisRestaurant.Web.Services;

public static class Moneda
{
    public static string Formato(decimal valor) =>
        "S/ " + decimal.Round(valor, 2, MidpointRounding.AwayFromZero).ToString("F2", CultureInfo.InvariantCulture);
}
