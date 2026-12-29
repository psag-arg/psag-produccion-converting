-- ==============================================================================
-- Script: 50_t1253_detencion_solo_rodillo.sql
-- Descripción: T-1253 — Detenciones: tilde por línea para mirar SOLO el rodillo (+ T-1251 ajuste: velocidad máxima por línea).
--   Con el tilde, una parada de cámara con el rodillo girando (tipo SIN_MANGAS: no pasan mangas pero el rodillo gira) no es
--   detención ni microcorte, dure lo que dure. Con el rodillo parado (PARADA) sí, y el umbral de la cámara decide si es
--   detención o microcorte. Sin el tilde, como siempre (PARADA y SIN_MANGAS cuentan igual).
--   mnt.ABM_Lineas, columna nueva:
--     DetencionSoloRodilloDesde DATETIMEOFFSET NULL  (NULL = NO; con fecha = SÍ desde ese instante, UTC. Lo pone Maestros →
--                                                     Líneas al tildar; destildar lo vuelve a NULL)
--   mnt.CAM_Paradas, columna nueva:
--     NoCuentaSoloRodillo BIT NULL  (snapshot al ingresar la parada, como SuperaUmbral: 1 = no cuenta (rodillo girando con la
--                                    línea tildada), 0 = la línea estaba tildada y cuenta, NULL = la línea no estaba tildada o
--                                    la parada es anterior a este script: cuenta, como siempre)
--   T-1251 ajuste (29/12/2026, mismo script): tope de la velocidad del gráfico del tablero.
--   mnt.ABM_Lineas, columna nueva:
--     VelocidadMaximaMetrosMinuto DECIMAL(6,1) NULL  (velocidad máxima de la máquina; NULL = 700 m/min por defecto, en el código:
--                                                     VelocidadVisibleReglas.VelocidadMaximaPorDefecto). CHECK
--                                                     CK_ABM_Lineas_VelocidadMaxima: NULL o de 100 a 2000. El script NO carga valores.
--   NO cambia ningún dato: todas las líneas quedan en NO y todas las paradas ya registradas siguen contando igual. Tango 1 y
--   Tango 2 se pasan a SÍ desde Maestros → Líneas DESPUÉS de instalar (así rige desde ese momento; ver deploy/T-1253_INSTALAR.md).
--   No usa nada que SQL Server Express no tenga.
-- Versión: 1.0
-- Requiere: T-798 (31-38: mnt.ABM_Lineas y mnt.CAM_Paradas con SuperaUmbral). Va después del 48 (el 49 es de la T-1217, opcional).
-- Idempotente: se puede ejecutar más de una vez (hace sólo lo que falta).
-- Correr ANTES de publicar la API de este paquete (la API anterior no conoce las columnas nuevas pero no las rompe: son NULL).
--   sqlcmd -C -I -b -f 65001
-- Deshacer: 50_t1253_detencion_solo_rodillo_rollback.sql.
-- ==============================================================================

USE [PSAG_Mantenimiento]
GO

SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

IF OBJECT_ID(N'mnt.ABM_Lineas', N'U') IS NULL OR COL_LENGTH(N'mnt.CAM_Paradas', N'SuperaUmbral') IS NULL
BEGIN
    RAISERROR(N'Faltan mnt.ABM_Lineas o mnt.CAM_Paradas.SuperaUmbral: correr antes los scripts de T-798 (31-38).', 16, 1);
    SET NOEXEC ON;
END
GO

SET NOCOUNT ON;
GO

-- ============================================================================
-- 1. Tilde por línea (T-1253)
-- ============================================================================
IF COL_LENGTH(N'mnt.ABM_Lineas', N'DetencionSoloRodilloDesde') IS NULL
BEGIN
    ALTER TABLE [mnt].[ABM_Lineas] ADD [DetencionSoloRodilloDesde] DATETIMEOFFSET NULL;
    PRINT 'Columna ABM_Lineas.DetencionSoloRodilloDesde agregada (todas las líneas en NO).';
END
ELSE
    PRINT 'Columna ABM_Lineas.DetencionSoloRodilloDesde ya existía.';
GO

-- ============================================================================
-- 2. Snapshot en cada parada de cámara (T-1253)
-- ============================================================================
IF COL_LENGTH(N'mnt.CAM_Paradas', N'NoCuentaSoloRodillo') IS NULL
BEGIN
    ALTER TABLE [mnt].[CAM_Paradas] ADD [NoCuentaSoloRodillo] BIT NULL;
    PRINT 'Columna CAM_Paradas.NoCuentaSoloRodillo agregada (las paradas registradas quedan en NULL: cuentan como siempre).';
END
ELSE
    PRINT 'Columna CAM_Paradas.NoCuentaSoloRodillo ya existía.';
GO

-- ============================================================================
-- 3. Velocidad máxima de la máquina por línea (T-1251 ajuste)
-- ============================================================================
IF COL_LENGTH(N'mnt.ABM_Lineas', N'VelocidadMaximaMetrosMinuto') IS NULL
BEGIN
    ALTER TABLE [mnt].[ABM_Lineas] ADD [VelocidadMaximaMetrosMinuto] DECIMAL(6,1) NULL;
    PRINT 'Columna ABM_Lineas.VelocidadMaximaMetrosMinuto agregada (vacía = 700 m/min).';
END
ELSE
    PRINT 'Columna ABM_Lineas.VelocidadMaximaMetrosMinuto ya existía.';
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_ABM_Lineas_VelocidadMaxima' AND parent_object_id = OBJECT_ID(N'mnt.ABM_Lineas'))
BEGIN
    EXEC sys.sp_executesql N'ALTER TABLE [mnt].[ABM_Lineas] ADD CONSTRAINT [CK_ABM_Lineas_VelocidadMaxima] CHECK ([VelocidadMaximaMetrosMinuto] IS NULL OR ([VelocidadMaximaMetrosMinuto] >= 100 AND [VelocidadMaximaMetrosMinuto] <= 2000));';
    PRINT 'CHECK CK_ABM_Lineas_VelocidadMaxima creado.';
END
GO

SET NOEXEC OFF;
GO
