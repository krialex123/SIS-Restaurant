# SIS-Restaurant

Sistema de gestión de restaurantes basado en el POS de Cafetería existente. El alcance funcional propuesto agrega carta digital por QR, pedidos desde el celular y dos modalidades de pago: en línea y en caja. Ambos tipos de pedido se reciben en caja con número de pedido, mesa y estado de pago.

> Estado: planificación y revisión del alcance v0.2. Las tecnologías nuevas, proveedores, responsables y fechas aún no están aprobados. No comenzar funcionalidades sin un Issue autorizado.

## Base actual

C# / .NET 10, WPF (Windows), EF Core y SQLite. La solución conserva temporalmente el nombre `POS-CAFETERIA-G.slnx`. Los directorios existentes y las pruebas se mantienen.

| Directorio | Propósito actual |
|---|---|
| src/dominio | Entidades y lógica del dominio |
| src/infraestructura | Persistencia y servicios |
| src/presentacion | Aplicación WPF |
| tests | Pruebas automatizadas |
| docs | Documentación histórica y nueva |

## Ejecutar en Windows

Requisitos: Git, SDK .NET 10 compatible con `global.json`; Docker con Compose para las pruebas en contenedor (opcional para ejecución local).

```powershell
git clone https://github.com/krialex123/SIS-Restaurant.git
cd SIS-Restaurant
dotnet restore POS-CAFETERIA-G.slnx
dotnet build POS-CAFETERIA-G.slnx -c Release
dotnet run --project src/presentacion/PosCafeteria.Presentacion.csproj
```

Pruebas:
```powershell
dotnet test tests/PosCafeteria.Tests/PosCafeteria.Tests.csproj -c Release -- RunConfiguration.TreatNoTestsAsError=true
docker compose --profile pruebas run --rm --build pruebas
```

Usar datos de prueba, nunca una base operativa ni credenciales reales.

## Documentación

- [Alcance funcional preliminar](docs/alcance-funcional.md)
- [Mapa de módulos](docs/modulos.md)
- [Product Backlog preliminar](docs/product-backlog.md)
- [Normas de contribución](CONTRIBUTING.md)
- [Definition of Done](docs/definition-of-done.md)

El repositorio es público. No publicar información comercial reservada, datos de clientes, secretos ni bases operativas. Los documentos anteriores de Cafetería son referencias históricas, no diseños definitivos de Restaurante.

## Flujo de trabajo

Issue aprobado → rama propia → pruebas → Pull Request hacia main → revisión y merge por el Git Master. Los controles Docker y compilación Windows son obligatorios. No hacer push directo a main.
