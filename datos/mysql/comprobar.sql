-- Ejecución después de ejemplo.sql en instancia descartable.
CREATE TEMPORARY TABLE Verificacion (Ok INT NOT NULL CHECK(Ok=1));
INSERT INTO Verificacion SELECT COUNT(*)=2 FROM CartaPublicada;
INSERT INTO Verificacion SELECT COUNT(*)=1 FROM CartaPublicada WHERE SucursalId='8a6e3396-bc1b-5318-b839-8271de4df195' AND Precio=25 AND Disponible;
INSERT INTO Verificacion SELECT COUNT(*)=1 FROM CartaPublicada WHERE SucursalId='2fbd1143-92e5-57d4-9ff3-0b71eda4c336' AND Precio=22 AND NOT Disponible;
INSERT INTO Verificacion SELECT COUNT(*)=0 FROM CartaPublicada WHERE EmpresaId='20acdf1e-6fcd-5de8-96c6-6d0f9fcbd65e';
START TRANSACTION;
INSERT INTO MesaQr(EmpresaId,SucursalId,Id,MesaId,TokenHash) VALUES ('38b2ebbc-9f63-572d-9b8d-e9466c703ee5','8a6e3396-bc1b-5318-b839-8271de4df195','216e9566-22fb-5352-ab96-a7d8a973f67b','6f6c7dd1-529f-5476-8be6-9576a0687a55',RANDOM_BYTES(32));
UPDATE MesaQr SET RevocadoUtc=UTC_TIMESTAMP(6) WHERE Id='216e9566-22fb-5352-ab96-a7d8a973f67b';
INSERT INTO MesaQr(EmpresaId,SucursalId,Id,MesaId,TokenHash) VALUES ('38b2ebbc-9f63-572d-9b8d-e9466c703ee5','8a6e3396-bc1b-5318-b839-8271de4df195','a074219b-7607-5ef7-98ce-18dd61972dfe','6f6c7dd1-529f-5476-8be6-9576a0687a55',RANDOM_BYTES(32));
INSERT INTO Verificacion SELECT COUNT(*)=1 FROM MesaQr WHERE Vigente=1;
ROLLBACK;
INSERT INTO Verificacion SELECT COUNT(*)=0 FROM MesaQr;
DROP TEMPORARY TABLE Verificacion;
