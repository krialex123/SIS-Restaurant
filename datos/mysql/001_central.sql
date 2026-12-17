-- MySQL 8.4. Aplicar una sola vez en una base nueva y vacía.
SET NAMES utf8mb4;
SET default_storage_engine = InnoDB;

CREATE TABLE Empresa (
 Id CHAR(36) CHARACTER SET ascii COLLATE ascii_bin PRIMARY KEY,
 Nombre VARCHAR(160) NOT NULL,
 Ruc CHAR(11) UNIQUE,
 Activa BOOLEAN NOT NULL DEFAULT TRUE,
 CHECK (Ruc IS NULL OR Ruc REGEXP '^[0-9]{11}$')
);

CREATE TABLE Sucursal (
 EmpresaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
 Id CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
 Nombre VARCHAR(160) NOT NULL,
 Moneda CHAR(3) NOT NULL DEFAULT 'PEN',
 ZonaHoraria VARCHAR(64) NOT NULL DEFAULT 'America/Lima',
 VersionCarta BIGINT NOT NULL DEFAULT 1,
 Activa BOOLEAN NOT NULL DEFAULT TRUE,
 PRIMARY KEY (EmpresaId, Id),
 UNIQUE (EmpresaId, Nombre),
 FOREIGN KEY (EmpresaId) REFERENCES Empresa(Id)
);

CREATE TABLE Cliente (
 EmpresaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, Id CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
 Nombre VARCHAR(150) NOT NULL, RazonSocial VARCHAR(200),
 TipoDocumento VARCHAR(20), NumeroDocumento VARCHAR(24),
 Telefono VARCHAR(30), Correo VARCHAR(160),
 Activo BOOLEAN NOT NULL DEFAULT TRUE,
 ActualizadoUtc DATETIME(6) NOT NULL DEFAULT (UTC_TIMESTAMP(6)),
 Version BIGINT NOT NULL DEFAULT 1,
 PRIMARY KEY (EmpresaId, Id),
 UNIQUE (EmpresaId, TipoDocumento, NumeroDocumento),
 CHECK ((NumeroDocumento IS NULL AND TipoDocumento IS NULL) OR
   (NumeroDocumento IS NOT NULL AND TipoDocumento IS NOT NULL AND
    CHAR_LENGTH(TRIM(TipoDocumento)) > 0 AND CHAR_LENGTH(TRIM(NumeroDocumento)) > 0)),
 FOREIGN KEY (EmpresaId) REFERENCES Empresa(Id)
);

CREATE TABLE Salon (
 EmpresaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, SucursalId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, Id CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
 Nombre VARCHAR(100) NOT NULL, Activo BOOLEAN NOT NULL DEFAULT TRUE,
 PRIMARY KEY (EmpresaId, SucursalId, Id),
 UNIQUE (EmpresaId, SucursalId, Nombre),
 FOREIGN KEY (EmpresaId, SucursalId) REFERENCES Sucursal(EmpresaId, Id)
);

CREATE TABLE Mesa (
 EmpresaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, SucursalId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, Id CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
 SalonId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, Numero INT NOT NULL, Capacidad INT NOT NULL,
 Activa BOOLEAN NOT NULL DEFAULT TRUE,
 CHECK (Numero > 0 AND Capacidad > 0),
 PRIMARY KEY (EmpresaId, SucursalId, Id),
 UNIQUE (EmpresaId, SucursalId, SalonId, Numero),
 FOREIGN KEY (EmpresaId, SucursalId, SalonId) REFERENCES Salon(EmpresaId, SucursalId, Id)
);

CREATE TABLE MesaQr (
 EmpresaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, SucursalId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, Id CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
 MesaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, TokenHash VARBINARY(32) NOT NULL UNIQUE,
 EmitidoUtc DATETIME(6) NOT NULL DEFAULT (UTC_TIMESTAMP(6)), RevocadoUtc DATETIME(6),
 Vigente TINYINT GENERATED ALWAYS AS (IF(RevocadoUtc IS NULL,1,NULL)) STORED,
 CHECK (OCTET_LENGTH(TokenHash) = 32),
 CHECK (RevocadoUtc IS NULL OR RevocadoUtc >= EmitidoUtc),
 PRIMARY KEY (EmpresaId, SucursalId, Id),
 UNIQUE (EmpresaId, SucursalId, MesaId, Vigente),
 FOREIGN KEY (EmpresaId, SucursalId, MesaId) REFERENCES Mesa(EmpresaId, SucursalId, Id)
);

CREATE TABLE Categoria (
 EmpresaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, Id CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, Nombre VARCHAR(120) NOT NULL,
 Orden INT NOT NULL DEFAULT 0, Activa BOOLEAN NOT NULL DEFAULT TRUE,
 PRIMARY KEY (EmpresaId, Id), UNIQUE (EmpresaId, Nombre),
 FOREIGN KEY (EmpresaId) REFERENCES Empresa(Id)
);

CREATE TABLE Producto (
 EmpresaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, Id CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, CategoriaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
 Nombre VARCHAR(160) NOT NULL, Descripcion VARCHAR(600), ImagenUrl VARCHAR(1024),
 Activo BOOLEAN NOT NULL DEFAULT TRUE,
 PRIMARY KEY (EmpresaId, Id),
 FOREIGN KEY (EmpresaId, CategoriaId) REFERENCES Categoria(EmpresaId, Id)
);

CREATE TABLE ProductoSucursal (
 EmpresaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, SucursalId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, ProductoId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
 Precio DECIMAL(18,2) NOT NULL, Publicado BOOLEAN NOT NULL DEFAULT FALSE,
 Disponible BOOLEAN NOT NULL DEFAULT FALSE, Version BIGINT NOT NULL DEFAULT 1,
 CHECK (Precio >= 0),
 PRIMARY KEY (EmpresaId, SucursalId, ProductoId),
 FOREIGN KEY (EmpresaId, SucursalId) REFERENCES Sucursal(EmpresaId, Id),
 FOREIGN KEY (EmpresaId, ProductoId) REFERENCES Producto(EmpresaId, Id)
);

CREATE TABLE Dispositivo (
 EmpresaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, SucursalId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, Id CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
 Nombre VARCHAR(100) NOT NULL, Activo BOOLEAN NOT NULL DEFAULT TRUE,
 UltimaConexionUtc DATETIME(6),
 PRIMARY KEY (EmpresaId, SucursalId, Id),
 FOREIGN KEY (EmpresaId, SucursalId) REFERENCES Sucursal(EmpresaId, Id)
);

CREATE TABLE Inbox (
 EmpresaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, SucursalId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, OperacionId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
 DispositivoId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, Tipo VARCHAR(64) NOT NULL,
 Huella VARBINARY(32) NOT NULL, Resultado JSON NOT NULL,
 RecibidoUtc DATETIME(6) NOT NULL DEFAULT (UTC_TIMESTAMP(6)),
 PRIMARY KEY (EmpresaId, SucursalId, OperacionId),
 CHECK (OCTET_LENGTH(Huella) = 32),
 FOREIGN KEY (EmpresaId, SucursalId, DispositivoId) REFERENCES Dispositivo(EmpresaId, SucursalId, Id)
);

CREATE SQL SECURITY INVOKER VIEW CartaPublicada AS
 SELECT ps.EmpresaId, ps.SucursalId, s.Moneda, s.VersionCarta,
 c.Id AS CategoriaId, c.Nombre AS Categoria, c.Orden, p.Id AS ProductoId,
 p.Nombre, p.Descripcion, p.ImagenUrl, ps.Precio, ps.Disponible
 FROM ProductoSucursal ps
 JOIN Sucursal s ON (s.EmpresaId,s.Id)=(ps.EmpresaId,ps.SucursalId)
 JOIN Empresa e ON e.Id=s.EmpresaId
 JOIN Producto p ON (p.EmpresaId,p.Id)=(ps.EmpresaId,ps.ProductoId)
 JOIN Categoria c ON (c.EmpresaId,c.Id)=(p.EmpresaId,p.CategoriaId)
 WHERE e.Activa AND s.Activa AND p.Activo AND c.Activa AND ps.Publicado;
