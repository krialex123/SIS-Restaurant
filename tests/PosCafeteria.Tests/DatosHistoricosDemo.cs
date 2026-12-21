using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio;
using PosCafeteria.Infraestructura.Persistencia;

// Solo datos ficticios para la base de demostracion.
internal static class DatosHistoricosDemo
{
    // Serie separada para no alterar los correlativos de ventas manuales.
    private const string Serie = "DEMO-001";
    private const int ClientesObjetivo = 500;
    private static readonly int[] VentasPorMes = { 1200, 1300, 1500 };
    private static int TotalObjetivo => VentasPorMes.Sum();
    private static readonly DateTime Inicio = new(2026, 9, 1, 5, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Fin = new(2026, 12, 1, 5, 0, 0, DateTimeKind.Utc);

    private sealed record Pedido(DateTime Fecha, int? ClienteId, MetodoPago Metodo,
        bool ParaLlevar, (int ProductoId, int Cantidad)[] Lineas);
    private sealed record Jornada(DateTime Dia, int UsuarioId, List<Pedido> Pedidos);


    // La API pública solo crea archivos nuevos. Nunca abre una ruta de base proporcionada por el usuario.
    public static Dictionary<string, string> Crear(string directorio)
    {
        Directory.CreateDirectory(directorio);
        string ruta = Path.Combine(Path.GetFullPath(directorio), "pos-demo.db");
        using (File.Open(ruta, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
        var claves = new Dictionary<string, string>();
        using (var db = ConexionSqlite.CrearContexto(ruta))
        {
            db.Database.Migrate();
            foreach (var nombre in new[] { "admin", "cajero1", "cajero2" })
            {
                string clave = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
                claves.Add(nombre, clave);
                db.Usuarios.Add(Usuario.Crear(nombre, clave,
                    nombre == "admin" ? RolUsuario.Administrador : RolUsuario.Cajero));
            }
            var platos = new Categoria("Platos");
            var bebidas = new Categoria("Bebidas");
            db.Categorias.AddRange(platos, bebidas);
            db.Negocios.Add(new Negocio { NombreNegocio = "SIS-Restaurant DEMO" });
            db.SaveChanges();
            db.Productos.AddRange(
                new Producto("Arroz chaufa de pollo", 18m, categoriaId: platos.Id),
                new Producto("Lomo saltado", 24m, categoriaId: platos.Id),
                new Producto("Aeropuerto", 22m, categoriaId: platos.Id),
                new Producto("Tallarín saltado", 20m, categoriaId: platos.Id),
                new Producto("Inca Kola", 5m, categoriaId: bebidas.Id),
                new Producto("Chicha morada", 6m, categoriaId: bebidas.Id));
            db.SaveChanges();
            Cargar(db);
        }
        return claves;
    }

    private static void Cargar(CafeteriaDbContext db)
    {
        using var tx = db.Database.BeginTransaction();
        var admin = db.Usuarios.Single(u => u.NombreUsuario == "admin" && u.Activo && u.Rol == RolUsuario.Administrador);
        int adminId = admin.Id;
        int[] cajeros = db.Usuarios.Where(u => u.Activo && u.Rol == RolUsuario.Cajero)
            .OrderBy(u => u.Id).Select(u => u.Id).ToArray();
        var productos = db.Productos.Where(p => p.Activo).OrderBy(p => p.Id).ToList();
        var stockFinalEsperado = productos.ToDictionary(p => p.Id,
            p => p.Nombre == "Tallarín saltado" ? 0 : 30);
        var clientes = PrepararClientes(db);
        var clienteNombres = clientes.ToDictionary(c => c.Id, c => c.Nombre);
        int[] clienteIds = clientes.Select(c => c.Id).ToArray();
        int[] productoIds = productos.Select(p => p.Id).ToArray();

        // Plan de 4000 ventas con crecimiento mensual y 50/35/15 de medios de pago.
        var azar = new Random(20261201);
        var jornadas = new List<Jornada>();
        int indice = 0;
        for (int mes = 9; mes <= 11; mes++)
        {
            int dias = DateTime.DaysInMonth(2026, mes);
            int objetivoMes = VentasPorMes[mes - 9];
            // Volumen variable por dia, con mayor afluencia los fines de semana.
            // Se distribuye exactamente el objetivo de cada mes.
            var pesos = Enumerable.Range(1, dias).Select(d =>
            {
                var fecha = new DateTime(2026, mes, d);
                double factor = fecha.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday
                    ? 1.25 : 1.0;
                return factor * (0.8 + azar.NextDouble() * 0.4);
            }).ToArray();
            double sumaPesos = pesos.Sum();
            var cuotas = pesos.Select(p => objetivoMes * p / sumaPesos).ToArray();
            var cantidades = cuotas.Select(q => (int)Math.Floor(q)).ToArray();
            int restantes = objetivoMes - cantidades.Sum();
            foreach (int k in Enumerable.Range(0, dias)
                .OrderByDescending(k => cuotas[k] - cantidades[k]).Take(restantes))
                cantidades[k]++;

            for (int d = 1; d <= dias; d++)
            {
                var dia = new DateTime(2026, mes, d, 5, 0, 0, DateTimeKind.Utc);
                int cantidad = cantidades[d - 1];
                // Horas locales variables entre las 08:15 y las 18:45.
                var minutos = Enumerable.Range(0, cantidad)
                    .Select(_ => azar.Next(15, 646)).OrderBy(m => m).ToArray();
                var pedidos = new List<Pedido>();
                for (int j = 0; j < cantidad; j++)
                {
                    int selector = (indice * 7) % 20;
                    var metodo = selector < 10 ? MetodoPago.Efectivo : selector < 17 ? MetodoPago.YapePlin : MetodoPago.Tarjeta;
                    int? clienteId = azar.Next(3) == 0 ? null : clienteIds[azar.Next(clienteIds.Length)];
                    var lineas = productoIds.OrderBy(_ => azar.Next()).Take(azar.Next(1, 4))
                        .Select(id => (ProductoId: id, Cantidad: azar.Next(1, 3))).ToArray();
                    pedidos.Add(new Pedido(dia.AddHours(8).AddMinutes(minutos[j]), clienteId,
                        metodo, azar.Next(2) == 0, lineas));
                    indice++;
                }
                jornadas.Add(new Jornada(dia, cajeros[jornadas.Count % cajeros.Length], pedidos));
            }
        }

        // Reposicion ficticia anterior al primer dia de ventas: el stock remanente queda disponible para probar ventas.
        var demanda = jornadas.SelectMany(j => j.Pedidos).SelectMany(p => p.Lineas)
            .GroupBy(l => l.ProductoId).ToDictionary(g => g.Key, g => g.Sum(l => l.Cantidad));
        foreach (var producto in productos)
        {
            int unidades = demanda.GetValueOrDefault(producto.Id) + stockFinalEsperado[producto.Id];
            if (unidades == 0) continue;
            producto.ReponerStock(unidades);
            var entrada = MovimientoStock.Crear(producto.Id, adminId, TipoMovimientoStock.EntradaProducto,
                unidades, "Reposicion historica ficticia DEMO", null);
            db.MovimientosStock.Add(entrada);
            Fechar(db, entrada, Inicio.AddHours(7), requerido: true);
        }
        db.SaveChanges();
        int numero = db.Comprobantes.Where(c => c.Serie == Serie).Max(c => (int?)c.Numero) ?? 0;
        db.ChangeTracker.Clear();

        int detalles = 0, efectivo = 0, digital = 0, tarjeta = 0;
        decimal totalVentas = 0m;
        foreach (var jornada in jornadas)
        {
            var caja = Caja.Abrir(jornada.UsuarioId, 100m);
            db.Cajas.Add(caja);
            db.Entry(caja).Property("FechaAperturaUtc").CurrentValue = jornada.Dia.AddHours(8);
            db.SaveChanges();
            var catalogo = db.Productos.Where(p => p.Activo).ToDictionary(p => p.Id);
            var ventas = new List<(Venta Venta, Pedido Pedido)>();
            foreach (var pedido in jornada.Pedidos)
            {
                var venta = new Venta(jornada.UsuarioId, pedido.ParaLlevar ? ModalidadVenta.ParaLlevar : ModalidadVenta.Local);
                if (pedido.ClienteId.HasValue) venta.AsignarCliente(pedido.ClienteId.Value);
                foreach (var linea in pedido.Lineas)
                {
                    var producto = catalogo[linea.ProductoId];
                    venta.AgregarProducto(producto, linea.Cantidad);
                    producto.DescontarStock(linea.Cantidad);
                    detalles++;
                }
                venta.Confirmar(Guid.NewGuid().ToString("D"), caja.Id);
                db.Ventas.Add(venta);
                db.Entry(venta).Property(v => v.Fecha).CurrentValue = pedido.Fecha;
                ventas.Add((venta, pedido));
            }
            db.SaveChanges();
            var movimientosCaja = new List<CajaMovimiento>();
            decimal ingresoEfectivo = 0m;
            foreach (var (venta, pedido) in ventas)
            {
                var pago = pedido.Metodo == MetodoPago.Efectivo
                    ? Pago.RegistrarEfectivo(venta.Id, caja.Id, jornada.UsuarioId, venta.Total, 0m, decimal.Ceiling(venta.Total / 10m) * 10m)
                    : Pago.RegistrarDigital(venta.Id, caja.Id, jornada.UsuarioId, pedido.Metodo, venta.Total, 0m, true);
                db.Pagos.Add(pago);
                Fechar(db, pago, pedido.Fecha, requerido: false);
                if (pedido.Metodo == MetodoPago.Efectivo)
                {
                    efectivo++;
                    ingresoEfectivo += pago.MontoTotal;
                    var movimiento = CajaMovimiento.Crear(caja.Id, jornada.UsuarioId, TipoMovimientoCaja.Ingreso,
                        OrigenMovimientoCaja.Venta, MetodoPago.Efectivo, pago.MontoTotal, "Cobro ficticio DEMO", venta.Id);
                    db.MovimientosCaja.Add(movimiento);
                    Fechar(db, movimiento, pedido.Fecha, requerido: true);
                    movimientosCaja.Add(movimiento);
                }
                else if (pedido.Metodo == MetodoPago.YapePlin) digital++;
                else tarjeta++;
                foreach (var linea in pedido.Lineas)
                {
                    var salida = MovimientoStock.Crear(linea.ProductoId, jornada.UsuarioId, TipoMovimientoStock.SalidaProducto,
                        linea.Cantidad, "Venta ficticia DEMO #" + venta.Id, venta.Id);
                    db.MovimientosStock.Add(salida);
                    Fechar(db, salida, pedido.Fecha, requerido: true);
                }
                string? nombre = pedido.ClienteId.HasValue ? clienteNombres[pedido.ClienteId.Value] : null;
                var comprobante = Comprobante.Emitir(venta, pago, Serie, checked(++numero), nombre);
                db.Comprobantes.Add(comprobante);
                Fechar(db, comprobante, pedido.Fecha, requerido: true);
                totalVentas += venta.Total;
            }
            db.SaveChanges();

            // Instantanea sintetica de un turno historico sin diferencia ni egresos.
            // No se usa para cerrar cajas reales ni sustituye pruebas del servicio de cierre.
            decimal esperado = caja.CalcularTotalesEfectivo(movimientosCaja).Esperado;
            if (esperado != 100m + ingresoEfectivo)
                throw new InvalidOperationException("El arqueo calculado no coincide con los movimientos ficticios.");
            caja.Cerrar(esperado, movimientosCaja);
            db.Entry(caja).Property(c => c.FechaCierreUtc).CurrentValue = jornada.Dia.AddHours(19);
            db.SaveChanges();
            db.ChangeTracker.Clear();
        }

        var historicas = db.Ventas.AsNoTracking().Include(v => v.Detalles)
            .Where(v => v.Fecha >= Inicio && v.Fecha < Fin).ToList();
        var ids = historicas.Select(v => v.Id).ToHashSet();
        var pagos = db.Pagos.AsNoTracking().ToList().Where(p => ids.Contains(p.VentaId)).ToDictionary(p => p.VentaId);
        var comprobantes = db.Comprobantes.AsNoTracking().ToList().Where(c => ids.Contains(c.VentaId)).ToDictionary(c => c.VentaId);
        var stockFinal = db.Productos.AsNoTracking().Where(p => p.Activo).ToList();
        var salidas = db.MovimientosStock.AsNoTracking().ToList()
            .Where(m => m.VentaId.HasValue && ids.Contains(m.VentaId.Value))
            .ToLookup(m => m.VentaId!.Value);
        var ingresos = db.MovimientosCaja.AsNoTracking().ToList()
            .Where(m => m.VentaId.HasValue && ids.Contains(m.VentaId.Value))
            .ToLookup(m => m.VentaId!.Value);
        var cajas = db.Cajas.AsNoTracking().Where(c => EF.Property<DateTime>(c, "FechaAperturaUtc") >= Inicio &&
            EF.Property<DateTime>(c, "FechaAperturaUtc") < Fin).ToList();
        if (clienteIds.Length != ClientesObjetivo || historicas.Count != TotalObjetivo ||
            Enumerable.Range(9, 3).Any(m => historicas.Count(v => v.Fecha.AddHours(-5).Month == m) != VentasPorMes[m - 9]) ||
            pagos.Count != TotalObjetivo || comprobantes.Count != TotalObjetivo ||
            historicas.Any(v => v.Estado != EstadoVenta.Confirmada || !pagos.ContainsKey(v.Id) || !comprobantes.ContainsKey(v.Id) ||
                pagos[v.Id].MontoConsumo != v.Total || pagos[v.Id].MontoTotal != comprobantes[v.Id].Total) ||
            stockFinal.Any(p => p.Stock != stockFinalEsperado[p.Id]) || efectivo != TotalObjetivo * 50 / 100 || digital != TotalObjetivo * 35 / 100 || tarjeta != TotalObjetivo * 15 / 100)
            throw new InvalidOperationException("No coinciden los datos esperados. Se revertira la carga.");
        if (cajas.Count != 91 || cajas.Any(c => c.Estado != EstadoCaja.Cerrada))
            throw new InvalidOperationException("Los turnos historicos no quedaron cerrados.");
        foreach (var venta in historicas)
        {
            var movimientos = salidas[venta.Id].ToList();
            if (movimientos.Count != venta.Detalles.Count || movimientos.Any(m => m.Tipo != TipoMovimientoStock.SalidaProducto) ||
                venta.Detalles.Any(d => movimientos.Where(m => m.ProductoId == d.ProductoId).Sum(m => m.Cantidad) != d.Cantidad))
                throw new InvalidOperationException("Inconsistencia de inventario en venta " + venta.Id);
            var cajaMov = ingresos[venta.Id].ToList();
            var pago = pagos[venta.Id];
            if (pago.Metodo == MetodoPago.Efectivo ?
                cajaMov.Count != 1 || cajaMov[0].Monto != pago.MontoTotal || cajaMov[0].Tipo != TipoMovimientoCaja.Ingreso ||
                cajaMov[0].Origen != OrigenMovimientoCaja.Venta || cajaMov[0].MetodoPago != MetodoPago.Efectivo : cajaMov.Count != 0)
                throw new InvalidOperationException("Inconsistencia de caja en venta " + venta.Id);
        }
        tx.Commit();
        Console.WriteLine("HISTORIAL FICTICIO CARGADO");
        Console.WriteLine($"Clientes demo: {clienteIds.Length}; ventas: {historicas.Count}; detalles: {detalles}");
        Console.WriteLine($"Pagos: {pagos.Count}; comprobantes: {comprobantes.Count}; turnos: {jornadas.Count}");
        foreach (int mes in new[] { 9, 10, 11 })
        {
            int ventasMes = historicas.Count(v => v.Fecha.AddHours(-5).Month == mes);
            Console.WriteLine($"2026-{mes:D2}: {ventasMes} ventas");
        }
        Console.WriteLine($"Efectivo: {efectivo}; Yape/Plin: {digital}; tarjeta: {tarjeta}");
        Console.WriteLine($"Importe ficticio total: S/ {totalVentas:F2}");
    }

    private static List<Cliente> PrepararClientes(CafeteriaDbContext db)
    {
        string[] nombres = { "Carlos", "Maria", "Jose", "Ana", "Luis", "Rosa", "Miguel", "Lucia", "Juan", "Elena" };
        string[] apellidos =
        {
            "Quispe", "Alvarez", "Flores", "Vargas", "Huaman", "Garcia", "Mendoza", "Rojas", "Torres", "Castillo",
            "Condori", "Mamani", "Cruz", "Sanchez", "Lopez", "Ramos", "Chavez", "Diaz", "Perez", "Gomez",
            "Aguilar", "Salazar", "Medina", "Vega", "Morales", "Reyes", "Herrera", "Ortiz", "Paredes", "Silva",
            "Navarro", "Delgado", "Campos", "Soto", "Ruiz", "Leon", "Cabrera", "Romero", "Rios", "Mejia",
            "Arias", "Vera", "Caceres", "Espinoza", "Molina", "Acosta", "Palomino", "Valdez", "Guzman", "Suarez"
        };
        var clientes = new List<Cliente>();
        var existentes = db.Clientes.Where(c => c.TipoDocumento == TipoDocumentoCliente.Dni)
            .ToDictionary(c => c.NumeroDocumento);
        for (int i = 0; i < ClientesObjetivo; i++)
        {
            string dni = (i + 1).ToString("D8", CultureInfo.InvariantCulture);
            string nombre = $"{nombres[i % 10]} {apellidos[i / 10]} (Demo)";
            if (existentes.TryGetValue(dni, out var existente))
            {
                if (!string.Equals(existente.Nombre, nombre, StringComparison.Ordinal))
                    throw new InvalidOperationException("Un documento ficticio coincide con otro cliente. No se alteraran los datos.");
                clientes.Add(existente);
            }
            else
            {
                var cliente = new Cliente(nombre, TipoDocumentoCliente.Dni, dni, null);
                db.Clientes.Add(cliente);
                clientes.Add(cliente);
            }
        }
        db.SaveChanges();
        return clientes;
    }

    // En las entidades de una sola fecha se ajusta el valor mapeado exclusivamente para la simulacion historica.
    private static void Fechar(CafeteriaDbContext db, object entidad, DateTime fecha, bool requerido)
    {
        var entrada = db.Entry(entidad);
        var fechas = entrada.Properties.Where(p => p.Metadata.ClrType == typeof(DateTime) ||
            p.Metadata.ClrType == typeof(DateTime?)).ToList();
        if (fechas.Count == 0 && !requerido) return;
        if (fechas.Count != 1)
            throw new InvalidOperationException("No se puede identificar una sola fecha en " + entidad.GetType().Name);
        fechas[0].CurrentValue = fecha;
    }
}
