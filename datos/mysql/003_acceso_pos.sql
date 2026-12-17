-- MySQL 8.4. Ejecutar una vez después de 002. No habilita dispositivos por defecto.
CREATE TABLE AccesoPos (
  EmpresaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  SucursalId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  DispositivoId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  Huella VARBINARY(32) NOT NULL UNIQUE,
  GestionMesas BOOLEAN NOT NULL DEFAULT FALSE,
  GestionQr BOOLEAN NOT NULL DEFAULT FALSE,
  VenceUtc DATETIME(6) NOT NULL,
  RevocadoUtc DATETIME(6),
  PRIMARY KEY (EmpresaId,SucursalId,DispositivoId),
  CHECK (OCTET_LENGTH(Huella)=32),
  FOREIGN KEY (EmpresaId,SucursalId,DispositivoId) REFERENCES Dispositivo(EmpresaId,SucursalId,Id)
) ENGINE=InnoDB;

CREATE TABLE HistorialMesaPos (
  Secuencia BIGINT AUTO_INCREMENT PRIMARY KEY,
  EmpresaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  SucursalId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  DispositivoId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  MesaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  Accion VARCHAR(20) NOT NULL CHECK (Accion IN ('abrir','cerrar','emitir','reemplazar','revocar')),
  ReferenciaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  FechaUtc DATETIME(6) NOT NULL DEFAULT (UTC_TIMESTAMP(6)),
  FOREIGN KEY (EmpresaId,SucursalId,DispositivoId) REFERENCES Dispositivo(EmpresaId,SucursalId,Id),
  FOREIGN KEY (EmpresaId,SucursalId,MesaId) REFERENCES Mesa(EmpresaId,SucursalId,Id)
) ENGINE=InnoDB;
