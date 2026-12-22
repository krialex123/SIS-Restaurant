using System;
using System.Windows;
using PosCafeteria.Dominio;

namespace CafeDeMamaOliPOS.Utilidades;

/// <summary>
/// Ajuste reutilizable de ventanas WPF al área de trabajo del monitor
/// (SystemParameters.WorkArea ya descuenta la barra de tareas y refleja el escalado).
/// La lógica de cálculo vive en PosCafeteria.Dominio.AjusteVentanaResponsiva.
/// </summary>
public static class VentanaResponsivaHelper
{
    public static ResultadoAjusteVentana AplicarAjusteResponsivo(
        Window ventana,
        double anchoDeseado,
        double altoDeseado,
        double anchoMinimoDeseado,
        double altoMinimoDeseado,
        bool permitirMaximizar = true)
    {
        ArgumentNullException.ThrowIfNull(ventana);

        var area = SystemParameters.WorkArea;
        var r = AjusteVentanaResponsiva.Calcular(
            anchoDeseado, altoDeseado, anchoMinimoDeseado, altoMinimoDeseado,
            area.Left, area.Top, area.Width, area.Height);

        try
        {
            ventana.ResizeMode = permitirMaximizar ? ResizeMode.CanResize : ResizeMode.CanResize;
            ventana.WindowStartupLocation = WindowStartupLocation.Manual;

            // Orden seguro: primero se relajan los mínimos, luego tamaño y posición, y al final los mínimos calculados.
            ventana.MinWidth = 0;
            ventana.MinHeight = 0;
            if (ventana.MaxWidth < r.Ancho) ventana.MaxWidth = double.PositiveInfinity;
            if (ventana.MaxHeight < r.Alto) ventana.MaxHeight = double.PositiveInfinity;

            if (ventana.WindowState == WindowState.Normal)
            {
                ventana.Width = r.Ancho;
                ventana.Height = r.Alto;
                ventana.Left = r.Izquierda;
                ventana.Top = r.Arriba;
            }

            ventana.MinWidth = r.AnchoMinimo;
            ventana.MinHeight = r.AltoMinimo;
        }
        catch (Exception)
        {
            // El ajuste es solo visual: nunca debe impedir abrir la ventana.
        }

        return r;
    }

    /// <summary>Área visible aproximada de la ventana (considera el estado maximizado).</summary>
    public static (double Ancho, double Alto) TamanoVisible(Window ventana)
    {
        var ancho = ventana.WindowState == WindowState.Maximized || double.IsNaN(ventana.Width) ? ventana.ActualWidth : ventana.Width;
        var alto = ventana.WindowState == WindowState.Maximized || double.IsNaN(ventana.Height) ? ventana.ActualHeight : ventana.Height;
        if (ancho <= 0) ancho = ventana.ActualWidth;
        if (alto <= 0) alto = ventana.ActualHeight;
        return (ancho, alto);
    }
}
