# Validaciones y Evidencias — Fase 1

- **Rama / PR:** `feature/fase-01-pos-ui` / PR #33.
- **Commit probado tras sincronizar con `main`:** `03f0889`.
- **Configuración:** `Release` (`net10.0-windows` / `net10.0`) con `RUTA_DB` y `DB_PATH` aisladas en `$env:TEMP`.

## 1. Compilación y pruebas locales (`Release`)
- **Compilación (`PosCafeteria.Presentacion.csproj -c Release`):** correcta (4.1 s; `PosCafeteria.Dominio`, `PosCafeteria.Infraestructura` y `PosCafeteria.Presentacion`).
- **Pruebas automatizadas (`dotnet test --configuration Release --no-build`):** **350/350 correctas** (0 errores, 0 omitidas, 5.9 s) en `PosCafeteria.Tests`, `SisRestaurant.Api.Tests` y `SisRestaurant.Web.Tests`.
- **Base SQLite local:** se usan variables `RUTA_DB` y `DB_PATH` en `$env:TEMP` sin modificar la base operativa.

## 2. Resoluciones y lectura en UI (1280×720, 1366×768 y 1920×1080)
| Resolución | Estado de validación | Evidencia / Observaciones |
| :--- | :--- | :--- |
| `1280×720` | Verificada en diseño y código (`DockPanel` + `ScrollViewer`, tarjetas `240×172` mín.) | `docs/evidencias/fase-01/despues/caja_boceto_window.png` y `catalogo_boceto_window.png`; ejecución interactiva completa pendiente en local por falta de fixture `.sqlite` inicializado. |
| `1366×768` | Verificada en diseño y código (`CmbFiltroEstado` visible, `TxtSeleccion` con `(Simulación)`) | Mismas capturas de referencia; botón **Cerrar** (`MinWidth="104"`) sin recorte en maquetación. |
| `1920×1080` | Verificada en diseño y código (lectura de salones, numeraciones mixtas y `ToolTip`) | Mismas capturas de referencia; referencias previas `boceto_caja.png` y `boceto_catalogo_inventario.png` se conservan como heredadas. |

## 3. Pruebas manuales (flujos operativos)
- **Inicio de sesión, navegación, clientes, ventas, multiventa y apertura/cierre de caja:** **Pendiente / bloqueada en local** para ejecución interactiva completa del `.exe` porque el repositorio no incluye un archivo `.sqlite` inicializado (el arranque rechaza crear o migrar automáticamente).
- **Simulación de mesas (`MesasWindow`):** verificado por código y compilación en `Release` (4 ejes separados, ejemplo de 4 comensales con exclusión de pedidos pagados y conservación de `(Simulación)` tras seleccionar mesa).

## 4. GitHub Actions (CI)
- **Estado:** registrar el resultado del workflow correspondiente al commit `03f0889` en el cierre del PR #33 (no mezclar con el conteo local de 350 pruebas).

## 5. Textos técnicos, herencia y paleta
- **`POS Salón • QR listo`** (`src/presentacion/MainWindow.xaml`) y referencias heredadas de SQLite / `Café de Mamá Oli` se mantienen documentadas por compatibilidad en Fase 1 sin alterar contratos ni backend.
- **Propuesta de paleta:** queda pendiente de evaluación del equipo.