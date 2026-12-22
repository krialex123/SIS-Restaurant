# Validaciones y Evidencias — Fase 1

- **Rama / PR:** `feature/fase-01-pos-ui` / PR #33 (al día con `main`).
- **Relación con issues:** Relacionado con `[MOD-01] Adaptación del POS de Cafetería a Restaurante #8` y `[MOD-03] Gestión de salones y mesas #10` — avance de fase 1.

## 1. Ajustes aplicados tras la revisión consolidada de `29d03c6`
1. **Ajustes visuales:**
   - Rojo reservado para errores, bloqueos y acciones destructivas: `BorderLoginError`, `BorderValidationError`, quitar producto (`RemoveItem_Click`), desactivar producto (`BtnDeleteCatalogProduct_Click`) y botón de anulación (`AnulacionesWindow`). Eliminados los rojos no destructivos en categorías (`Todos`), etiqueta `EN LOCAL` / `PARA LLEVAR`, bloqueo de mayúsculas y filtros de reportes.
   - Coincidencia exacta entre leyenda y tarjetas en `MesasWindow`: `Ocupada` usa `#1E293B` (azul oscuro) en ambos lugares.
   - Botón principal diferenciado en reposo (`#0F766E`), hover (`#115E59`) y deshabilitado (`#CBD5E1` / `#64748B`) en `EstilosVentanas.xaml` y `MainWindow.xaml`.
   - Eliminados textos técnicos visibles para el cajero (`SQLite`, `QR listo`) y referencias heredadas a `Café de Mamá Oli` / fondo `#FFF7F7`; se mantiene visible `Simulación` en `MainWindow` y `MesasWindow`.
2. **Mesas y pedidos individuales:**
   - Panel lateral de `360 px` sin recortes en `MesasWindow` mostrando en `M-04` los 5 pedidos de los 4 comensales (incluidos los 2 de Ana), con comensal, código, importe, pagado y saldo, totales **S/ 202.00 / S/ 46.00 / S/ 156.00**, `P-101` pagado fuera de selección y `P-103` con saldo `S/ 14.00`.
   - Estados combinados (ocupación, QR, preparación y pago) visibles juntos en tarjetas y detalle.
   - Filtro `QR activo` alineado con las tarjetas (`EsQrActivo`), excluyendo `M-03` y `VIP-2` (`QR: Por confirmar`).
   - Corregido el mock de Mesa 5 en `docs/arquitectura/multiples-comensales-cobro-fase-1.md`.
3. **Accesos reproducibles a bocetos:**
   - Botones `Boceto Caja (Demo)` y `Boceto Catálogo (Demo)` en `MesasWindow` y argumentos CLI `--demo-mesas`, `--demo-boceto-caja`, `--demo-boceto-catalogo` en `App.xaml.cs` (sin requerir `RUTA_DB`).

## 2. Separación estricta de verificaciones

### A. Revisión de código/XAML y pruebas automatizadas en `Release` (ejecutado en Linux con `EnableWindowsTargeting=true`)
- **Compilación completa (`dotnet build POS-CAFETERIA-G.slnx -c Release -p:EnableWindowsTargeting=true --no-incremental`):** 0 errores, 0 advertencias.
- **Pruebas automatizadas (`dotnet test POS-CAFETERIA-G.slnx -c Release -p:EnableWindowsTargeting=true --no-build`):** ejecutadas sobre la solución completa (`PosCafeteria.Tests` incluyendo `RevisionPr33Fase1Tests`, `SisRestaurant.Api.Tests` y `SisRestaurant.Web.Tests`).

### B. Verificación en pantalla en Windows (1280×720, 1366×768 y 1920×1080) — **Pendiente en equipo Windows**
La ejecución gráfica de WPF (`net10.0-windows`) no puede renderizarse en el entorno Linux donde se aplicaron estas correcciones. Queda pendiente ejecutar en Windows (usando `--demo-mesas`, `--demo-boceto-caja` y `--demo-boceto-catalogo`) y adjuntar capturas en las tres resoluciones:

| Resolución | Estado en pantalla (Windows) | Qué comprobar y adjuntar |
| :--- | :--- | :--- |
| `1280×720` | **Pendiente (Windows)** | Textos largos (`Salón Panorámico de Eventos y Grupos`), detalle de `M-04` en panel de `360 px`, filtros y botones sin recorte. |
| `1366×768` | **Pendiente (Windows)** | Mismas comprobaciones más estados combinados y botón **Cerrar** / accesos a bocetos. |
| `1920×1080` | **Pendiente (Windows)** | Lectura general de grilla, tarjetas, leyenda coincidente y detalle de `M-04`. |

### C. Punto 4 — Pruebas operativas con base SQLite de demostración — **Pendiente externa (Alexander)**
- Queda pendiente recibir la base SQLite de demostración inicializada y sus instrucciones por parte de Alexander para comprobar en copia aislada: inicio de sesión, navegación, clientes, ventas, multiventa, apertura/cierre de caja y verificación en vivo de que los bocetos no alteran ventas, existencias ni caja.

### D. GitHub Actions (CI)
- Se registra por separado en el comentario del PR #33 una vez finalizados los checks del último commit subido a `feature/fase-01-pos-ui` (incluyendo `Compilacion completa Windows` y `Pruebas automatizadas Docker`).

## 3. Revisión final de Fase 1 (correcciones posteriores a `b447cb3`)
Ver `docs/arquitectura/revision-final-fase-1-pr33.md`. Las pruebas automatizadas (dominio, selección, filtros, consistencia e integración SQLite en bases temporales) se distinguen de las comprobaciones manuales en Windows (recorrido con la misma base del PR #42 y capturas en 1280×720, 1366×768 y 1920×1080) y de los comportamientos simulados (salones, mesas, selección y bocetos).
