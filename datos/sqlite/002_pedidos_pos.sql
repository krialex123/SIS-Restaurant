-- Instalación explícita en una copia respaldada de la misma base del POS.
-- Independiente de la cola de ventas experimental 001_cola.sql.
BEGIN IMMEDIATE;
CREATE TABLE OrigenPedidosQr (
 Unico INTEGER PRIMARY KEY CHECK(Unico=1),
 EmpresaId TEXT NOT NULL, SucursalId TEXT NOT NULL, DispositivoId TEXT NOT NULL,
 Decidir INTEGER NOT NULL CHECK(Decidir IN (0,1))
);
CREATE TABLE PedidoQrLocal (
 Id TEXT PRIMARY KEY NOT NULL,
 Version INTEGER NOT NULL CHECK(Version>0),
 Estado TEXT NOT NULL,
 Datos TEXT NOT NULL CHECK(json_valid(Datos)),
 ActualizadoUtc TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);
CREATE TABLE DecisionQrPendiente (
 PedidoId TEXT PRIMARY KEY NOT NULL REFERENCES PedidoQrLocal(Id),
 Aceptar INTEGER NOT NULL CHECK(Aceptar IN (0,1)),
 Motivo TEXT,
 CreadaUtc TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
 Resultado TEXT NOT NULL DEFAULT 'pendiente' CHECK(Resultado IN ('pendiente','confirmada','conflicto')),
 ResueltaUtc TEXT
);
CREATE INDEX IX_DecisionQrEnvio ON DecisionQrPendiente(Resultado,CreadaUtc,PedidoId);
COMMIT;
