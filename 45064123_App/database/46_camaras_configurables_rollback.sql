-- ==============================================================================
-- Script: 46_camaras_configurables_rollback.sql
-- Descripción: Deshace 46_camaras_configurables.sql.
--   Vuelve CAM_Camaras.Funcion: CONTEO si la cámara cuenta o detecta paradas, CALIDAD si no; recrea los CHECK
--   CK_CAM_Camaras_Funcion y CK_CAM_Camaras_PorFuncion del 36 y elimina las columnas nuevas (Cuenta, ControlaCalidad,
--   ModeloCalidadId, GrabadorId, StreamGrabador, RutaRtsp, CalibracionJson) y las tablas CAM_Grabadores y
--   CAM_ModelosCalidad.
--   ANTES de tocar nada verifica que cada cámara entre en el modelo viejo (CONTEO con magnitud y método, o CALIDAD sin
--   nada del conteo). Si alguna no entra (p. ej. una cámara que sólo detecta paradas, o que cuenta y controla calidad)
--   la lista y no cambia nada: corregila en Maestros → Cámaras o a mano y volvé a correrlo.
--   Lo que se pierde: grabadores, modelos de calidad, conexión y calibración cargadas en Maestros (se listan antes).
--   El servicio PSAG_ConteoCamara vuelve a usar sólo su appsettings: revisar que tenga la calibración de cada cámara.
-- Correr con la API detenida, ANTES de volver a publicar la API anterior.
--   sqlcmd -C -I -b -f 65001
-- ==============================================================================

USE [PSAG_Mantenimiento]
GO

SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF COL_LENGTH(N'mnt.CAM_Camaras', N'Cuenta') IS NOT NULL
BEGIN
    -- Cámaras que no entran en el modelo viejo.
    IF EXISTS (
        SELECT 1 FROM [mnt].[CAM_Camaras]
        WHERE NOT (
            (([Cuenta] = 1 OR [DetectaParadas] = 1) AND [Magnitud] IS NOT NULL AND [MetodoDeteccion] IS NOT NULL AND [ControlaCalidad] = 0)
            OR ([Cuenta] = 0 AND [DetectaParadas] = 0 AND [CreaDetenciones] = 0 AND [Magnitud] IS NULL AND [MetodoDeteccion] IS NULL
                AND [CantidadCarriles] IS NULL AND [UmbralDetencionSegundos] IS NULL AND [CuentaProduccionOficial] = 0)))
    BEGIN
        SELECT [CamaraId], [Codigo], [DetectaParadas], [Cuenta], [Magnitud], [MetodoDeteccion], [ControlaCalidad]
        FROM [mnt].[CAM_Camaras]
        WHERE NOT (
            (([Cuenta] = 1 OR [DetectaParadas] = 1) AND [Magnitud] IS NOT NULL AND [MetodoDeteccion] IS NOT NULL AND [ControlaCalidad] = 0)
            OR ([Cuenta] = 0 AND [DetectaParadas] = 0 AND [CreaDetenciones] = 0 AND [Magnitud] IS NULL AND [MetodoDeteccion] IS NULL
                AND [CantidadCarriles] IS NULL AND [UmbralDetencionSegundos] IS NULL AND [CuentaProduccionOficial] = 0));
        RAISERROR(N'Estas cámaras no entran en el modelo de antes del 46 (CONTEO o CALIDAD). No se cambió nada.', 16, 1);
        SET NOEXEC ON;
    END
END
GO

-- Lo que se pierde (para dejarlo anotado).
IF OBJECT_ID(N'mnt.CAM_Grabadores', N'U') IS NOT NULL
    SELECT N'Grabador que se elimina' AS [Aviso], [Codigo], [Nombre], [Host], [PuertoRtsp], [Credencial] FROM [mnt].[CAM_Grabadores];
IF COL_LENGTH(N'mnt.CAM_Camaras', N'CalibracionJson') IS NOT NULL
    EXEC sys.sp_executesql N'
        SELECT N''Conexión/calibración que se pierde'' AS [Aviso], [Codigo], [GrabadorId], [StreamGrabador], [RutaRtsp], [CalibracionJson]
        FROM [mnt].[CAM_Camaras]
        WHERE [GrabadorId] IS NOT NULL OR [StreamGrabador] IS NOT NULL OR [RutaRtsp] IS NOT NULL OR [CalibracionJson] IS NOT NULL;';
GO

BEGIN TRANSACTION;

IF COL_LENGTH(N'mnt.CAM_Camaras', N'Funcion') IS NULL
BEGIN
    ALTER TABLE [mnt].[CAM_Camaras] ADD [Funcion] NVARCHAR(10) NULL;
    EXEC sys.sp_executesql N'
        UPDATE [mnt].[CAM_Camaras]
        SET [Funcion] = CASE WHEN [Cuenta] = 1 OR [DetectaParadas] = 1 THEN N''CONTEO'' ELSE N''CALIDAD'' END;
        ALTER TABLE [mnt].[CAM_Camaras] ALTER COLUMN [Funcion] NVARCHAR(10) NOT NULL;
        ALTER TABLE [mnt].[CAM_Camaras] ADD CONSTRAINT [CK_CAM_Camaras_Funcion] CHECK ([Funcion] IN (''CONTEO'', ''CALIDAD''));
        ALTER TABLE [mnt].[CAM_Camaras] ADD CONSTRAINT [CK_CAM_Camaras_PorFuncion] CHECK (
            ([Funcion] = ''CONTEO'' AND [Magnitud] IS NOT NULL AND [MetodoDeteccion] IS NOT NULL AND ([CreaDetenciones] = 0 OR [DetectaParadas] = 1))
            OR ([Funcion] = ''CALIDAD'' AND [Magnitud] IS NULL AND [MetodoDeteccion] IS NULL AND [CantidadCarriles] IS NULL
                AND [DetectaParadas] = 0 AND [CreaDetenciones] = 0 AND [UmbralDetencionSegundos] IS NULL AND [CuentaProduccionOficial] = 0));';
    PRINT 'CAM_Camaras.Funcion restaurada con sus CHECK.';
END

IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_CAM_Camaras_Funciones' AND parent_object_id = OBJECT_ID(N'mnt.CAM_Camaras'))
    ALTER TABLE [mnt].[CAM_Camaras] DROP CONSTRAINT [CK_CAM_Camaras_Funciones];
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_CAM_Camaras_Stream' AND parent_object_id = OBJECT_ID(N'mnt.CAM_Camaras'))
    ALTER TABLE [mnt].[CAM_Camaras] DROP CONSTRAINT [CK_CAM_Camaras_Stream];
IF EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_CAM_Camaras_CAM_Grabadores_GrabadorId')
    ALTER TABLE [mnt].[CAM_Camaras] DROP CONSTRAINT [FK_CAM_Camaras_CAM_Grabadores_GrabadorId];
IF EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_CAM_Camaras_CAM_ModelosCalidad_ModeloCalidadId')
    ALTER TABLE [mnt].[CAM_Camaras] DROP CONSTRAINT [FK_CAM_Camaras_CAM_ModelosCalidad_ModeloCalidadId];
IF EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'mnt.CAM_Camaras') AND name = N'IX_CAM_Camaras_GrabadorId')
    DROP INDEX [IX_CAM_Camaras_GrabadorId] ON [mnt].[CAM_Camaras];
IF EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'mnt.CAM_Camaras') AND name = N'IX_CAM_Camaras_ModeloCalidadId')
    DROP INDEX [IX_CAM_Camaras_ModeloCalidadId] ON [mnt].[CAM_Camaras];
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_CAM_Camaras_Cuenta')
    ALTER TABLE [mnt].[CAM_Camaras] DROP CONSTRAINT [DF_CAM_Camaras_Cuenta];
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_CAM_Camaras_ControlaCalidad')
    ALTER TABLE [mnt].[CAM_Camaras] DROP CONSTRAINT [DF_CAM_Camaras_ControlaCalidad];

IF COL_LENGTH(N'mnt.CAM_Camaras', N'Cuenta') IS NOT NULL ALTER TABLE [mnt].[CAM_Camaras] DROP COLUMN [Cuenta];
IF COL_LENGTH(N'mnt.CAM_Camaras', N'ControlaCalidad') IS NOT NULL ALTER TABLE [mnt].[CAM_Camaras] DROP COLUMN [ControlaCalidad];
IF COL_LENGTH(N'mnt.CAM_Camaras', N'ModeloCalidadId') IS NOT NULL ALTER TABLE [mnt].[CAM_Camaras] DROP COLUMN [ModeloCalidadId];
IF COL_LENGTH(N'mnt.CAM_Camaras', N'GrabadorId') IS NOT NULL ALTER TABLE [mnt].[CAM_Camaras] DROP COLUMN [GrabadorId];
IF COL_LENGTH(N'mnt.CAM_Camaras', N'StreamGrabador') IS NOT NULL ALTER TABLE [mnt].[CAM_Camaras] DROP COLUMN [StreamGrabador];
IF COL_LENGTH(N'mnt.CAM_Camaras', N'RutaRtsp') IS NOT NULL ALTER TABLE [mnt].[CAM_Camaras] DROP COLUMN [RutaRtsp];
IF COL_LENGTH(N'mnt.CAM_Camaras', N'CalibracionJson') IS NOT NULL ALTER TABLE [mnt].[CAM_Camaras] DROP COLUMN [CalibracionJson];

IF OBJECT_ID(N'mnt.CAM_Grabadores', N'U') IS NOT NULL DROP TABLE [mnt].[CAM_Grabadores];
IF OBJECT_ID(N'mnt.CAM_ModelosCalidad', N'U') IS NOT NULL DROP TABLE [mnt].[CAM_ModelosCalidad];

COMMIT TRANSACTION;
PRINT 'Rollback del 46 terminado.';
GO
