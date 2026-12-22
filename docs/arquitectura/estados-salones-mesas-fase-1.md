# Clasificación Visual de Estados — Salones y Mesas (Fase 1)

- **Rama / PR:** `feature/fase-01-pos-ui` / PR #33.
- **Alcance:** prototipo y simulación en memoria (`SalonesMesasSimulacion.cs` y `MesasWindow.xaml(.cs)`); sin modificar contratos, API, esquema MySQL/SQLite ni lógica de negocio del backend.

## 1. Ejes separados y colores coincidentes (tarjetas = leyenda)
Los estados se muestran juntos en cada tarjeta y en el panel lateral de detalle (`360 px`, sin recortes), en cuatro ejes independientes:

1. **Ocupación (borde de tarjeta y leyenda idénticos):**
   - `Disponible`: `#15803D` (fondo `#DCFCE7`, texto `#166534`)
   - `Ocupada`: `#1E293B` (azul oscuro; fondo `#E2E8F0`, texto `#1E293B`; sin rojo)
   - `Reservada`: `#1D4ED8` (fondo `#DBEAFE`, texto `#1E40AF`)
   - `Fuera de servicio`: `#475569` (fondo `#F1F5F9`, texto `#475569`)
2. **Estado QR:** `Inactivo`, `Activo` (`#0F766E`), `Por confirmar` (`#92400E`).
   - El filtro **`QR activo`** solo devuelve mesas cuyo estado QR es efectivamente `Activo` (`EsQrActivo = true`), excluyendo las mesas con QR `Por confirmar` (`M-03` y `VIP-2`), que cuentan con su propio filtro **`QR por confirmar`**.
3. **Preparación del pedido:** `Sin pedido`, `Pend. aceptación` (`#7C3AED`), `En preparación` (`#0369A1`), `Listo` (`#0F766E`).
4. **Estado de pago:** `Sin consumo`, `Pend. cobro` (`#B45309`), `Pago parcial` (`#B45309`), `Pagado` (`#166534`).

## 2. Ejemplo simulado — Mesa `M-04` con 4 comensales y 5 pedidos
Al seleccionar `M-04` (y como vista inicial de demostración), el panel lateral de `360 px` muestra los 5 pedidos de los 4 comensales (incluidos los 2 de Ana) junto con los 4 estados combinados (`Ocupada`, `QR: Activo`, `En preparación`, `Pago parcial`) y la etiqueta visible **`Simulación`**:

| Comensal | Pedido | Importe | Pagado | Saldo | Incluido en selección |
| :--- | :--- | ---: | ---: | ---: | :--- |
| Comensal 1 (Ana) | P-101 · Entrada + Bebida | S/ 32.00 | S/ 32.00 | S/ 0.00 | No (pagado · excluido) |
| Comensal 1 (Ana) | P-104 · Fondo principal | S/ 48.00 | S/ 0.00 | S/ 48.00 | Sí |
| Comensal 2 (Luis) | P-102 · Plato + Refresco | S/ 40.00 | S/ 0.00 | S/ 40.00 | Sí |
| Comensal 3 (Carla) | P-103 · Menú ejecutivo | S/ 28.00 | S/ 14.00 | S/ 14.00 | Sí (saldo parcial) |
| Comensal 4 (Diego) | P-105 · Plato a la carta | S/ 54.00 | S/ 0.00 | S/ 54.00 | Sí |

- **Totales del ejemplo:** Consumo **S/ 202.00** · Pagado **S/ 46.00** · Pendiente **S/ 156.00** · Excluidos (pagados): `1`.

## 3. Filtros, accesos a bocetos y escala en `MesasWindow`
- Filtro combinado por **salón** (`PanelFiltrosSalon` en `ScrollViewer` horizontal) y **estado** (`CmbFiltroEstado`).
- Botones **`Boceto Caja (Demo)`** y **`Boceto Catálogo (Demo)`** junto al botón **`Cerrar`** (`MinWidth="104"`).
- Panel lateral derecho de `360 px` con `ScrollViewer`, `WrapPanel` y `TextWrapping="Wrap"` para evitar recortes de importes, estados y textos largos.

## 4. Revisión final de Fase 1
- `T-05` (Terraza, disponible, sin pedido, sin consumo) muestra pago **Sin consumo**.
- Colores y etiquetas visuales movidos a `src/presentacion/Modelos/SalonesMesasPresentacion.cs`; el dominio conserva solo reglas, enums y datos simulados.
- Detalle de correcciones: `docs/arquitectura/revision-final-fase-1-pr33.md`.
