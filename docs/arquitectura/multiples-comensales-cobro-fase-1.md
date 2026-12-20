# Múltiples Comensales y Modalidades de Cobro — Fase 1 (Observación 4 · PR #33)

- **Rama:** `feature/fase-01-pos-ui`
- **Alcance:** Propuesta visual y reglas de comportamiento esperado (sin cambios en backend, MySQL, migraciones ni `RUTA_DB`).

## 1. Representación visual en el POS
- **Cabecera de mesa/atención:** identificador de mesa, salón, cantidad de pedidos activos, monto pagado, saldo pendiente y total acumulado.
- **Agrupación por atención:** contenedor de la mesa con subtarjetas/filas por pedido individual (`Comensal / Origen`, ítems, importe, checkbox y badge de estado).
- **Modalidades de cobro:** acciones diferenciadas para cobro individual, cobro agrupado de seleccionados y cobro completo del saldo pendiente.

## 2. Reglas de estado y prevención de duplicados
- **Pedidos pagados:** identificados visualmente como `Pagado` (con referencia de pago) y excluidos del saldo por cobrar.
- **Bloqueo de cobro duplicado:** deshabilitar cobro directo sobre pedidos ya pagados y validar el conjunto pendiente al iniciar el cobro agrupado o total.
- **Pagos parciales + nuevos pedidos:** un pago parcial liquida solo los pedidos seleccionados; los pedidos posteriores se anexan a la misma atención como `Pendiente de cobro`.

## 3. Trazabilidad de referencia (Observaciones 2 y 3)
- Estados de mesa y grilla: `docs/arquitectura/estados-salones-mesas-fase-1.md` (`fa48bc8`, `147ba03`).
- Bocetos y bandeja de caja: `docs/arquitectura/bocetos-catalogo-caja-fase-1.md` (`373c425`).

## 4. Mock visual de referencia - Mesa 5 (4 comensales)
+----------------------------------------------------------------------+
| MESA 05 - Salon Principal - Atencion #AT-501   [4 pedidos - Activa] |
| Total: S/ 124.00   Pagado: S/ 32.00   Saldo pendiente: S/ 92.00      |
+----------------------------------------------------------------------+
| [x] #PED-101 - QR Comensal 1  | 2x Cafe, 1x Tostada | S/ 32.00 | PAGADO |
| [ ] #PED-102 - QR Comensal 2  | 1x Menu, 1x Jugo    | S/ 34.00 | PEND.  |
| [ ] #PED-103 - QR Comensal 3  | 1x Sandwich, 1x Te  | S/ 26.00 | PEND.  |
| [ ] #PED-104 - QR Comensal 4  | 1x Postre, 1x Cafe  | S/ 32.00 | PEND.  |
+----------------------------------------------------------------------+
| [Cobrar seleccion (S/ 0.00)]  [Cobrar mesa completa (S/ 92.00)]      |
