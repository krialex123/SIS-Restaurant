-- SIS-Restaurant | 002 | MySQL 8.4 | ejecutar UNA vez tras 001_central.sql
-- No aplicar sobre una base parcial. Los DDL de MySQL confirman por separado.
SET NAMES utf8mb4;
SET time_zone = '+00:00';

CREATE TABLE SesionMesa (
  EmpresaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  SucursalId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  Id CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  MesaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  InicioUtc DATETIME(6) NOT NULL DEFAULT (UTC_TIMESTAMP(6)),
  CierreUtc DATETIME(6),
  Abierta TINYINT GENERATED ALWAYS AS (IF(CierreUtc IS NULL,1,NULL)) STORED,
  PRIMARY KEY (EmpresaId,SucursalId,Id),
  UNIQUE (EmpresaId,SucursalId,MesaId,Abierta),
  CHECK (CierreUtc IS NULL OR CierreUtc >= InicioUtc),
  FOREIGN KEY (EmpresaId,SucursalId,MesaId) REFERENCES Mesa(EmpresaId,SucursalId,Id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE SesionComensal (
  EmpresaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  SucursalId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  Id CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  SesionMesaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  MesaQrId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  TokenHash VARBINARY(32) NOT NULL UNIQUE,
  InicioUtc DATETIME(6) NOT NULL DEFAULT (UTC_TIMESTAMP(6)),
  VenceUtc DATETIME(6) NOT NULL,
  RevocadaUtc DATETIME(6),
  PRIMARY KEY (EmpresaId,SucursalId,Id),
  UNIQUE (EmpresaId,SucursalId,SesionMesaId,Id),
  FOREIGN KEY (EmpresaId,SucursalId,MesaQrId) REFERENCES MesaQr(EmpresaId,SucursalId,Id),
  CHECK (OCTET_LENGTH(TokenHash)=32 AND VenceUtc>InicioUtc),
  CHECK (RevocadaUtc IS NULL OR RevocadaUtc>=InicioUtc),
  FOREIGN KEY (EmpresaId,SucursalId,SesionMesaId) REFERENCES SesionMesa(EmpresaId,SucursalId,Id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE Pedido (
  EmpresaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  SucursalId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  Id CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  SesionMesaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  SesionComensalId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin,
  Numero VARCHAR(32) NOT NULL,
  Origen VARCHAR(8) NOT NULL CHECK (Origen IN ('QR','POS','MOZO')),
  Estado VARCHAR(24) CHARACTER SET ascii COLLATE ascii_bin NOT NULL CHECK (Estado IN ('pendienteAceptacion','aceptado','enPreparacion','listo','entregado','rechazado','cancelado','finalizado')),
  VersionCarta BIGINT NOT NULL CHECK (VersionCarta>0),
  VersionPedido BIGINT NOT NULL DEFAULT 1 CHECK (VersionPedido>0),
  Moneda CHAR(3) NOT NULL DEFAULT 'PEN',
  Total DECIMAL(18,2) NOT NULL CHECK (Total>=0),
  EstadoPago VARCHAR(20) NOT NULL DEFAULT 'PendienteEnCaja' CHECK (EstadoPago IN ('PendienteEnCaja','Pagado')),
  PreferenciaPago VARCHAR(12) NOT NULL DEFAULT 'caja' CHECK (PreferenciaPago IN ('caja','online')),
  Comentario VARCHAR(140),
  CreadoUtc DATETIME(6) NOT NULL DEFAULT (UTC_TIMESTAMP(6)),
  PRIMARY KEY (EmpresaId,SucursalId,Id),
  UNIQUE (EmpresaId,SucursalId,Numero),
  UNIQUE (EmpresaId,SucursalId,SesionComensalId,Id),
  INDEX ix_bandeja (EmpresaId,SucursalId,Estado,CreadoUtc),
  CHECK (Origen<>'QR' OR SesionComensalId IS NOT NULL),
  CHECK (CHAR_LENGTH(TRIM(Numero))>0),
  FOREIGN KEY (EmpresaId,SucursalId,SesionMesaId) REFERENCES SesionMesa(EmpresaId,SucursalId,Id),
  FOREIGN KEY (EmpresaId,SucursalId,SesionMesaId,SesionComensalId) REFERENCES SesionComensal(EmpresaId,SucursalId,SesionMesaId,Id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE PedidoDetalle (
  EmpresaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  SucursalId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  PedidoId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  Linea SMALLINT NOT NULL CHECK (Linea>0),
  ProductoId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  NombreProducto VARCHAR(160) NOT NULL,
  Cantidad INT NOT NULL CHECK (Cantidad BETWEEN 1 AND 20),
  PrecioUnitario DECIMAL(18,2) NOT NULL CHECK (PrecioUnitario>=0),
  Subtotal DECIMAL(20,2) GENERATED ALWAYS AS (Cantidad*PrecioUnitario) STORED,
  Observacion VARCHAR(140) COLLATE utf8mb4_bin NOT NULL DEFAULT '',
  PRIMARY KEY (EmpresaId,SucursalId,PedidoId,Linea),
  UNIQUE (EmpresaId,SucursalId,PedidoId,ProductoId,Observacion),
  FOREIGN KEY (EmpresaId,SucursalId,PedidoId) REFERENCES Pedido(EmpresaId,SucursalId,Id),
  FOREIGN KEY (EmpresaId,SucursalId,ProductoId) REFERENCES ProductoSucursal(EmpresaId,SucursalId,ProductoId)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE PedidoEstadoHistorial (
  EmpresaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  SucursalId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  PedidoId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  VersionPedido BIGINT NOT NULL CHECK (VersionPedido>0),
  Estado VARCHAR(24) CHARACTER SET ascii COLLATE ascii_bin NOT NULL CHECK (Estado IN ('pendienteAceptacion','aceptado','enPreparacion','listo','entregado','rechazado','cancelado','finalizado')),
  ActorId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  Motivo VARCHAR(200),
  FechaUtc DATETIME(6) NOT NULL DEFAULT (UTC_TIMESTAMP(6)),
  PRIMARY KEY (EmpresaId,SucursalId,PedidoId,VersionPedido),
  CHECK (Estado<>'rechazado' OR (Motivo IS NOT NULL AND CHAR_LENGTH(TRIM(Motivo))>0)),
  FOREIGN KEY (EmpresaId,SucursalId,PedidoId) REFERENCES Pedido(EmpresaId,SucursalId,Id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE SolicitudIdempotente (
  EmpresaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  SucursalId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  SesionComensalId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  Clave CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  Huella VARBINARY(32) NOT NULL CHECK (OCTET_LENGTH(Huella)=32),
  PedidoId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  CreadaUtc DATETIME(6) NOT NULL DEFAULT (UTC_TIMESTAMP(6)),
  PRIMARY KEY (EmpresaId,SucursalId,SesionComensalId,Clave),
  UNIQUE (EmpresaId,SucursalId,PedidoId),
  FOREIGN KEY (EmpresaId,SucursalId,SesionComensalId,PedidoId) REFERENCES Pedido(EmpresaId,SucursalId,SesionComensalId,Id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE EventoSincronizacion (
  EmpresaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  SucursalId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  Secuencia BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
  Id CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL UNIQUE,
  PedidoId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  VersionPedido BIGINT NOT NULL,
  CreadoUtc DATETIME(6) NOT NULL DEFAULT (UTC_TIMESTAMP(6)),
  ConfirmadoUtc DATETIME(6),
  UNIQUE (EmpresaId,SucursalId,PedidoId,VersionPedido),
  INDEX ix_pendientes (EmpresaId,SucursalId,ConfirmadoUtc,Secuencia),
  CHECK (ConfirmadoUtc IS NULL OR ConfirmadoUtc>=CreadoUtc),
  FOREIGN KEY (EmpresaId,SucursalId,PedidoId,VersionPedido) REFERENCES PedidoEstadoHistorial(EmpresaId,SucursalId,PedidoId,VersionPedido)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE ProductoBloqueo (
  EmpresaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  SucursalId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  Id CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  ProductoId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  Ocultar BOOLEAN NOT NULL DEFAULT FALSE CHECK (Ocultar IN (0,1)),
  MotivoInterno VARCHAR(200) NOT NULL CHECK (CHAR_LENGTH(TRIM(MotivoInterno))>0),
  ActorId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  InicioUtc DATETIME(6) NOT NULL DEFAULT (UTC_TIMESTAMP(6)),
  FinUtc DATETIME(6),
  LevantadoUtc DATETIME(6),
  LevantadoPorId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin,
  PRIMARY KEY (EmpresaId,SucursalId,Id),
  INDEX ix_bloqueo (EmpresaId,SucursalId,ProductoId,LevantadoUtc,InicioUtc,FinUtc),
  CHECK (FinUtc IS NULL OR FinUtc>InicioUtc),
  CHECK ((LevantadoUtc IS NULL AND LevantadoPorId IS NULL) OR (LevantadoUtc IS NOT NULL AND LevantadoPorId IS NOT NULL AND LevantadoUtc>=InicioUtc)),
  FOREIGN KEY (EmpresaId,SucursalId,ProductoId) REFERENCES ProductoSucursal(EmpresaId,SucursalId,ProductoId)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- Conserva CartaPublicada para compatibilidad. La API debe consultar CartaEfectiva.
CREATE SQL SECURITY INVOKER VIEW CartaEfectiva AS
SELECT c.EmpresaId,c.SucursalId,c.Moneda,c.VersionCarta,c.CategoriaId,c.Categoria,c.Orden,
       c.ProductoId,c.Nombre,c.Descripcion,c.ImagenUrl,c.Precio,
       (c.Disponible AND NOT EXISTS (
    SELECT 1 FROM ProductoBloqueo b
    WHERE b.EmpresaId=c.EmpresaId AND b.SucursalId=c.SucursalId AND b.ProductoId=c.ProductoId
      AND b.LevantadoUtc IS NULL AND b.InicioUtc<=UTC_TIMESTAMP(6)
      AND (b.FinUtc IS NULL OR b.FinUtc>UTC_TIMESTAMP(6))
       )) AS Disponible
FROM CartaPublicada c
WHERE NOT EXISTS (
    SELECT 1 FROM ProductoBloqueo b
    WHERE b.EmpresaId=c.EmpresaId AND b.SucursalId=c.SucursalId AND b.ProductoId=c.ProductoId
      AND b.LevantadoUtc IS NULL AND b.InicioUtc<=UTC_TIMESTAMP(6)
      AND (b.FinUtc IS NULL OR b.FinUtc>UTC_TIMESTAMP(6)) AND b.Ocultar=1
);

-- El cliente envía la versión que vio, nunca el precio a cobrar.
CREATE TRIGGER ActualizarVersionCarta AFTER UPDATE ON ProductoSucursal
FOR EACH ROW
UPDATE Sucursal SET VersionCarta=VersionCarta+1
 WHERE EmpresaId=NEW.EmpresaId AND Id=NEW.SucursalId
 AND (NEW.Precio<>OLD.Precio OR NEW.Disponible<>OLD.Disponible OR NEW.Publicado<>OLD.Publicado);
