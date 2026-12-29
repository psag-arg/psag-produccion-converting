-- ==============================================================================
-- Script: 49_t1217_minimo_entre_mangas_rollback.sql
-- Descripción: Deshace 49_t1217_minimo_entre_mangas.sql (T-1217).
--   Elimina de mnt.PRD_ParametrosLineaProducto la columna SegundosMinimosEntreMangas con su CHECK. No borra parámetros
--   ni toca otras tablas. Lo que se pierde (se lista antes): el mínimo entre mangas cargado por línea + producto; las
--   cámaras vuelven a usar siempre su propio mínimo (calibración de Maestros → Cámaras o appsettings del servicio).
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
SET XACT_ABORT ON;
GO

-- Lo que se pierde (para dejarlo anotado).
IF COL_LENGTH(N'mnt.PRD_ParametrosLineaProducto', N'SegundosMinimosEntreMangas') IS NOT NULL
    EXEC sys.sp_executesql N'
        SELECT N''Mínimo entre mangas que se pierde'' AS [Aviso], p.[ParametroLineaProductoId], p.[LineaId], p.[ProductoMaestroId],
               p.[VigenteDesde], p.[SegundosMinimosEntreMangas]
        FROM [mnt].[PRD_ParametrosLineaProducto] p
        WHERE p.[SegundosMinimosEntreMangas] IS NOT NULL;';
GO

BEGIN TRANSACTION;

IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_PRD_ParametrosLineaProducto_MinimoEntreMangas'
           AND parent_object_id = OBJECT_ID(N'mnt.PRD_ParametrosLineaProducto'))
    ALTER TABLE [mnt].[PRD_ParametrosLineaProducto] DROP CONSTRAINT [CK_PRD_ParametrosLineaProducto_MinimoEntreMangas];

IF COL_LENGTH(N'mnt.PRD_ParametrosLineaProducto', N'SegundosMinimosEntreMangas') IS NOT NULL
    ALTER TABLE [mnt].[PRD_ParametrosLineaProducto] DROP COLUMN [SegundosMinimosEntreMangas];

COMMIT TRANSACTION;
PRINT 'Rollback del 49 terminado.';
GO
