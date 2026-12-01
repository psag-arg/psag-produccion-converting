-- ==============================================================================
-- Script: 47_clips_calibracion.sql
-- Descripción: Calibración visual de cámaras desde Maestros → Cámaras (pedido de Francisco/Emiliano, 01/12/2026):
--   la Web pide un clip de 5 a 60 s de la cámara (en vivo o de la grabación), el servicio PSAG_ConteoCamara (el único
--   con las credenciales del grabador) lo baja con ffmpeg, lo pasa a H.264 y lo sube; la Web lo muestra con las zonas
--   encima para moverlas con el mouse.
--   mnt.CAM_ClipsCalibracion: una fila por cámara (el último pedido). No es un registro de negocio: cada pedido nuevo la
--   actualiza. El video va a disco (Camaras:CarpetaClips de la API; por defecto App_Data\ClipsCamaras), con nombre
--   generado; al llegar uno nuevo se borra el anterior. Sólo se sirve por GET api/camaras/{id}/clip (con sesión).
-- Versión: 1.0
-- Requiere: 46. Idempotente. Se puede correr con la API andando (la tabla es nueva).
--   sqlcmd -C -I -b -f 65001
-- Deshacer: 47_clips_calibracion_rollback.sql.
-- ==============================================================================

USE [PSAG_Mantenimiento]
GO

SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

IF COL_LENGTH(N'mnt.CAM_Camaras', N'CalibracionJson') IS NULL
BEGIN
    RAISERROR(N'Falta el 46 (cámaras configurables): correrlo antes.', 16, 1);
    SET NOEXEC ON;
END
GO

IF OBJECT_ID(N'mnt.CAM_ClipsCalibracion', N'U') IS NULL
BEGIN
    CREATE TABLE [mnt].[CAM_ClipsCalibracion] (
        [CamaraId] INT NOT NULL,
        [Estado] NVARCHAR(10) NOT NULL,
        [PedidoId] UNIQUEIDENTIFIER NOT NULL,
        [PedidoPorUsuarioId] NVARCHAR(450) NOT NULL,
        [FechaHoraPedido] DATETIMEOFFSET NOT NULL,
        [Desde] DATETIMEOFFSET NULL,
        [Segundos] INT NOT NULL,
        [FechaHoraClip] DATETIMEOFFSET NULL,
        [Archivo] NVARCHAR(100) NULL,
        [Bytes] INT NULL,
        [AnchoOriginal] INT NULL,
        [AltoOriginal] INT NULL,
        [Error] NVARCHAR(400) NULL,
        CONSTRAINT [PK_CAM_ClipsCalibracion] PRIMARY KEY ([CamaraId]),
        CONSTRAINT [FK_CAM_ClipsCalibracion_CAM_Camaras_CamaraId] FOREIGN KEY ([CamaraId]) REFERENCES [mnt].[CAM_Camaras] ([CamaraId]),
        CONSTRAINT [CK_CAM_ClipsCalibracion_Estado] CHECK ([Estado] IN ('PEDIDO', 'LISTO', 'ERROR')),
        CONSTRAINT [CK_CAM_ClipsCalibracion_Segundos] CHECK ([Segundos] BETWEEN 5 AND 60)
    );
    PRINT 'Tabla mnt.CAM_ClipsCalibracion creada.';
END
ELSE
    PRINT 'Tabla mnt.CAM_ClipsCalibracion ya existía.';
GO
