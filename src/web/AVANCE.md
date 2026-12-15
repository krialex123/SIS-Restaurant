# AVANCE — Fase 1, Aplicación web (Integrante 3)

**Rama:** `feature/fase-01-web` (publicada en el fork `enriquezg05-lgtm/SIS-Restaurant`, PR #30 hacia `krialex123/SIS-Restaurant`) · **Fecha:** 15/12/2026 (hora de Lima)
**Alcance:** días 3 a 5 del plan — prototipo web **simulado**, sin tocar el backend ni el POS.

## 1. Qué se hizo

### Día 3 — Proyecto y modelos
- Proyecto Blazor WebAssembly `src/web/SisRestaurant.Web` (net10.0), agregado a `POS-CAFETERIA-G.slnx`; respeta `Directory.Build.props` (nullable, `TreatWarningsAsErrors`) y `.editorconfig` (LF, namespaces de archivo).
- Modelos alineados con el contrato real `GET /api/v1/public/carta` (`CartaDto`, `CategoriaDto`, `ProductoDto` con Guid, PEN, `disponible`).
- `ICatalogoService` con `CatalogoServiceSimulado` (JSON en `wwwroot/demo/carta-demo.json`: 4 categorías, 12 productos, 2 no disponibles) y `CatalogoServiceApi` (lista, no requerida todavía; se activa con `Modo = Api`).
- Contexto de mesa simulado (`/mesa/{token}`, tokens `demo-m01`…`demo-m05`) que se conserva al navegar.

### Día 4 — Carta, detalle y carrito
- `/carta` mobile-first, cuadrícula en escritorio y panel de carrito lateral desde 1024 px; filtro por categorías; esqueleto de carga; productos no disponibles con botón deshabilitado.
- `/producto/{id}` con cantidad y observación (máx. 140).
- `/carrito` con +/−, quitar, subtotal decimal en S/, estado vacío y persistencia en `sessionStorage` (tolera datos corruptos y productos que ya no están disponibles).

### Día 5 — Confirmación y pulido
- `/confirmacion` marcada **DEMO** (código `DEMO-0001`, medio de pago "Pago en caja/en línea (DEMO)"); no se llama a ningún endpoint de pedidos ni pagos.
- Diseño de los bocetos v2 (tokens y animaciones), con rojo del POS intercambiable (`?tema=pos`); las animaciones respetan `prefers-reduced-motion`.
- README en `src/web/README.md`.

## 2. Verificación (Linux, .NET SDK 10.0.100)

| Comprobación | Resultado |
|---|---|
| `dotnet build POS-CAFETERIA-G.slnx -c Release --no-incremental -p:EnableWindowsTargeting=true` | Correcto, **0 advertencias, 0 errores** |
| Pruebas `PosCafeteria.Tests` (existentes) | 109 correctas, 0 fallidas |
| Pruebas `SisRestaurant.Api.Tests` (existentes) | 14 correctas, 0 fallidas |
| Pruebas `SisRestaurant.Web.Tests` (nuevas) | 40 correctas, 0 fallidas (47 tras la revisión del PR #30, ver sección 6) |
| `dotnet publish` de la web + recorrido completo contra el resultado publicado | Sin errores de consola |
| Recorrido automático (Chrome headless, 390×844 y 1280×800, tema normal y POS) | 0 problemas: sin scroll horizontal, filtro, agotado, persistencia al recargar, marcas DEMO |
| Contraste de pares de color (WCAG) | Todos ≥ 4,5:1 (mínimo 4,83:1 en tema POS) |

Capturas: `fase-01-web/capturas-prototipo/` (carta, producto, carrito, confirmación; móvil y escritorio; `tema-pos-*` para el rojo del POS).

**No verificado:** Windows/Edge/Firefox/Safari y Chrome en un Android real (solo Chrome headless en Linux); el proyecto WPF se compiló en Linux con `EnableWindowsTargeting`, no se ejecutó.

## 3. Decisiones y desvíos
- **Pruebas con xUnit simple, sin bUnit**: evita una dependencia nueva; la lógica está en servicios/estado y las pantallas se validaron con el recorrido automático. Se puede agregar bUnit si el equipo lo aprueba.
- Las páginas se llaman `PaginaMesa` y `PaginaCarrito` (las rutas no cambian) para no chocar con las propiedades inyectadas `Mesa`/`Carrito`.
- Paquetes de la web en **10.0.16**: la 10.0.14 arrastra `Microsoft.Extensions.Validation` con una vulnerabilidad conocida (NU1903, error por `TreatWarningsAsErrors`).
- JSON demo en `wwwroot/demo/` y no en `data/`, porque `.dockerignore` excluye `**/data/`.
- En escritorio el detalle del producto es una página (no un modal).
- Las imágenes son emojis provisionales por nombre de producto (`imagenUrl` aún no se usa).
- `MedioPago` "caja"/"en línea" y `ContextoMesa` son **supuestos** de la web, marcados como tales en el código.
- `Dockerfile` y `ci.yml` **no se modificaron**: el job Docker solo corre los proyectos de prueba listados, así que las pruebas de la web correrían solo en el job de Windows.

## 4. Pendiente
- Prueba real en Chrome Android y en Edge/Firefox de escritorio.
- Conectar `CatalogoServiceApi` cuando la API tenga CORS o sirva la web.
- Validación de mesa y creación de pedidos reales (`POST /api/v1/public/mesa/validar`, `POST /api/v1/public/pedidos`) cuando el contrato esté definido.
- Imágenes reales de producto.
- Segunda revisión del PR #30 (ver sección 6).

## 5. Preguntas para Alexander
1. ¿Autorizas los issues #16 y #17 para esta parte, y puedo tomarlos?
2. ¿Te parece bien `src/web` y la rama `feature/fase-01-web`?
3. ¿Aprueban bUnit para pruebas de componentes?
4. ¿Agregamos `SisRestaurant.Web.Tests` al job Docker del CI (cambia `Dockerfile`/`ci.yml`)?
5. ¿La API habilitará CORS para la web, o la API servirá la web publicada?
6. Contrato de mesa: ¿cómo se valida el token (`mesa/validar`) y qué devuelve (número, salón, sesión)?
7. Contrato de pedido y medios de pago (¿"caja"/"online" o catálogo propio?).
8. ¿Alineamos la paleta con el rojo del POS (ya intercambiable con `?tema=pos`)?
9. ¿`imagenUrl` será una URL absoluta o relativa a la API? ¿Las categorías traerán orden?

## 6. Cambios por la revisión del PR #30

Comentario del Git Master: completar la descripción del PR, actualizar la documentación, corregir el carrito al superar la cantidad máxima, agregar prueba unitaria y adjuntar evidencia de compilación y pruebas.

- **Error encontrado:** `CarritoState.Agregar` (misma línea ya en el carrito) y `CambiarCantidad` recortaban en silencio a 20 con `Math.Min`. Agregar 10 a una línea con 15 dejaba 20 y se mostraba «agregado», aunque se sumaban 5 y no 10.
- **Corrección:** superar 20 por línea se **rechaza sin cambiar el carrito** y se informa. `Agregar` devuelve `ResultadoAgregar.CantidadMaximaSuperada` (también para una línea nueva con más de 20); `CambiarCantidad` ahora devuelve `ResultadoCambio` (`Cambiado`, `Quitado`, `CantidadMaximaSuperada`, `NoEncontrado`). Menor que 1 al agregar sigue siendo `CantidadInvalida`.
- **Interfaz:** carta, detalle y carrito muestran «Máximo 20 unidades por producto» en un aviso rojo (no el de éxito). En el detalle la persona se queda en la página; en el carrito el botón + sigue deshabilitado en 20 y la línea muestra el mensaje.
- **Pruebas (47 en total, 7 más):** rechazo en línea existente (15 + 10 queda en 15 y no cambia el subtotal), rechazo con 20 + 1, rechazo sin notificar cambios, `CambiarCantidad` por encima del máximo y con 20 exactos, línea nueva con 21, normalización al restaurar una cantidad alterada (99 → 20) y texto del mensaje. Se reemplazó la prueba que daba por bueno el recorte.
- **Documentación:** `src/web/README.md` (reglas del carrito, mensajes, pruebas) y este archivo.
- **Evidencia:** `fase-01-web/evidencia-revision/` (salida completa de compilación y pruebas en texto y en imágenes; capturas del mensaje en 390×844 y 1280×800).
- **Sin cambios:** Dockerfile/CI y la conexión con la API se coordinan con el responsable del backend.
