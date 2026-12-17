using System.Text.Json;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>
/// SIMULADO: bloqueos de productos por sede, como los registraría el personal autorizado desde el POS o cocina (revisión del
/// PR #32). <see cref="CatalogoServiceSimulado"/> los aplica a la carta (agotado u oculto) y <see cref="PedidoServiceSimulado"/>
/// rechaza pedidos con platos bloqueados, como haría el backend. Los pedidos ya aceptados NO se modifican.
/// <para>Se guarda como historial de eventos (bloqueo o habilitación). La versión de la carta sube con cada evento y cuando vence
/// un bloqueo temporal o de fin de día, para que el cliente detecte el cambio.</para>
/// <para>La administración real (motivos, duración, permisos e historial) es responsabilidad del backend y del POS.</para>
/// </summary>
public sealed class BloqueosProductoDemo(ISesionAlmacen almacen, TimeProvider? reloj = null) : INotificadorDisponibilidad
{
    public const string Clave = "sisweb.demo.bloqueos";

    /// <summary>Zona del restaurante (Lima, UTC-5, sin horario de verano).</summary>
    public static readonly TimeSpan ZonaRestaurante = TimeSpan.FromHours(-5);

    /// <summary>El día operativo termina a las 04:00 hora local (los turnos de noche cierran después de medianoche).</summary>
    public static readonly TimeSpan CierreDiaOperativo = TimeSpan.FromHours(4);

    public static readonly TimeSpan DuracionTemporalPorDefecto = TimeSpan.FromMinutes(30);

    private readonly TimeProvider _reloj = reloj ?? TimeProvider.System;
    private List<Evento> _eventos = [];
    private bool _cargado;

    /// <summary>Aviso inmediato (simula un mensaje SignalR/SSE del backend) con la sede afectada.</summary>
    public event Action<Guid>? DisponibilidadCambiada;

    /// <summary>Próximo cierre del día operativo a partir de <paramref name="ahoraUtc"/>.</summary>
    public static DateTimeOffset FinDelDiaOperativo(DateTimeOffset ahoraUtc)
    {
        var local = ahoraUtc.ToOffset(ZonaRestaurante);
        var cierre = new DateTimeOffset(local.Date, ZonaRestaurante) + CierreDiaOperativo;
        if (cierre <= local)
        {
            cierre = cierre.AddDays(1);
        }

        return cierre.ToUniversalTime();
    }

    public async Task<BloqueoProducto> BloquearAsync(Guid sucursalId, Guid productoId, ModalidadBloqueo modalidad,
        TimeSpan? duracion = null, string? motivoInterno = null)
    {
        await CargarAsync();
        var ahora = _reloj.GetUtcNow();
        DateTimeOffset? hasta = modalidad switch
        {
            ModalidadBloqueo.Temporal => ahora + (duracion is { } d && d > TimeSpan.Zero ? d : DuracionTemporalPorDefecto),
            ModalidadBloqueo.HastaFinDelDia => FinDelDiaOperativo(ahora),
            _ => null,
        };
        var evento = new Evento(sucursalId, productoId, true, modalidad, ahora, hasta, motivoInterno);
        _eventos.Add(evento);
        await GuardarAsync(sucursalId);
        return evento.ComoBloqueo();
    }

    /// <summary>Habilita el producto (termina cualquier bloqueo, incluido el ocultamiento).</summary>
    public async Task HabilitarAsync(Guid sucursalId, Guid productoId)
    {
        await CargarAsync();
        _eventos.Add(new Evento(sucursalId, productoId, false, null, _reloj.GetUtcNow(), null, null));
        await GuardarAsync(sucursalId);
    }

    /// <summary>Bloqueos vigentes de una sede (los vencidos ya no cuentan).</summary>
    public async Task<IReadOnlyList<BloqueoProducto>> VigentesAsync(Guid sucursalId)
    {
        await CargarAsync();
        var ahora = _reloj.GetUtcNow();
        return _eventos.Where(e => e.SucursalId == sucursalId)
            .GroupBy(e => e.ProductoId)
            .Select(g => g.Last())
            .Where(e => e.Bloquea && (e.HastaUtc is null || e.HastaUtc > ahora))
            .Select(e => e.ComoBloqueo())
            .ToList();
    }

    /// <summary>Aplica los bloqueos vigentes de la sede a la carta: agotado (Disponible = false) u oculto (Publicado = false).</summary>
    public async Task<CartaDto> AplicarAsync(Guid sucursalId, CartaDto carta)
    {
        await CargarAsync();
        var propios = _eventos.Where(e => e.SucursalId == sucursalId).ToList();
        if (propios.Count == 0)
        {
            return carta;
        }

        var ahora = _reloj.GetUtcNow();
        var vigentes = (await VigentesAsync(sucursalId)).ToDictionary(b => b.ProductoId);
        var productos = carta.Productos.Select(p => vigentes.TryGetValue(p.Id, out var b)
            ? b.Modalidad == ModalidadBloqueo.OcultoEnCarta ? p with { Publicado = false } : p with { Disponible = false }
            : p).ToList();

        // Cada evento y cada vencimiento sube la versión (ambas cuentas solo crecen con el tiempo).
        var vencidos = propios.Count(e => e.Bloquea && e.HastaUtc is { } hasta && hasta <= ahora);
        return carta with { Version = carta.Version + propios.Count + vencidos, Productos = productos };
    }

    private async Task CargarAsync()
    {
        if (_cargado)
        {
            return;
        }

        _cargado = true;
        var (ok, json) = await almacen.IntentarLeerAsync(Clave);
        if (!ok || string.IsNullOrWhiteSpace(json))
        {
            return;
        }

        try
        {
            _eventos = JsonSerializer.Deserialize<List<Evento>>(json) ?? [];
        }
        catch (JsonException)
        {
            _eventos = [];
        }
    }

    private async Task GuardarAsync(Guid sucursalId)
    {
        await almacen.IntentarGuardarAsync(Clave, JsonSerializer.Serialize(_eventos));
        DisponibilidadCambiada?.Invoke(sucursalId);
    }

    private sealed record Evento(
        Guid SucursalId,
        Guid ProductoId,
        bool Bloquea,
        ModalidadBloqueo? Modalidad,
        DateTimeOffset DesdeUtc,
        DateTimeOffset? HastaUtc,
        string? MotivoInterno)
    {
        public BloqueoProducto ComoBloqueo()
            => new(SucursalId, ProductoId, Modalidad ?? ModalidadBloqueo.HastaHabilitacionManual, DesdeUtc, HastaUtc, MotivoInterno);
    }
}
