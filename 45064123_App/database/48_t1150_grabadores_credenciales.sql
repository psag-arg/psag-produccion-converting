-- ==============================================================================
-- Script: 48_t1150_grabadores_credenciales.sql
-- Descripción: T-1150 — ABM de grabadores con host, credenciales y tipo por grabador, sin depender de un único nvr.env.
--   Diagnóstico (T-789): el servicio PSAG_ConteoCamara usaba un solo archivo de credenciales y rechazaba todo grabador
--   cuyo host no fuera el de ese archivo, así que no andaban Tango 1 ni Tango 3. Con este script cada grabador tiene lo suyo:
--   mnt.CAM_Grabadores, columnas nuevas:
--     Tipo              NVARCHAR(10) NOT NULL DEFAULT 'NVR'  (CHECK CK_CAM_Grabadores_Tipo: NVR = cámaras IP, DVR = analógicas)
--     Usuario           NVARCHAR(100) NULL                    (usuario del grabador)
--     ClaveCifrada      NVARCHAR(MAX) NULL                    (clave cifrada por la API con ASP.NET Core Data Protection;
--                                                              NUNCA en claro: la API la cifra con llaves que están en el
--                                                              servidor de la API, fuera de la base)
--     PlantillaRutaRtsp NVARCHAR(200) NULL                    (sólo DVR: ruta con {canal}, {stream}, {subtipo}; NULL = Hikvision)
--   Credencial (el nombre del archivo .env del servidor, del 46) pasa a NULL: queda de respaldo. Los grabadores que ya
--   existen no cambian (siguen con su archivo, Tipo = NVR) hasta que se les cargue usuario y clave en Maestros.
--   CHECK nuevos: CK_CAM_Grabadores_Credenciales (usuario y clave van juntos, y hay usuario o archivo) y
--   CK_CAM_Grabadores_Plantilla (la plantilla sólo en un DVR). Mismas reglas que CamaraReglas.MotivoGrabadorInvalido y EF.
--   No toca datos de otras tablas. No hay claves en este script.
-- Versión: 1.0
-- Requiere: 46 (CAM_Grabadores). Va después del 47.
-- Idempotente: se puede ejecutar más de una vez (hace sólo lo que falta).
-- Correr con la API detenida (la API anterior no conoce las columnas nuevas pero no las rompe; la nueva las necesita),
-- antes de publicar la API de este paquete.
--   sqlcmd -C -I -b -f 65001
-- Deshacer: 48_t1150_grabadores_credenciales_rollback.sql.
-- ==============================================================================

USE [PSAG_Mantenimiento]
GO

SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

IF OBJECT_ID(N'mnt.CAM_Grabadores', N'U') IS NULL
BEGIN
    RAISERROR(N'Falta mnt.CAM_Grabadores: correr antes el 46.', 16, 1);
    SET NOEXEC ON;
END
GO

SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

-- ============================================================================
-- 1. Columnas nuevas
-- ============================================================================
IF COL_LENGTH(N'mnt.CAM_Grabadores', N'Tipo') IS NULL
BEGIN
    ALTER TABLE [mnt].[CAM_Grabadores] ADD [Tipo] NVARCHAR(10) NOT NULL CONSTRAINT [DF_CAM_Grabadores_Tipo] DEFAULT N'NVR';
    PRINT 'Columna CAM_Grabadores.Tipo agregada (los existentes quedan NVR).';
END
GO
IF COL_LENGTH(N'mnt.CAM_Grabadores', N'Usuario') IS NULL
BEGIN
    ALTER TABLE [mnt].[CAM_Grabadores] ADD [Usuario] NVARCHAR(100) NULL;
    PRINT 'Columna CAM_Grabadores.Usuario agregada.';
END
GO
IF COL_LENGTH(N'mnt.CAM_Grabadores', N'ClaveCifrada') IS NULL
BEGIN
    ALTER TABLE [mnt].[CAM_Grabadores] ADD [ClaveCifrada] NVARCHAR(MAX) NULL;
    PRINT 'Columna CAM_Grabadores.ClaveCifrada agregada.';
END
GO
IF COL_LENGTH(N'mnt.CAM_Grabadores', N'PlantillaRutaRtsp') IS NULL
BEGIN
    ALTER TABLE [mnt].[CAM_Grabadores] ADD [PlantillaRutaRtsp] NVARCHAR(200) NULL;
    PRINT 'Columna CAM_Grabadores.PlantillaRutaRtsp agregada.';
END
GO

-- ============================================================================
-- 2. Credencial (archivo .env) pasa a opcional: es el respaldo
-- ============================================================================
IF EXISTS (SELECT 1 FROM sys.columns WHERE [object_id] = OBJECT_ID(N'mnt.CAM_Grabadores') AND [name] = N'Credencial' AND is_nullable = 0)
BEGIN
    ALTER TABLE [mnt].[CAM_Grabadores] ALTER COLUMN [Credencial] NVARCHAR(40) NULL;
    PRINT 'CAM_Grabadores.Credencial ahora admite NULL (archivo .env de respaldo).';
END
ELSE
    PRINT 'CAM_Grabadores.Credencial ya admitía NULL.';
GO

-- ============================================================================
-- 3. CHECK (mismas reglas que CamaraReglas y la configuración de EF)
-- ============================================================================
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_CAM_Grabadores_Tipo' AND parent_object_id = OBJECT_ID(N'mnt.CAM_Grabadores'))
    ALTER TABLE [mnt].[CAM_Grabadores] ADD CONSTRAINT [CK_CAM_Grabadores_Tipo] CHECK ([Tipo] IN ('NVR', 'DVR'));
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_CAM_Grabadores_Credenciales' AND parent_object_id = OBJECT_ID(N'mnt.CAM_Grabadores'))
    ALTER TABLE [mnt].[CAM_Grabadores] ADD CONSTRAINT [CK_CAM_Grabadores_Credenciales] CHECK (
        (([Usuario] IS NULL AND [ClaveCifrada] IS NULL) OR ([Usuario] IS NOT NULL AND [ClaveCifrada] IS NOT NULL))
        AND ([Usuario] IS NOT NULL OR [Credencial] IS NOT NULL));
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_CAM_Grabadores_Plantilla' AND parent_object_id = OBJECT_ID(N'mnt.CAM_Grabadores'))
    ALTER TABLE [mnt].[CAM_Grabadores] ADD CONSTRAINT [CK_CAM_Grabadores_Plantilla] CHECK ([PlantillaRutaRtsp] IS NULL OR [Tipo] = 'DVR');
GO

-- ============================================================================
-- Resumen (sin claves: sólo si hay una cargada)
-- ============================================================================
SELECT [Codigo], [Nombre], [Tipo], [Host], [PuertoRtsp], [Credencial], [Usuario],
       CASE WHEN [ClaveCifrada] IS NULL THEN N'no' ELSE N'sí' END AS [ClaveCargada], [PlantillaRutaRtsp], [Activo]
FROM [mnt].[CAM_Grabadores]
ORDER BY [Codigo];
GO
