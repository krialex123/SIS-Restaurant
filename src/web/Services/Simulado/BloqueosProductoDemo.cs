using System.Globalization;
using System.Text.Json;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>
/// SIMULADO: bloqueos de productos por sede, como los registraría el personal autorizado desde el POS o cocina (revisión del
/// PR #32). <see cref="CatalogoServiceSimulado"/> los aplica a la carta (agotado u oculto) y <see cref="PedidoServiceSimulado"/>
/// rechaza pedidos con platos bloqueados, como haría el backend. Los pedidos ya aceptados NO se modifican.
/// <para>Segunda revisión del PR #32: el cierre del día operativo ya NO es un horario fijo dentro de la lógica de negocio; se
/// configura por sucursal mediante <see cref="ConfiguracionDiaOperativo"/> (desde <c>appsettings.json</c> o en <c>/demo</c>),
/// soportando establecimientos que cierran antes o después de medianoche. Los bloqueos manuales permanecen vigentes incluso
/// después del cierre del día operativo hasta que el personal los habilite.</para>
/// <para>La administración real (motivos, duración, horarios por sucursal, permisos e historial) es responsabilidad del backend y del POS.</para>
/// </summary>
public sealed class BloqueosProductoDemo(
    ISesionAlmacen almacen,
    TimeProvider? reloj = null,
    ConfiguracionDiaOperativo? diaOperativo = null) : INotificadorDisponibilidad
{
    public const string Clave = "sisweb.demo.bloqueos";
    public const string ClaveHorarios = "sisweb.demo.dia-operativo";

    public static readonly TimeSpan DuracionTemporalPorDefecto = TimeSpan.FromMinutes(30);

    private readonly TimeProvider _reloj = reloj ?? TimeProvider.System;
    private readonly ConfiguracionDiaOperativo _diaOperativo = diaOperativo ?? new ConfiguracionDiaOperativo();
    private List<Evento> _eventos = [];
    private bool _cargado;

    /// <summary>Zona horaria configurada para calcular el cierre operativo.</summary>
    public TimeSpan ZonaHoraria => _diaOperativo.ZonaHoraria;

    /// <summary>Aviso inmediato (simula un mensaje SignalR/SSE del backend) con la sede afectada.</summary>
    public event Action<Guid>? DisponibilidadCambiada;

    /// <summary>Próximo cierre del día operativo para una sucursal según su configuración.</summary>
    public async Task<DateTimeOffset> FinDelDiaOperativoAsync(Guid sucursalId, DateTimeOffset? ahoraUtc = null)
    {
        await CargarAsync();
        return _diaOperativo.ProximoCierreUtc(sucursalId, ahoraUtc ?? _reloj.GetUtcNow());
    }

    /// <summary>Hora local de cierre configurada para <paramref name="sucursalId"/>.</summary>
    public async Task<TimeSpan> HoraDeCierreAsync(Guid sucursalId)
    {
        await CargarAsync();
        return _diaOperativo.HoraDeCierre(sucursalId);
    }

    /// <summary>Configura la hora de cierre del día operativo para una sucursal en la simulación.</summary>
    public async Task ConfigurarCierreSucursalAsync(Guid sucursalId, TimeSpan horaCierre)
    {
        await CargarAsync();
        _diaOperativo.ConfigurarSucursal(sucursalId, horaCierre);
        var mapa = _diaOperativo.HorariosPorSucursal.ToDictionary(
            kv => kv.Key.ToString("D"),
            kv => TimeOnly.FromTimeSpan(kv.Value).ToString("HH:mm", CultureInfo.InvariantCulture));
        await almacen.IntentarGuardarAsync(ClaveHorarios, JsonSerializer.Serialize(mapa));
    }

    /// <summary>Cálculo puro de próximo cierre dado un horario y zona horaria.</summary>
    public static DateTimeOffset FinDelDiaOperativo(DateTimeOffset ahoraUtc, TimeSpan? horaCierreLocal = null, TimeSpan? zonaHoraria = null)
        => ConfiguracionDiaOperativo.CalcularProximoCierreUtc(
            ahoraUtc,
            horaCierreLocal ?? ConfiguracionDiaOperativo.CierrePorDefectoBase,
            zonaHoraria ?? ConfiguracionDiaOperativo.ZonaPorDefecto);

    public async Task<BloqueoProducto> BloquearAsync(Guid sucursalId, Guid productoId, ModalidadBloqueo modalidad,
        TimeSpan? duracion = null, string? motivoInterno = null)
    {
        await CargarAsync();
        var ahora = _reloj.GetUtcNow();
        DateTimeOffset? hasta = modalidad switch
        {
            ModalidadBloqueo.Temporal => ahora + (duracion is { } d && d > TimeSpan.Zero ? d : DuracionTemporalPorDefecto),
            ModalidadBloqueo.HastaFinDelDia => _diaOperativo.ProximoCierreUtc(sucursalId, ahora),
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
        if (ok && !string.IsNullOrWhiteSpace(json))
        {
            try
            {
                _eventos = JsonSerializer.Deserialize<List<Evento>>(json) ?? [];
            }
            catch (JsonException)
            {
                _eventos = [];
            }
        }

        var (okHorarios, jsonHorarios) = await almacen.IntentarLeerAsync(ClaveHorarios);
        if (okHorarios && !string.IsNullOrWhiteSpace(jsonHorarios))
        {
            try
            {
                var mapa = JsonSerializer.Deserialize<Dictionary<string, string>>(jsonHorarios) ?? [];
                foreach (var (claveSucursal, valorHora) in mapa)
                {
                    if (Guid.TryParse(claveSucursal, out var sucursalId)
                        && TimeOnly.TryParseExact(valorHora, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var horaSolo))
                    {
                        _diaOperativo.ConfigurarSucursal(sucursalId, horaSolo.ToTimeSpan());
                    }
                }
            }
            catch (JsonException)
            {
                // Horarios corruptos: se conservan los de configuración inicial.
            }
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
