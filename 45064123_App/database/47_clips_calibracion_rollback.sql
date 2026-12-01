-- ==============================================================================
-- Script: 47_clips_calibracion_rollback.sql
-- Descripción: Deshace 47_clips_calibracion.sql (elimina mnt.CAM_ClipsCalibracion). Los videos de la carpeta
--   Camaras:CarpetaClips quedan huérfanos: borrarlos a mano si se quiere (no son datos de negocio).
-- Volver antes a la API anterior.
-- ==============================================================================

USE [PSAG_Mantenimiento]
GO

IF OBJECT_ID(N'mnt.CAM_ClipsCalibracion', N'U') IS NOT NULL
BEGIN
    DROP TABLE [mnt].[CAM_ClipsCalibracion];
    PRINT 'Tabla mnt.CAM_ClipsCalibracion eliminada.';
END
GO
