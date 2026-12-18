-- Para una copia de prueba. No altera las tablas del POS.
BEGIN IMMEDIATE;
CREATE TABLE IdentidadGlobal (
 DispositivoId TEXT NOT NULL, Entidad TEXT NOT NULL, IdLocal INTEGER NOT NULL,
 IdGlobal TEXT NOT NULL, PRIMARY KEY (DispositivoId, Entidad, IdLocal),
 UNIQUE (DispositivoId, Entidad, IdGlobal)
);
CREATE TABLE Outbox (
 Secuencia INTEGER PRIMARY KEY AUTOINCREMENT,
 OperacionId TEXT NOT NULL UNIQUE,
 EmpresaId TEXT NOT NULL, SucursalId TEXT NOT NULL, DispositivoId TEXT NOT NULL,
 Tipo TEXT NOT NULL, Contenido TEXT NOT NULL CHECK(json_valid(Contenido)),
 CreadaUtc TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
 Intentos INTEGER NOT NULL DEFAULT 0 CHECK(Intentos>=0),
 ProximoEnvioUtc TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
 ConfirmadaUtc TEXT, UltimoError TEXT
);
CREATE INDEX IX_Outbox_Pendiente ON Outbox(ProximoEnvioUtc, Secuencia)
 WHERE ConfirmadaUtc IS NULL;
COMMIT;
