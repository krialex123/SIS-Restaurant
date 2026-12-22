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

## 9. Observaciones finales sobre `846d539` (diseño responsivo, `TxtSeleccion` y mesas sin desglose)

### 9.1 Diseño responsivo
- Lógica pura en `src/dominio/AjusteVentanaResponsiva.cs`: `Calcular(anchoDeseado, altoDeseado, anchoMinimoDeseado, altoMinimoDeseado, areaTrabajoIzquierda, areaTrabajoArriba, areaTrabajoAncho, areaTrabajoAlto)` devuelve `Ancho`, `Alto`, `AnchoMinimo`, `AltoMinimo`, `Izquierda`, `Arriba`. Garantiza que la ventana nunca supere el área de trabajo (ya descontada la barra de tareas y convertida por el escalado), que `mínimo <= tamaño <= área` y que quede centrada dentro del área visible. `CalcularAnchoPanelLateral` calcula el ancho proporcional del panel lateral.
- Helper WPF `src/presentacion/Utilidades/VentanaResponsivaHelper.cs`: `AplicarAjusteResponsivo(...)` usa `SystemParameters.WorkArea`, fija `ResizeMode = CanResize`, `WindowStartupLocation = Manual` y posición dentro del área; cualquier error de ajuste se ignora para no impedir abrir la ventana.
- Ventanas adaptadas (todos los `.xaml` de `src/presentacion` salvo `App.xaml` y `EstilosVentanas.xaml`, que son recursos):
  - `MainWindow` (incluye el inicio de sesión con teclado virtual y los diálogos de cliente/multiventa, cobro, agregar producto, gerencia, reportes y cobro pendiente): `ResizeMode="CanResize"` en lugar de `CanMinimize`, tamaño inicial ajustado al área de trabajo, mínimos 900×560 acotados al área. Barra superior con alto automático y `WrapPanel`. Catálogo en `WrapPanel` dentro de `ScrollViewer`. Columna de detalle de venta con mínimo 330 y proporción mayor en anchos menores a 1180 (`SizeChanged`). Carrito en fila `*`; totales y botones en filas `Auto` inferiores con `MinHeight` 40/48. El inicio de sesión queda dentro de un `ScrollViewer` vertical. Los diálogos usan `MaxWidth`/`MaxHeight` con margen en lugar de anchos fijos; el panel de gerencia tiene scroll.
  - `MesasWindow`: `CanResize`, ajuste al área, `--demo-mesas --tamano WxH` también acotado al monitor, panel lateral proporcional (300–420 px) según `SizeChanged`, filtros de salón en `WrapPanel`, scroll en tarjetas y detalle.
  - `CajaAperturaWindow` (caja), `InventoryWindow` (inventario), `AnulacionesWindow`, `UsuariosWindow`, `RespaldoWindow`: `CanResize` y ajuste al área.
  - `CajaBocetoWindow` y `CatalogoBocetoWindow`: `CanResize`, ajuste al área; el catálogo usa `WrapPanel` y el badge «Bloqueado» pasa de rojo (`#FEE2E2`/`#991B1B`) a gris pizarra (`#F1F5F9`/`#475569`). El rojo queda reservado a errores y acciones destructivas.
- No existen archivos `LoginWindow`, `CajaWindow`, `InventarioWindow` ni `ReportesWindow`: el login es una capa dentro de `MainWindow`, la caja es `CajaAperturaWindow`, el inventario es `InventoryWindow` y los reportes son diálogos de `MainWindow`.

### 9.2 Sincronización del resumen inferior (`TxtSeleccion`)
- `DetalleMesaViewModel` expone el evento `SeleccionCambiada`, que se dispara en cada cambio individual de selección, en «Desmarcar todos», al cambiar de mesa y al limpiar el detalle.
- `MesasWindow` se suscribe: `_detalle.SeleccionCambiada += (_, _) => ActualizarTextosSeleccion();`.
- Los datos del resumen inferior se generan en dominio con `CrearResumenBarraSeleccion` (testeable); el formato de texto se aplica en presentación (`FormatoSimulacion.TextoBarraSeleccion`).
- `M-04` (Consumo S/ 202.00 · Pagado S/ 46.00 · Pendiente S/ 156.00): todos los pendientes → S/ 156.00; solo `P-104` y `P-102` → S/ 88.00; todos desmarcados → S/ 0.00; `P-101` excluido; `P-103` suma S/ 14.00. Consumo, pagado y pendiente no cambian.

### 9.3 Mesas sin pedidos individuales — criterio único
- Si una mesa **no tiene pedidos individuales desglosados** y su **saldo pendiente es mayor que 0**, se opera como **cuenta completa de mesa**: se selecciona automáticamente el saldo pendiente completo (por ejemplo `M-02` → S/ 84.50, `M-03` → S/ 26.00). Se muestra el indicador «Cuenta completa de mesa sin desglose por comensal».
- Si la mesa **no tiene saldo pendiente** (`M-01`, `T-05`), el importe seleccionado es S/ 0.00 y se indica «Sin saldo pendiente».
- El cálculo único está en `SalonesMesasSimulacion.CalcularImporteSeleccionado`, usado por el resumen del panel lateral, por el resumen inferior y por `CuentaCajaSimulada`. Antes, el panel lateral y `TxtSeleccion` mostraban S/ 0.00 para `M-02` mientras el boceto de caja recibía S/ 84.50.

### 9.4 Pruebas
- `ObservacionesFinalesPr33Tests`: selección y resumen inferior de `M-04`, coherencia de mesas sin desglose, ajuste de ventana para 1280×680, 1366×728, 1920×1040, 1024×544 y 910×485, ancho del panel lateral y uso de `CanResize`/helper en todas las ventanas.
- Automatizadas: compilación y pruebas en Linux y GitHub Actions. Manuales (pendientes en Windows): capturas en 1280×720, 1366×768 y 1920×1080 con ventana maximizada y redimensionada, y escalado 100 %, 125 % y 150 %. Simuladas: salones, mesas, selección y bocetos.
