
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build

WORKDIR /src

COPY global.json Directory.Build.props ./

# Proyectos existentes.
COPY src/dominio/PosCafeteria.Dominio.csproj src/dominio/
COPY src/infraestructura/PosCafeteria.Infraestructura.csproj src/infraestructura/

# Proyecto API.
COPY src/api/SisRestaurant.Api.csproj src/api/

# Proyectos de pruebas.
COPY tests/PosCafeteria.Tests/PosCafeteria.Tests.csproj tests/PosCafeteria.Tests/
COPY tests/SisRestaurant.Api.Tests/SisRestaurant.Api.Tests.csproj tests/SisRestaurant.Api.Tests/

# Restaurar dependencias.
RUN dotnet restore tests/PosCafeteria.Tests/PosCafeteria.Tests.csproj
RUN dotnet restore tests/SisRestaurant.Api.Tests/SisRestaurant.Api.Tests.csproj

# Copiar codigo fuente.
COPY src/dominio/ src/dominio/
COPY src/infraestructura/ src/infraestructura/
COPY src/api/ src/api/

COPY tests/PosCafeteria.Tests/ tests/PosCafeteria.Tests/
COPY tests/SisRestaurant.Api.Tests/ tests/SisRestaurant.Api.Tests/

# Compilar proyectos de pruebas.
RUN dotnet build tests/PosCafeteria.Tests/PosCafeteria.Tests.csproj -c Release --no-restore
RUN dotnet build tests/SisRestaurant.Api.Tests/SisRestaurant.Api.Tests.csproj -c Release --no-restore

# Ejecutar ambos grupos de pruebas.
CMD ["sh", "-c", "dotnet test tests/PosCafeteria.Tests/PosCafeteria.Tests.csproj -c Release --no-build -- RunConfiguration.TreatNoTestsAsError=true && dotnet test tests/SisRestaurant.Api.Tests/SisRestaurant.Api.Tests.csproj -c Release --no-build -- RunConfiguration.TreatNoTestsAsError=true"]
