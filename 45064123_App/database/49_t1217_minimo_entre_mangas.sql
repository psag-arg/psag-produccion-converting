-- ==============================================================================
-- Script: 49_t1217_minimo_entre_mangas.sql
-- Descripción: T-1217 — Mínimo entre mangas por línea + producto (opcional; pisa el de la cámara).
--   Pedido de Emiliano (22/12/2026, desde planta): el mínimo entre mangas es fijo por cámara (SegundosMinimosEntrePasos de
--   la calibración, default 2,0 s) y en una misma línea hay productos con ritmos muy distintos (Tango 3, T3-CAM28: producto
--   rápido 55 mangas/min ≈ 1,1 s entre mangas; Maxirollo 200 ≈ 19/min ≈ 3,2 s; mínimo de la cámara 3 s).
--   mnt.PRD_ParametrosLineaProducto, columna nueva:
--     SegundosMinimosEntreMangas DECIMAL(4,2) NULL   (NULL o 0 = usa el de la cámara; si no, de 0,1 a 60 s, mismo rango que
--                                                    la calibración de la cámara)
--   CHECK CK_PRD_ParametrosLineaProducto_MinimoEntreMangas (misma regla que MinimoEntreMangasReglas y la configuración de EF).
--   NO carga valores: todas las filas quedan NULL (usan el de la cámara, como hoy). Los valores por línea + producto se
--   cargan desde Maestros → Parámetros línea + producto cuando se definan.
--   Sin snapshot en el tramo (PRD_TurnosProduccionProductos): el servicio de conteo necesita el valor VIGENTE (se corrige y
--   se aplica en caliente); no es un dato histórico de indicadores.
-- Versión: 1.0
-- Requiere: 32 (PRD_ParametrosLineaProducto). Va después del 48.
-- Idempotente: se puede ejecutar más de una vez (hace sólo lo que falta). Sin funciones de Enterprise (SQL Server Express).
-- Se puede correr con la API andando (la API anterior no conoce la columna y no la toca); la API nueva la necesita:
-- correrlo antes de publicar la API de este paquete.
--   sqlcmd -C -I -b -f 65001
-- Deshacer: 49_t1217_minimo_entre_mangas_rollback.sql.
-- ==============================================================================

USE [PSAG_Mantenimiento]
GO

SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

IF OBJECT_ID(N'mnt.PRD_ParametrosLineaProducto', N'U') IS NULL
BEGIN
    RAISERROR(N'Falta mnt.PRD_ParametrosLineaProducto: correr antes el 32.', 16, 1);
    SET NOEXEC ON;
END
GO

SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

-- ============================================================================
-- 1. Columna nueva (NULL: usa el mínimo de la cámara)
-- ============================================================================
IF COL_LENGTH(N'mnt.PRD_ParametrosLineaProducto', N'SegundosMinimosEntreMangas') IS NULL
BEGIN
    ALTER TABLE [mnt].[PRD_ParametrosLineaProducto] ADD [SegundosMinimosEntreMangas] DECIMAL(4,2) NULL;
    PRINT 'Columna PRD_ParametrosLineaProducto.SegundosMinimosEntreMangas agregada (todas las filas NULL = usan el de la cámara).';
END
ELSE
    PRINT 'PRD_ParametrosLineaProducto.SegundosMinimosEntreMangas ya existía.';
GO

-- ============================================================================
-- 2. CHECK (mismas reglas que MinimoEntreMangasReglas y la configuración de EF)
-- ============================================================================
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_PRD_ParametrosLineaProducto_MinimoEntreMangas'
               AND parent_object_id = OBJECT_ID(N'mnt.PRD_ParametrosLineaProducto'))
    ALTER TABLE [mnt].[PRD_ParametrosLineaProducto] ADD CONSTRAINT [CK_PRD_ParametrosLineaProducto_MinimoEntreMangas] CHECK ([SegundosMinimosEntreMangas] IS NULL OR CAST([SegundosMinimosEntreMangas] AS FLOAT) = 0 OR CAST([SegundosMinimosEntreMangas] AS FLOAT) BETWEEN 0.1 AND 60);
GO

-- ============================================================================
-- Resumen: cuántas filas tienen mínimo propio (recién aplicado: ninguna)
-- ============================================================================
SELECT COUNT(*) AS [Parametros],
       SUM(CASE WHEN [SegundosMinimosEntreMangas] > 0 THEN 1 ELSE 0 END) AS [ConMinimoPropio]
FROM [mnt].[PRD_ParametrosLineaProducto];
GO
