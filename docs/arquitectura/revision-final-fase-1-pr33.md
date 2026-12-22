# Revisión final de Fase 1 — Correcciones del PR #33

- **Rama / PR:** `feature/fase-01-pos-ui` / PR #33 (sin crear otro PR, sin tocar `main`).
- **Punto de partida:** `b447cb3`.
- **Alcance:** simulación en memoria de salones, mesas y pedidos individuales, bocetos de demostración y pruebas. No se modifican `src/web`, `src/api`, contratos compartidos ni migraciones/esquema de persistencia.

## 1. Selección de pedidos individuales por comensal (`MesasWindow`)
- Se separan dos conceptos:
  - **Puede seleccionarse:** `PedidoComensalDemo.PuedeSeleccionarseParaCobro` (dominio) = solo si el pedido no está pagado completamente y su saldo pendiente es mayor que cero.
  - **Está seleccionado:** `PedidoIndividualViewModel.EstaSeleccionadoParaCobro` (presentación), enlazado con `Mode=TwoWay` y `INotifyPropertyChanged`.
- La casilla usa `IsEnabled="{Binding PuedeSeleccionarseParaCobro}"`. Además, `SeleccionCobroSimulada.EstablecerSeleccion` rechaza por código cualquier intento de marcar un pedido pagado (`P-101` en `M-04`).
- Los pedidos pendientes y parcialmente pagados se pueden marcar y desmarcar; el **importe seleccionado para cobrar** se recalcula automáticamente y suma **solo el saldo restante** (en `P-103`: importe S/ 28.00, pagado S/ 14.00 → suma S/ 14.00).
- El panel lateral muestra cuatro métricas separadas: **Consumo total**, **Pagado**, **Saldo pendiente** y **Seleccionado para cobrar**. Al desmarcar todos (o con el botón **Desmarcar todos**) el importe seleccionado es **S/ 0.00**.
- Ejemplo `M-04` (4 comensales, 5 pedidos): consumo S/ 202.00 · pagado S/ 46.00 · pendiente S/ 156.00 · seleccionado inicial S/ 156.00. Todo es simulado: no se ejecutan cobros.

## 2. Consistencia al cambiar de salón y aplicar filtros
- La regla se movió al dominio: `SalonesMesasSimulacion.ResolverSeleccionTrasFiltro(mesasFiltradas, codigoMesaSeleccionadaActual)`.
- Si la mesa seleccionada sigue en el resultado filtrado, se conserva.
- Si deja de pertenecer al filtro (cambio de salón o de estado), se limpia el detalle lateral y se muestra *"Ninguna mesa seleccionada. Elige una mesa del listado…"*; nunca se muestran pedidos de otra mesa u otro salón.
- Con 0 resultados se muestra un estado vacío en el área de tarjetas (*Sin resultados*) y en el panel lateral.
- Cubierto con pruebas de cambios consecutivos de salón y estado.

## 3. Consistencia de estados y datos simulados
- **`T-05`**: disponible, sin pedido y sin consumo → pago **Sin consumo** (antes figuraba *Pagado*).
- Los estados se modelan con enums independientes: `EstadoOcupacionMesa`, `EstadoQrMesa`, `EstadoPreparacionMesa`, `EstadoPagoMesa`.
- Nuevo validador en dominio: `ValidarConsistenciaMesa` y `ValidarConsistenciaSalones`. Detecta, entre otras:
  - `Disponible` con consumo, pagos, preparación o QR activo/por confirmar.
  - `Pagado` sin consumo o con saldo pendiente > 0.
  - `Sin consumo` con consumo o pagos.
  - `Pend. cobro` con pagos registrados o sin saldo.
  - `Pago parcial` sin importe pagado o sin saldo.
  - Preparación activa sin consumo (salvo `Pend. aceptación`, que puede ser una solicitud QR aún no aceptada, como `VIP-2`).
  - `Fuera de servicio` con consumo, preparación o QR.
  - Pedidos con importes inválidos o marcados pagados con saldo.
  - Diferencias entre el consumo de la tarjeta y la suma de pedidos individuales, comensales mayores que la capacidad y códigos duplicados.
- Resultado sobre las 12 mesas simuladas: **0 contradicciones**.

## 4. Coherencia entre `MesasWindow` y `CajaBocetoWindow`
- `CajaBocetoWindow` acepta una `CuentaCajaSimulada` (mesa, salón, comensales, pedidos, consumo total, pagado, saldo pendiente, pedidos seleccionados e importe seleccionado).
- **Boceto Caja (Demo)** desde `MesasWindow` entrega `DetalleMesaViewModel.CrearCuentaParaCaja()`: la misma cuenta de la mesa seleccionada con la selección vigente (por ejemplo `M-04` con S/ 156.00, o un subconjunto).
- Si no hay mesa seleccionada, o se abre con `--demo-boceto-caja`, usa la cuenta por defecto `M-04` e indica *"Vista simulada de demostración · cuenta por defecto M-04"*.
- El boceto no recibe servicios ni accede a SQLite; la prueba de origen y la prueba de integración verifican que no se modifican ventas, inventario ni movimientos.

## 5. Organización del código
| Responsabilidad | Ubicación |
| :--- | :--- |
| Enums y modelos de estados, pedidos y mesas; reglas de selección; cálculo de resumen e importe seleccionado; filtrado y resolución de selección; cuenta para caja; validador de consistencia; catálogo de datos de demostración | `src/dominio/SalonesMesasSimulacion.cs` (sin colores, formatos de moneda ni WPF) |
| Colores y badges (`PaletaEstadosMesa`), formato de moneda (`FormatoSimulacion`), etiquetas visuales y ViewModels (`MesaSimuladaViewModel`, `PedidoIndividualViewModel`, `DetalleMesaViewModel`) | `src/presentacion/Modelos/SalonesMesasPresentacion.cs` |
| Ventanas y eventos | `src/presentacion/MesasWindow.xaml(.cs)`, `src/presentacion/bocetos/CajaBocetoWindow.xaml(.cs)` |

- Los cálculos de importes de la simulación viven en un solo lugar (dominio) y no duplican servicios reales: los servicios SQLite (`CobroLocalSqliteServicio`, `AperturaCajaSqliteServicio`, etc.) operan sobre ventas reales y no se usan desde los bocetos.
- Botones y eventos: filtros de salón → `AplicarFiltro`; combo de estado → `AplicarFiltro`; **Seleccionar** → `DetalleMesaViewModel.Seleccionar`; **Desmarcar todos** → `DesmarcarTodos`; **Boceto Caja (Demo)** → cuenta simulada de la mesa seleccionada; **Simular Conciliación** del boceto → solo cambia el texto de estado.
- La simulación (en memoria) queda separada de las operaciones reales con SQLite.

## 6. Validaciones funcionales con SQLite (automatizadas)
`tests/PosCafeteria.Tests/ValidacionesSqliteRevisionFinalPr33Tests.cs` crea en cada prueba una base demo temporal con el generador del PR #42 y la elimina al terminar:
1. Registro y consulta de un cliente de demostración, también tras reabrir la base.
2. `Tallarín saltado` (stock 0) no puede venderse: el cobro se rechaza, no se crea venta y el stock sigue en 0.
3. Cierre real y reapertura de la misma base: se conservan la venta, los movimientos de caja, el inventario (chaufa 30 → 28) y el cierre de caja (esperado S/ 126.00, diferencia 0.00, caja cerrada, sin turno abierto).
4. La simulación de salones/mesas/bocetos no modifica ventas, clientes, movimientos de caja, movimientos de stock ni inventario.
5. Varias ventas activas (borradores guardados): al alternar y modificar una, no se mezclan productos, clientes ni importes, incluso tras reabrir la base.

Las comprobaciones manuales en Windows sobre la misma base del PR #42 siguen siendo responsabilidad de Pedro y se reportan aparte.

## 7. Layout y tamaño de demostración
- Filtros de salón sin recorte del texto (sin ancho máximo ni puntos suspensivos); el nombre del salón en las tarjetas pasa a ajuste de línea.
- Panel lateral de 360 px con `ScrollViewer` y cuatro métricas en cuadrícula 2×2.
- Nuevo argumento opcional: `--demo-mesas --tamano 1280x720` (también `1366x768` y `1920x1080`) fija el tamaño inicial de `MesasWindow`. Sin el argumento, el comportamiento no cambia. Valores menores que 960×600 o inválidos se ignoran.
  ```powershell
  dotnet run --project src\presentacion\PosCafeteria.Presentacion.csproj -c Release --no-build -- --demo-mesas --tamano 1280x720
  ```
- La verificación visual en las tres resoluciones requiere capturas en Windows.

## 8. Pruebas y separación de tipos de verificación
- `RevisionFinalPr33Fase1Tests`: selección y exclusión de pagados, parcial `P-103`, cero al desmarcar, reglas de filtro, consistencia de todas las mesas (incluye `T-05`), cuenta entregada al boceto de caja, ausencia de SQLite en bocetos y `--tamano`.
- `ValidacionesSqliteRevisionFinalPr33Tests`: integración SQLite del punto 6.
- **Automatizadas:** compilación y pruebas en Linux y GitHub Actions.
- **Manuales:** recorrido en Windows con la base SQLite del PR #42 y capturas por resolución.
- **Simuladas:** salones, mesas, selección de pedidos y bocetos; no representan cobros ni persistencia reales.
