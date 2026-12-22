using System;

namespace PosCafeteria.Dominio;

/// <summary>Resultado del ajuste de una ventana al área de trabajo del monitor (unidades independientes del dispositivo).</summary>
public sealed record ResultadoAjusteVentana(
    double Ancho,
    double Alto,
    double AnchoMinimo,
    double AltoMinimo,
    double Izquierda,
    double Arriba);

/// <summary>
/// Lógica pura (sin WPF) para que una ventana nunca supere el área de trabajo disponible
/// (pantalla menos barra de tareas, ya convertida por el escalado de Windows) y quede
/// centrada y completamente visible.
/// </summary>
public static class AjusteVentanaResponsiva
{
    public static ResultadoAjusteVentana Calcular(
        double anchoDeseado,
        double altoDeseado,
        double anchoMinimoDeseado,
        double altoMinimoDeseado,
        double areaTrabajoIzquierda,
        double areaTrabajoArriba,
        double areaTrabajoAncho,
        double areaTrabajoAlto)
    {
        var areaAncho = Positivo(areaTrabajoAncho) ? areaTrabajoAncho : 1;
        var areaAlto = Positivo(areaTrabajoAlto) ? areaTrabajoAlto : 1;
        var izquierdaArea = Finito(areaTrabajoIzquierda) ? areaTrabajoIzquierda : 0;
        var arribaArea = Finito(areaTrabajoArriba) ? areaTrabajoArriba : 0;

        // El tamaño nunca supera el área de trabajo; si no hay tamaño deseado válido se usa toda el área.
        var ancho = Positivo(anchoDeseado) && anchoDeseado < areaAncho ? anchoDeseado : areaAncho;
        var alto = Positivo(altoDeseado) && altoDeseado < areaAlto ? altoDeseado : areaAlto;

        // El mínimo nunca supera el tamaño inicial ni el área (así la ventana siempre puede encajar).
        var anchoMinimo = Math.Min(Positivo(anchoMinimoDeseado) ? anchoMinimoDeseado : 0, ancho);
        var altoMinimo = Math.Min(Positivo(altoMinimoDeseado) ? altoMinimoDeseado : 0, alto);

        var izquierda = izquierdaArea + (areaAncho - ancho) / 2.0;
        var arriba = arribaArea + (areaAlto - alto) / 2.0;

        return new ResultadoAjusteVentana(ancho, alto, anchoMinimo, altoMinimo, izquierda, arriba);
    }

    /// <summary>
    /// Ancho sugerido para un panel lateral según el ancho disponible de la ventana:
    /// proporcional, acotado entre un mínimo y un máximo, y nunca más de la mitad del ancho.
    /// </summary>
    public static double CalcularAnchoPanelLateral(
        double anchoDisponible,
        double proporcion = 0.30,
        double minimo = 300,
        double maximo = 420)
    {
        if (!Positivo(anchoDisponible)) return minimo;
        var sugerido = anchoDisponible * proporcion;
        sugerido = Math.Max(minimo, Math.Min(maximo, sugerido));
        return Math.Min(sugerido, anchoDisponible / 2.0);
    }

    private static bool Finito(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
    private static bool Positivo(double v) => Finito(v) && v > 0;
}
