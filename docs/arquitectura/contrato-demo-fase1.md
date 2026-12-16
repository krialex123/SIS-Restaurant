# Contrato de lectura para POS y carta web · Fase 1

Propuesta para revisión conjunta. Describe la API de prueba de la rama, con datos ficticios.
El [diseño v0.2](diseno-tecnico-v0.2.md) también incluye rutas futuras.

## Prueba local desde la raíz

En PowerShell, con el SDK .NET 10:

```powershell
dotnet test tests/SisRestaurant.Api.Tests/SisRestaurant.Api.Tests.csproj
dotnet run --project src/api/SisRestaurant.Api.csproj --launch-profile http
```

En otra terminal, abrir [las solicitudes HTTP](../../src/api/SisRestaurant.Api.http) o ejecutar:

```powershell
$base = "http://localhost:5205"
Invoke-RestMethod "$base/health"
$carta = Invoke-RestMethod "$base/api/v1/public/carta"
$carta.productos | Format-Table nombre, precio, disponible
$salones = Invoke-RestMethod "$base/api/v1/pos/salones"
$mesas = Invoke-RestMethod "$base/api/v1/pos/mesas"
$mesas | Format-Table numero, salonId, capacidad
```

Todas las rutas son GET. En Development se espera HTTP 200 y JSON para los tres recursos.
En Production las tres rutas y /openapi/v1.json deben devolver 404. /health y /health/live
siguen operativas. El monitoreo no verifica conectividad MySQL. Para navegador de otro
origen, usar proxy local del servidor de desarrollo. No habilitar CORS global.

## Campos consumidos

| Recurso | Respuesta y tipos | Verificación del consumidor |
|---|---|---|
| /api/v1/public/carta | Objeto con version entera, moneda de texto PEN, restauranteDisponible booleano, categorias y productos como listas | Mostrar tres platos y desactivar compra si el restaurante no está disponible |
| categorias | id UUID, nombre texto | Agrupar por id |
| productos | id y categoriaId UUID, nombre y descripcion texto, imagenUrl texto o null, precio numérico en PEN, disponible booleano | Mostrar dos decimales, tolerar imagen nula y comprobar que la categoría existe |
| /api/v1/pos/salones | Lista con id y restauranteId UUID, nombre texto, activo booleano | Mostrar Salón principal |
| /api/v1/pos/mesas | Lista con id, restauranteId y salonId UUID, numero y capacidad enteros, activo booleano | Asociar cinco mesas al salón del mismo restaurante por UUID. El número es una etiqueta |

Ante un fallo de red o error HTTP, mostrar estado de conexión y permitir reintentar la lectura.
Una respuesta fallida no equivale a una carta vacía. La demo no registra pedidos ni pagos.
El QR futuro deberá validar la sesión de mesa en la API. El servidor recalculará precios y disponibilidad.

## Decisión provisional de comunicación · #6

Mantener SQLite y Outbox en una transacción local. El POS inicia la comunicación HTTPS con la API.
Preferir sondeo de pendientes cada 5 s al comienzo por su recuperación sencilla tras cortes.
Evaluar SignalR si las mediciones muestran latencia excesiva. Una notificación aceleraría
la lectura, pero aún se necesitaría recuperar pendientes tras reconectar. No exponer MySQL al POS ni al navegador.
Probar la [recepción central aislada](../../experimentos/mysql/README.md) antes de migrar.

## Evidencias pendientes

- Backend: adjuntar resultados del CI Docker, compilación Windows y prueba MySQL al PR.
- POS: confirmar que el adaptador asocia las cinco mesas y maneja un fallo de lectura.
- Web: confirmar importes, categorías e imágenes nulas en la carta.
- Registrar aceptación y versión del contrato antes de conectar datos reales en Fase 2.
