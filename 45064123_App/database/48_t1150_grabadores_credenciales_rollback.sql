-- ==============================================================================
-- Script: 48_t1150_grabadores_credenciales_rollback.sql
-- Descripción: Deshace 48_t1150_grabadores_credenciales.sql (T-1150).
--   Elimina de mnt.CAM_Grabadores las columnas nuevas (Tipo, Usuario, ClaveCifrada, PlantillaRutaRtsp) con sus CHECK y
--   default, y vuelve Credencial a NOT NULL. No toca otras tablas ni borra grabadores.
--   Lo que se pierde (se lista antes, sin claves): tipo, usuario, clave cifrada y plantilla de cada grabador. Las claves
--   cargadas en Maestros hay que volver a ponerlas en un archivo .env por grabador en el servidor del servicio.
--   Un grabador sin archivo de credenciales (sólo usuario y clave en la base) queda con Credencial = 'nvr' (el archivo
--   de siempre): se lista para revisarlo. Con la API anterior, el servicio sólo lo usa si el host del archivo es el del
--   grabador (como antes del 48).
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

-- Lo que se pierde (para dejarlo anotado). Nunca la clave: sólo si había una.
IF COL_LENGTH(N'mnt.CAM_Grabadores', N'Usuario') IS NOT NULL
    EXEC sys.sp_executesql N'
        SELECT N''Credenciales/tipo que se pierden'' AS [Aviso], [Codigo], [Host], [Tipo], [Usuario],
               CASE WHEN [ClaveCifrada] IS NULL THEN N''no'' ELSE N''sí'' END AS [TeniaClave], [PlantillaRutaRtsp], [Credencial]
        FROM [mnt].[CAM_Grabadores]
        WHERE [Usuario] IS NOT NULL OR [ClaveCifrada] IS NOT NULL OR [PlantillaRutaRtsp] IS NOT NULL OR [Tipo] <> N''NVR'' OR [Credencial] IS NULL;';
GO

BEGIN TRANSACTION;

IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_CAM_Grabadores_Credenciales' AND parent_object_id = OBJECT_ID(N'mnt.CAM_Grabadores'))
    ALTER TABLE [mnt].[CAM_Grabadores] DROP CONSTRAINT [CK_CAM_Grabadores_Credenciales];
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_CAM_Grabadores_Plantilla' AND parent_object_id = OBJECT_ID(N'mnt.CAM_Grabadores'))
    ALTER TABLE [mnt].[CAM_Grabadores] DROP CONSTRAINT [CK_CAM_Grabadores_Plantilla];
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_CAM_Grabadores_Tipo' AND parent_object_id = OBJECT_ID(N'mnt.CAM_Grabadores'))
    ALTER TABLE [mnt].[CAM_Grabadores] DROP CONSTRAINT [CK_CAM_Grabadores_Tipo];
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_CAM_Grabadores_Tipo')
    ALTER TABLE [mnt].[CAM_Grabadores] DROP CONSTRAINT [DF_CAM_Grabadores_Tipo];

-- Credencial vuelve a NOT NULL: los que no tienen archivo quedan con 'nvr'.
IF EXISTS (SELECT 1 FROM sys.columns WHERE [object_id] = OBJECT_ID(N'mnt.CAM_Grabadores') AND [name] = N'Credencial' AND is_nullable = 1)
BEGIN
    UPDATE [mnt].[CAM_Grabadores] SET [Credencial] = N'nvr' WHERE [Credencial] IS NULL;
    PRINT CONCAT('Grabadores sin archivo de credenciales que quedan con nvr: ', @@ROWCOUNT);
    ALTER TABLE [mnt].[CAM_Grabadores] ALTER COLUMN [Credencial] NVARCHAR(40) NOT NULL;
END

IF COL_LENGTH(N'mnt.CAM_Grabadores', N'Tipo') IS NOT NULL ALTER TABLE [mnt].[CAM_Grabadores] DROP COLUMN [Tipo];
IF COL_LENGTH(N'mnt.CAM_Grabadores', N'Usuario') IS NOT NULL ALTER TABLE [mnt].[CAM_Grabadores] DROP COLUMN [Usuario];
IF COL_LENGTH(N'mnt.CAM_Grabadores', N'ClaveCifrada') IS NOT NULL ALTER TABLE [mnt].[CAM_Grabadores] DROP COLUMN [ClaveCifrada];
IF COL_LENGTH(N'mnt.CAM_Grabadores', N'PlantillaRutaRtsp') IS NOT NULL ALTER TABLE [mnt].[CAM_Grabadores] DROP COLUMN [PlantillaRutaRtsp];

COMMIT TRANSACTION;
PRINT 'Rollback del 48 terminado.';
GO
