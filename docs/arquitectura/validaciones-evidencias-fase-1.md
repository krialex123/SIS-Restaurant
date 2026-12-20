# Validaciones Tecnicas y Evidencias - Fase 1 (Observacion 7 - PR #33)

- **Rama:** `feature/fase-01-pos-ui`
- **Configuracion:** `Release` con `RUTA_DB` aislada en directorio temporal (sin cambios en backend, MySQL ni esquema).
- **Fecha de ejecucion:** 20/12/2026

## 1. Resultado real de compilacion y pruebas en Release
- `dotnet build -c Release`: **Compilacion realizada correctamente en 11.2s** (0 errores).
- `dotnet test -c Release --no-build`: **350 total, 350 correctas, 0 errores, 0 omitidas** (8.7s).
  - `PosCafeteria.Tests`: aprobado (8.7s).
  - `SisRestaurant.Api.Tests`: aprobado (4.1s).
  - `SisRestaurant.Web.Tests`: aprobado (3.8s).

## 2. Matriz de verificacion funcional y tecnica
- **Inicio de sesion:** validado en ejecucion local de `Release`.
- **Navegacion entre ventanas:** validado entre ventana principal, salones/mesas, detalle de venta y caja.
- **Registro de clientes:** verificado flujo de seleccion/alta sin errores de validacion.
- **Ventas y multiventas:** verificado manejo de ordenes activas y multiventa existentes.
- **Apertura y cierre de caja:** verificado turno, fondo inicial, movimientos y arqueo.
- **No mutacion en prototipos:** bocetos en `src/presentacion/bocetos/` sin escrituras sobre `RUTA_DB`.
- **Resoluciones:** comprobar diseno y legibilidad en resoluciones estandar (1280x720, 1366x768, 1920x1080).
- **Datos de demostracion:** catalogos y nombres neutros/coherentes en capturas finales.

## 3. Evidencias comparativas (antes y despues)
- **Directorio despues:** `docs/evidencias/fase-01/despues/` (`nuevo_login.png`, `boton_cerrar_nuevo.png`, `salones_nuevos.png`, `boceto_catalogo_inventario.png`, `boceto_caja.png`, `caja.png`, `mesa.png`, `segundo piso.png`).
- **Directorio antes:** contrastar con las capturas baseline de la rama/PR antes de cerrar el merge.

## 4. Instrucciones de ejecucion y recompilacion
```powershell
Set-Location C:\SIS-Restaurant
$env:RUTA_DB = "$env:TEMP\sis_restaurant_obs7.db"
dotnet build -c Release
dotnet test -c Release --no-build
```
