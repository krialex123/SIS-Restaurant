# SisRestaurant.Web — Prototipo de la aplicación web (Fase 1)

Blazor WebAssembly (net10.0) para que el cliente vea la carta desde su celular o PC, arme el carrito y "confirme" un pedido **de demostración**.
En esta fase **todo es simulado**: no se crea ningún pedido, venta ni pago real y no hace falta levantar la API.

## Requisitos
- .NET SDK 10 (el repo lo fija en `global.json`).
- VS Code con la extensión **C# Dev Kit** (opcional, solo comodidad).

## Comandos (terminal de VS Code, desde la raíz del repo)

```bash
# Compilar toda la solución (debe dar 0 advertencias)
dotnet build POS-CAFETERIA-G.slnx -c Release

# Ejecutar la web con recarga en caliente
dotnet watch --project src/web/SisRestaurant.Web.csproj --urls http://0.0.0.0:5080

# Pruebas de la web
dotnet test tests/SisRestaurant.Web.Tests/SisRestaurant.Web.Tests.csproj -c Release
```

Abrir en el navegador: <http://localhost:5080/mesa/demo-m05>

> En Windows, si `dotnet watch` no abre el navegador, copia la URL a Chrome o Edge.

## Rutas

| Ruta | Qué muestra |
|---|---|
| `/mesa/{token}` | Fija la mesa simulada (tokens demo: `demo-m01` … `demo-m05`) y va a la carta |
| `/carta` | Carta con filtro por categoría; productos no disponibles no se pueden agregar |
| `/producto/{id}` | Detalle, cantidad y observación para cocina (máx. 140 caracteres) |
| `/carrito` | Cantidades, quitar, subtotal en S/, medio de pago DEMO |
| `/confirmacion` | Resultado DEMO con código ficticio `DEMO-0001` |

En pantallas ≥ 1024 px el carrito aparece como panel lateral; en celular, como barra inferior.
El carrito y la mesa se conservan al recargar (`sessionStorage`).

## Reglas del carrito

- **Máximo 20 unidades por línea** (producto + observación). Una misma línea no puede superar `CarritoState.CantidadMaxima`.
- Si una acción dejaría una línea por encima de 20, **se rechaza completa**: el carrito no cambia (no se recorta a 20) y se muestra el aviso **«Máximo 20 unidades por producto»**, no el mensaje de éxito.
  - **Carta (botón +):** aviso rojo emergente; el carrito queda igual.
  - **Detalle del producto:** aviso dentro de la página (junto a la cantidad) y aviso emergente; la persona se queda en el detalle para bajar la cantidad.
  - **Carrito:** el botón **+** se deshabilita al llegar a 20 y la línea muestra «Máximo 20 unidades por producto».
- Resultados en código: `ResultadoAgregar.CantidadMaximaSuperada` (al agregar) y `ResultadoCambio.CantidadMaximaSuperada` (al cambiar la cantidad de una línea). Cantidad menor que 1 al agregar → `CantidadInvalida`; al cambiar la cantidad, menor que 1 quita la línea.
- Datos de `sessionStorage` alterados a mano con cantidades fuera de rango se normalizan al cargar (1 a 20); no es una acción de la persona usuaria.
- El texto del aviso está en `CarritoState.MensajeCantidadMaxima` para que todas las pantallas digan lo mismo.

## Configuración (`wwwroot/appsettings.json`)

| Clave | Valor | Efecto |
|---|---|---|
| `Modo` | `Simulado` (por defecto) | Lee `wwwroot/demo/carta-demo.json` |
| `Modo` | `Api` | Llama a `GET {ApiBaseUrl}/api/v1/public/carta` (la API debe permitir CORS desde la web) |
| `ApiBaseUrl` | `http://localhost:5205` | URL de la API |
| `LatenciaSimuladaMs` | `600` | Retardo artificial para ver el esqueleto de carga (poner `0` para quitarlo) |

## Color del POS
Los colores están en variables CSS (`wwwroot/css/tokens.css`). Para probar el rojo del POS sin tocar código, abre cualquier ruta con `?tema=pos` (por ejemplo `/mesa/demo-m05?tema=pos`).

## Probar desde el celular (misma red Wi-Fi)
1. Ejecuta con `--urls http://0.0.0.0:5080`.
2. Permite el puerto 5080 en el firewall de Windows (red privada).
3. En el celular abre `http://IP-DE-TU-PC:5080/mesa/demo-m05`.

## Pruebas

```bash
dotnet test tests/SisRestaurant.Web.Tests/SisRestaurant.Web.Tests.csproj -c Release
```

47 pruebas xUnit sobre carrito, catálogo, mesa y moneda; incluyen los casos de cantidad máxima (rechazo sin cambiar la cantidad al agregar y al cambiar cantidad, 20 exactos permitidos, normalización al restaurar).

## Estructura
```
Models/      DTOs del contrato real (CartaDto, ProductoDto…) y modelos de la UI
Services/    ICatalogoService (Simulado y Api), estado de mesa/carrito/filtro
Components/  Piezas reutilizables (tarjeta, panel de carrito, toast…)
Pages/       Una página por ruta
wwwroot/     index.html, css (tokens, animaciones, app), demo/carta-demo.json
```
