-- Aplicar una vez tras 004. Un acuse de caja A no retira el envío de caja B.
CREATE TABLE RecepcionEventoPos (
 EmpresaId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
 SucursalId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
 DispositivoId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
 Secuencia BIGINT NOT NULL,
 RecibidoUtc DATETIME(6) NOT NULL DEFAULT (UTC_TIMESTAMP(6)),
 PRIMARY KEY (EmpresaId,SucursalId,DispositivoId,Secuencia),
 FOREIGN KEY (EmpresaId,SucursalId,DispositivoId) REFERENCES Dispositivo(EmpresaId,SucursalId,Id),
 FOREIGN KEY (Secuencia) REFERENCES EventoSincronizacion(Secuencia)
) ENGINE=InnoDB;
