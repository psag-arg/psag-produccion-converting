-- ==============================================================================
-- Script: 50_t1253_detencion_solo_rodillo_rollback.sql
-- Descripción: Deshace 50_t1253_detencion_solo_rodillo.sql (T-1253).
--   Elimina mnt.ABM_Lineas.DetencionSoloRodilloDesde, mnt.CAM_Paradas.NoCuentaSoloRodillo y (T-1251 ajuste)
--   mnt.ABM_Lineas.VelocidadMaximaMetrosMinuto con su CHECK. No borra filas.
--   Lo que se pierde (se lista antes): qué líneas tenían el tilde y desde cuándo, y la marca de las paradas que no contaron.
--   Con la API anterior esas paradas (rodillo girando) vuelven a verse como microcortes (o como paradas largas sin detención);
--   las detenciones que no se crearon no aparecen (la API anterior no las crea hacia atrás). Hacer respaldo antes.
-- Idempotente. Correr con la API detenida, ANTES de volver a publicar la API anterior.
--   sqlcmd -C -I -b -f 65001
-- ==============================================================================

USE [PSAG_Mantenimiento]
GO

SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
SET NOCOUNT ON;
GO

-- Lo que se pierde (para dejarlo anotado).
IF COL_LENGTH(N'mnt.ABM_Lineas', N'DetencionSoloRodilloDesde') IS NOT NULL
    EXEC sys.sp_executesql N'
        SELECT N''Líneas con "solo rodillo" que se pierde'' AS [Aviso], [LineaId], [Nombre], [DetencionSoloRodilloDesde]
        FROM [mnt].[ABM_Lineas] WHERE [DetencionSoloRodilloDesde] IS NOT NULL;';
IF COL_LENGTH(N'mnt.ABM_Lineas', N'VelocidadMaximaMetrosMinuto') IS NOT NULL
    EXEC sys.sp_executesql N'
        SELECT N''Velocidad máxima cargada que se pierde'' AS [Aviso], [LineaId], [Nombre], [VelocidadMaximaMetrosMinuto]
        FROM [mnt].[ABM_Lineas] WHERE [VelocidadMaximaMetrosMinuto] IS NOT NULL;';
IF COL_LENGTH(N'mnt.CAM_Paradas', N'NoCuentaSoloRodillo') IS NOT NULL
    EXEC sys.sp_executesql N'
        SELECT N''Paradas que no contaban (vuelven a contar)'' AS [Aviso], COUNT(*) AS [Cantidad], MIN([FechaHoraInicio]) AS [Desde], MAX([FechaHoraInicio]) AS [Hasta]
        FROM [mnt].[CAM_Paradas] WHERE [NoCuentaSoloRodillo] = 1;';
GO

IF COL_LENGTH(N'mnt.CAM_Paradas', N'NoCuentaSoloRodillo') IS NOT NULL
BEGIN
    ALTER TABLE [mnt].[CAM_Paradas] DROP COLUMN [NoCuentaSoloRodillo];
    PRINT 'Columna CAM_Paradas.NoCuentaSoloRodillo eliminada.';
END
GO

IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_ABM_Lineas_VelocidadMaxima' AND parent_object_id = OBJECT_ID(N'mnt.ABM_Lineas'))
    ALTER TABLE [mnt].[ABM_Lineas] DROP CONSTRAINT [CK_ABM_Lineas_VelocidadMaxima];
GO
IF COL_LENGTH(N'mnt.ABM_Lineas', N'VelocidadMaximaMetrosMinuto') IS NOT NULL
BEGIN
    ALTER TABLE [mnt].[ABM_Lineas] DROP COLUMN [VelocidadMaximaMetrosMinuto];
    PRINT 'Columna ABM_Lineas.VelocidadMaximaMetrosMinuto eliminada.';
END
GO

IF COL_LENGTH(N'mnt.ABM_Lineas', N'DetencionSoloRodilloDesde') IS NOT NULL
BEGIN
    ALTER TABLE [mnt].[ABM_Lineas] DROP COLUMN [DetencionSoloRodilloDesde];
    PRINT 'Columna ABM_Lineas.DetencionSoloRodilloDesde eliminada.';
END
GO
