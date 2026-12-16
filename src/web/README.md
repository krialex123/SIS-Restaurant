# SisRestaurant.Web — Aplicación web (Fase 2 · Entrega 1: carta y QR)

Blazor WebAssembly (net10.0) para que el cliente entre por el QR de su mesa, vea la carta de **su sede** desde el celular o la PC y arme el carrito.
La confirmación sigue siendo **de demostración**: no se crea ningún pedido, venta ni pago real. El envío de pedidos, el seguimiento y cocina son de la entrega 2 en adelante.

> **Qué es real y qué es simulado (estado actual)**
>
> | Parte | Estado | Detalle |
> |---|---|---|
> | Carta (`GET /api/v1/public/carta`) | Real **o** simulada | `Modo = Api` usa la API de demostración existente; `Modo = Simulado` (por defecto) usa `wwwroot/demo`. |
> | Validación del QR (`POST /mesa/validar`) | **Simulada siempre** | El endpoint **no existe** en la API. Es una propuesta pendiente de acordar con Alexander. |
> | Carta por sede | Simulada | La API de demostración devuelve una sola carta y no recibe la sede. En simulación hay dos sedes (Centro y Norte). |
> | Pedidos (`POST /pedidos`, `GET /pedidos/{id}`) | No implementado | Propuestas pendientes. La confirmación es local (`DEMO-0001`). |
>
> La interfaz lo indica siempre: banner superior, etiqueta **DEMO** junto a la mesa y aviso en la pantalla de acceso.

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

Abrir en el navegador: <http://localhost:5080/mesa/demo-m05> (o <http://localhost:5080/> para elegir un QR de prueba).

> En Windows, si `dotnet watch` no abre el navegador, copia la URL a Chrome o Edge. En Linux, la presentación WPF compila con `-p:EnableWindowsTargeting=true`.

## Rutas

| Ruta | Qué muestra |
|---|---|
| `/` | Pide escanear el QR. En simulación lista los QR de prueba por sede y los casos de error |
| `/mesa/{token}` | Valida el QR y muestra **sede, salón y mesa** antes de entrar a la carta. Sin registro del comensal |
| `/carta` | Carta de la sede: búsqueda por nombre, filtro por categoría, imagen o ilustración de respaldo, descripción, precio en S/ |
| `/producto/{id}` | Detalle, cantidad y observación para cocina (máx. 140 caracteres). Un plato no publicado en la sede no se encuentra |
| `/carrito` | Cantidades, quitar, subtotal en S/, medio de pago DEMO |
| `/confirmacion` | Resultado DEMO con código ficticio `DEMO-0001` |

En pantallas ≥ 1024 px el carrito aparece como panel lateral; en celular, como barra inferior.
El carrito y la mesa se conservan al recargar (`sessionStorage`).

## Acceso por QR (simulado)

| Token de prueba | Resultado |
|---|---|
| `demo-m01` … `demo-m05` | Sede Centro · Salón principal · mesas 1 a 5 (los de la Fase 1 siguen sirviendo) |
| `norte-m02`, `norte-m05` | Sede Norte · Terraza · mesas 2 y 5 (otra «mesa 5», con otros precios) |
| `demo-vence-pronto` | Sede Centro · mesa 4 con sesión de 1 minuto, para ver el vencimiento |
| `demo-revocado` | «Este QR ya no está activo» |
| `demo-vencido` | «Tu sesión de mesa venció» |
| `demo-sin-conexion` | «No pudimos validar la mesa» (con **Reintentar**) |
| cualquier otro | «Código QR no válido» |

Reglas:
- **Sede, salón y mesa** se muestran al entrar, en la cabecera de la carta y en el encabezado (`Sede Centro · Mesa 05`).
- **QR inválido, revocado, vencido o sin conexión:** se borra la mesa de la sesión, por lo que **no se puede enviar** (ni confirmar la demo). La pantalla explica el motivo y ofrece **Volver a escanear**.
- **Sesión vencida con la carta abierta:** la carta se puede seguir mirando, pero aparece el aviso y el botón de confirmar queda deshabilitado. Se vuelve a comprobar al hacer clic.
- **Sesión y carrito separados por mesa:** el carrito queda asociado a sede + mesa (`ContextoMesa.Clave`). Al cambiar de local o de mesa se empieza un carrito nuevo y se avisa. Volver a escanear la **misma** mesa conserva el carrito.
- No se pide registro, nombre ni teléfono al comensal.

## Carta

- **Búsqueda por nombre**, sin distinguir mayúsculas ni tildes (`aji` encuentra «Ají de gallina»). Se combina con el filtro de categoría.
- Solo se muestran categorías con platos publicados.
- **No publicado** (`publicado: false`, ProductoSucursal.Publicado): no aparece en la carta, la búsqueda ni el detalle; si ya estaba en el carrito, queda como no disponible y bloquea la confirmación.
- **Agotado** (publicado y `disponible: false`): se muestra con la etiqueta AGOTADO y no se puede agregar.
- `publicado` es **opcional** en el JSON: la API de demostración no lo envía y se asume `true` (se espera que la vista CartaPublicada ya filtre).
- Imagen: si `imagenUrl` no viene o no carga, se ve la ilustración de respaldo.
- Datos demo: `carta-demo.json` (Sede Centro, chaufa S/ 22, Pachamanca no publicada) y `carta-demo-norte.json` (Sede Norte, chaufa S/ 25, Lomo saltado agotado, Picarones no publicados).

## Adaptadores reales y simulados

```
Services/
  ICatalogoService.cs, IMesaService.cs     puertos que usan las pantallas
  Api/CatalogoServiceApi.cs                REAL: GET /api/v1/public/carta (reutilizado de la Fase 1)
  Simulado/CatalogoServiceSimulado.cs      SIMULADO: wwwroot/demo/*.json por sede
  Simulado/MesaServiceSimulado.cs          SIMULADO: tokens de prueba (sustituye a POST /mesa/validar)
  Simulado/SedesDemo.cs                    sedes ficticias Centro y Norte
  AdaptadoresWeb.cs                        elige los adaptadores según appsettings y publica EstadoIntegracion
```

No hay `MesaServiceApi`: se agregará cuando se acuerde el contrato de `POST /mesa/validar`. Las pantallas no cambian, porque dependen de `IMesaService` y `ContextoMesa`.

## Reglas del carrito

- **Máximo 20 unidades por línea** (producto + observación). Una misma línea no puede superar `CarritoState.CantidadMaxima`.
- Si una acción dejaría una línea por encima de 20, **se rechaza completa**: el carrito no cambia (no se recorta a 20) y se muestra el aviso **«Máximo 20 unidades por producto»**, no el mensaje de éxito.
  - **Carta (botón +):** aviso rojo emergente; el carrito queda igual.
  - **Detalle del producto:** aviso dentro de la página (junto a la cantidad) y aviso emergente; la persona se queda en el detalle para bajar la cantidad.
  - **Carrito:** el botón **+** se deshabilita al llegar a 20 y la línea muestra «Máximo 20 unidades por producto».
- Resultados en código: `ResultadoAgregar.CantidadMaximaSuperada` (al agregar) y `ResultadoCambio.CantidadMaximaSuperada` (al cambiar la cantidad de una línea). Cantidad menor que 1 al agregar → `CantidadInvalida`; al cambiar la cantidad, menor que 1 quita la línea.
- Datos de `sessionStorage` alterados a mano con cantidades fuera de rango se normalizan al cargar (1 a 20); no es una acción de la persona usuaria.
- El texto del aviso está en `CarritoState.MensajeCantidadMaxima` para que todas las pantallas digan lo mismo.

## Cuándo se puede confirmar el pedido DEMO

`ReglasConfirmacion.Evaluar` decide si el botón **Confirmar pedido DEMO** está habilitado, y se vuelve a evaluar al hacer clic. Se bloquea, en este orden, si:

| Motivo (`MotivoBloqueo`) | Qué ve la persona |
|---|---|
| `SinMesa` / `SesionVencida` | «No se puede enviar ningún pedido hasta validar la mesa» + Volver a escanear |
| `CarritoVacio` | Carrito vacío |
| `CarritoPendienteDeValidar` | Carrito anterior sin mesa: **Usar en esta mesa** o **Empezar uno nuevo** |
| `SinConexion` | No se pudo revisar la carta; el carrito se conserva + **Reintentar** |
| `CartaSinRevalidar` | «Revisando la carta y los precios…» (consulta en curso) |
| `RestauranteNoDisponible` | La carta trae `restauranteDisponible: false`; el carrito se conserva |
| `ProductosNoDisponibles` | Quitar los agotados o no publicados |
| `MedioPagoNoHabilitado` | Elegir un medio disponible |

- La carta de la sede se consulta con `RevalidacionCartaState` (carta, detalle, panel lateral y `/carrito` comparten el resultado). Cada consulta exitosa resincroniza el carrito; si falla, el carrito no cambia.
- **Pago en línea:** deshabilitado mientras `MediosPago.PasarelaOnlineHabilitada` sea `false` (no hay pasarela). Se muestra como «Próximamente», no se puede elegir y un valor `"online"` guardado en la sesión no se restaura.
- **Carrito anterior sin mesa** (p. ej. de la Fase 1): con productos se conserva pero no se asocia a la mesa nueva hasta que la persona lo valide; vacío se asocia directamente. Ver `CarritoState.PendienteDeValidar`, `UsarCarritoEnMesa` y `EmpezarCarritoNuevo`.

## Configuración (`wwwroot/appsettings.json`)

| Clave | Valor | Efecto |
|---|---|---|
| `Modo` | `Simulado` (por defecto) | Lee la carta de `wwwroot/demo/` según la sede |
| `Modo` | `Api` | Llama a `GET {ApiBaseUrl}/api/v1/public/carta` (la API debe permitir CORS desde la web). La validación del QR **sigue simulada** |
| `ApiBaseUrl` | `http://localhost:5205` | URL de la API |
| `LatenciaSimuladaMs` | `600` | Retardo artificial para ver el esqueleto de carga (poner `0` para quitarlo) |
| `SesionSimuladaMinutos` | `120` | Duración de la sesión de mesa simulada |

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

120 pruebas xUnit:
- **QR y sesión** (`MesaTests`): sede, salón y mesa; mesa 5 en dos sedes; inválido, revocado, vencido y sin conexión; vencimiento con reloj simulado; contexto de la Fase 1 o corrupto descartado; textos de error.
- **Sede y carta** (`SedeCartaTests`, `CartaFiltroTests`): precio distinto por sede, agotado en una sede y disponible en otra, caché por sede, sede desconocida, no publicados ocultos, búsqueda sin tildes, categoría + búsqueda, agotado no se agrega.
- **Sesión del carrito** (`SesionCarritoTests`): cambiar de sede o de mesa vacía el carrito, la misma mesa lo conserva, persistencia al recargar, un carrito sin mesa no se adopta en silencio.
- **Adaptadores** (`AdaptadoresTests`): todo simulado por defecto; `Modo = Api` usa `CatalogoServiceApi` y la mesa sigue simulada.
- **Revisión del PR #31** (`RevisionPr31Tests`): `CartaDto.Version` long (valor mayor que `int`), restaurante no disponible, fallo de conexión que conserva el carrito, reintento que desbloquea y resincroniza precios, respuesta tardía ignorada, pago en línea deshabilitado y no restaurado, carrito anterior sin mesa pendiente de validar (usar, empezar nuevo, recarga, vaciado, otra mesa).
- **Carrito, catálogo y moneda** de la Fase 1, con los casos de cantidad máxima (rechazo sin cambiar la cantidad, 20 exactos permitidos, normalización al restaurar).

También se hizo un recorrido en navegador (Chrome headless, 390×844 y 1280×800) con un script fuera del repo; el script, sus resultados y las capturas van en la evidencia de la entrega.

## Estructura
```
Models/      DTOs del contrato real (CartaDto, ProductoDto…), ContextoMesa (supuesto) y modelos de la UI
Services/    Puertos, adaptadores Api/ y Simulado/, estado de mesa/carrito/filtro, reglas de la carta
Components/  Piezas reutilizables (tarjeta, panel de carrito, aviso de QR, datos de la mesa…)
Pages/       Una página por ruta
wwwroot/     index.html, css (tokens, animaciones, app), demo/carta-demo*.json
```
