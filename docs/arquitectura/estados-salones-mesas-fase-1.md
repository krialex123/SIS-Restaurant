# Clasificación Visual de Estados — Salones y Mesas (Fase 1)

- **Rama / PR:** `feature/fase-01-pos-ui` / PR #33.
- **Alcance:** prototipo y simulación en memoria (`MesasWindow.xaml.cs`); sin modificar contratos, API, esquema MySQL/SQLite ni lógica de negocio del backend.

## 1. Ejes separados (sin combinar en un solo campo)
Los estados se separan en cuatro ejes independientes para que una mesa pueda reflejar a la vez preparación activa y saldo pendiente:

1. **Ocupación:** `Disponible`, `Ocupada`, `Reservada`, `Fuera de servicio`.
2. **Estado QR:** `Inactivo`, `Activo`, `Por confirmar`.
3. **Preparación del pedido:** `Sin pedido`, `Pend. aceptación`, `En preparación`, `Listo`.
4. **Estado de pago:** `Sin consumo`, `Pend. cobro`, `Pago parcial`, `Pagado`.

## 2. Ejemplo simulado — Mesa con 4 comensales y cobro selectivo
Escenario de simulación en una misma mesa (4 comensales; **Comensal 1** con 2 pedidos; pedidos pagados excluidos de la selección de cobro):

| Comensal | Pedido | Total | Pagado | Saldo | Incluido en cobro |
| :--- | :--- | ---: | ---: | ---: | :--- |
| Comensal 1 (Ana) | P-101 · Entrada + Bebida | S/ 32.00 | S/ 32.00 | S/ 0.00 | No (excluido · pagado) |
| Comensal 1 (Ana) | P-104 · Fondo principal | S/ 48.00 | S/ 0.00 | S/ 48.00 | Sí |
| Comensal 2 (Luis) | P-102 · Plato + Refresco | S/ 40.00 | S/ 0.00 | S/ 40.00 | Sí |
| Comensal 3 (Carla) | P-103 · Menú ejecutivo | S/ 28.00 | S/ 14.00 | S/ 14.00 | Sí (saldo) |
| Comensal 4 (Diego) | P-105 · Plato a la carta | S/ 54.00 | S/ 0.00 | S/ 54.00 | Sí |

- **Totales del ejemplo:** Total `S/ 202.00` · Pagado `S/ 46.00` · Saldo cobrable `S/ 156.00` · Excluidos (pagados): `1`.
- **Aclaración Mesa 5 (`[x]` con `S/ 0.00`):** en el borrador previo no debía figurar marcado para cobro un pedido con saldo `S/ 0.00`. La regla en Fase 1 es excluir de la selección (`SeleccionableParaCobro = false`) cualquier pedido liquidado o con saldo cero.

## 3. Filtros y escala en `MesasWindow`
- Filtro combinado por **salón** (`PanelFiltrosSalon` dentro de `ScrollViewer` horizontal) y **estado** (`CmbFiltroEstado` en `DockPanel` superior).
- Botón **Cerrar** acotado a la derecha (`MinWidth="104"`, `Width="Auto"`).
- `ScrollViewer` vertical en `ListaMesas` (`WrapPanel` con tarjetas `240×172` mín.).
- `TextTrimming="CharacterEllipsis"` y `ToolTip` para nombres de salón extensos y numeraciones mixtas.