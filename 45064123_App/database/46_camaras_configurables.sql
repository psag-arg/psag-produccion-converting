-- ==============================================================================
-- Script: 46_camaras_configurables.sql
-- Descripción: Cámaras configurables desde Maestros → Cámaras (pedido de Emiliano, reunión del 01/12/2026): conectar,
--   calibrar y elegir qué hace cada cámara sin programar ni tocar el appsettings del servicio PSAG_ConteoCamara.
--   1. mnt.CAM_Grabadores: grabadores (NVR) con host y puerto RTSP. SIN credenciales: cada grabador dice el nombre del
--      archivo .env que el servicio lee en el servidor (C:\PSAG\secretos\<credencial>.env), y el servicio sólo usa esa
--      clave si el host del archivo es el mismo que el del grabador.
--   2. mnt.CAM_ModelosCalidad: qué defecto detecta una cámara de calidad (lista desplegable). Los carga el desarrollo
--      por script cuando cada modelo está hecho. Se cargan los dos primeros, EN_DESARROLLO:
--        FALTANTE_PAQUETE_BOLSON (falta un paquete dentro del bolsón) y FALTANTE_ROLLO_PAQUETE (falta un rollo en el paquete).
--   3. mnt.CAM_Camaras, columnas nuevas:
--        Cuenta, ControlaCalidad (BIT): con DetectaParadas, las tres funciones combinables (antes: Funcion CONTEO o CALIDAD).
--        ModeloCalidadId (FK a CAM_ModelosCalidad), GrabadorId (FK a CAM_Grabadores), StreamGrabador (PRINCIPAL/SECUNDARIO),
--        RutaRtsp (sólo la ruta, sin usuario ni host), CalibracionJson (zonas y umbrales; NULL = la del appsettings).
--      Migración: Cuenta = 1 donde Funcion = 'CONTEO'; ControlaCalidad = 1 donde Funcion = 'CALIDAD'. Nada más cambia:
--      grabador, ruta y calibración quedan en NULL (el servicio sigue con su appsettings hasta que se carguen en Maestros).
--      Después elimina Funcion con sus CHECK (CK_CAM_Camaras_Funcion y CK_CAM_Camaras_PorFuncion) y crea
--      CK_CAM_Camaras_Funciones (mismas reglas que CamaraReglas.MotivoInvalida) y CK_CAM_Camaras_Stream.
--      La respuesta de GET api/camaras/configuracion sigue trayendo "funcion" (calculada): un servicio de conteo de antes
--      de este script sigue andando igual.
-- Versión: 1.0
-- Requiere: 36 (CAM_Camaras). Va después del 45.
-- Idempotente: se puede ejecutar más de una vez (hace sólo lo que falta). Lo que toca datos va en transacción.
-- Correr con la API detenida (la API anterior escribe Funcion), antes de publicar la API de este paquete.
--   sqlcmd -C -I -b -f 65001
-- Deshacer: 46_camaras_configurables_rollback.sql.
-- ==============================================================================

USE [PSAG_Mantenimiento]
GO

SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

IF OBJECT_ID(N'mnt.CAM_Camaras', N'U') IS NULL
BEGIN
    RAISERROR(N'Falta mnt.CAM_Camaras: correr antes el 36.', 16, 1);
    SET NOEXEC ON;
END
GO

SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

-- ============================================================================
-- 1. CAM_Grabadores
-- ============================================================================
IF OBJECT_ID(N'mnt.CAM_Grabadores', N'U') IS NULL
BEGIN
    CREATE TABLE [mnt].[CAM_Grabadores] (
        [GrabadorId] INT IDENTITY(1,1) NOT NULL,
        [Codigo] NVARCHAR(30) NOT NULL,
        [Nombre] NVARCHAR(100) NOT NULL,
        [Host] NVARCHAR(100) NOT NULL,
        [PuertoRtsp] INT NOT NULL CONSTRAINT [DF_CAM_Grabadores_PuertoRtsp] DEFAULT 554,
        [Credencial] NVARCHAR(40) NOT NULL,
        [Activo] BIT NOT NULL CONSTRAINT [DF_CAM_Grabadores_Activo] DEFAULT 1,
        [FechaHoraCreacion] DATETIMEOFFSET NOT NULL CONSTRAINT [DF_CAM_Grabadores_FechaHoraCreacion] DEFAULT SYSDATETIMEOFFSET(),
        [FechaHoraModificacion] DATETIMEOFFSET NOT NULL CONSTRAINT [DF_CAM_Grabadores_FechaHoraModificacion] DEFAULT SYSDATETIMEOFFSET(),
        [CreadoPorUsuarioId] NVARCHAR(450) NOT NULL,
        [ModificadoPorUsuarioId] NVARCHAR(450) NOT NULL,
        CONSTRAINT [PK_CAM_Grabadores] PRIMARY KEY ([GrabadorId]),
        CONSTRAINT [CK_CAM_Grabadores_Puerto] CHECK ([PuertoRtsp] BETWEEN 1 AND 65535)
    );
    CREATE UNIQUE INDEX [UX_CAM_Grabadores_Codigo] ON [mnt].[CAM_Grabadores] ([Codigo]);
    PRINT 'Tabla mnt.CAM_Grabadores creada.';
END
ELSE
    PRINT 'Tabla mnt.CAM_Grabadores ya existía.';
GO

-- ============================================================================
-- 2. CAM_ModelosCalidad (y los dos primeros modelos)
-- ============================================================================
IF OBJECT_ID(N'mnt.CAM_ModelosCalidad', N'U') IS NULL
BEGIN
    CREATE TABLE [mnt].[CAM_ModelosCalidad] (
        [ModeloCalidadId] INT IDENTITY(1,1) NOT NULL,
        [Codigo] NVARCHAR(50) NOT NULL,
        [Nombre] NVARCHAR(100) NOT NULL,
        [Descripcion] NVARCHAR(500) NULL,
        [Estado] NVARCHAR(20) NOT NULL,
        [Activo] BIT NOT NULL CONSTRAINT [DF_CAM_ModelosCalidad_Activo] DEFAULT 1,
        [FechaHoraCreacion] DATETIMEOFFSET NOT NULL CONSTRAINT [DF_CAM_ModelosCalidad_FechaHoraCreacion] DEFAULT SYSDATETIMEOFFSET(),
        [FechaHoraModificacion] DATETIMEOFFSET NOT NULL CONSTRAINT [DF_CAM_ModelosCalidad_FechaHoraModificacion] DEFAULT SYSDATETIMEOFFSET(),
        [CreadoPorUsuarioId] NVARCHAR(450) NOT NULL,
        [ModificadoPorUsuarioId] NVARCHAR(450) NOT NULL,
        CONSTRAINT [PK_CAM_ModelosCalidad] PRIMARY KEY ([ModeloCalidadId]),
        CONSTRAINT [CK_CAM_ModelosCalidad_Estado] CHECK ([Estado] IN ('EN_DESARROLLO', 'DISPONIBLE'))
    );
    CREATE UNIQUE INDEX [UX_CAM_ModelosCalidad_Codigo] ON [mnt].[CAM_ModelosCalidad] ([Codigo]);
    PRINT 'Tabla mnt.CAM_ModelosCalidad creada.';
END
ELSE
    PRINT 'Tabla mnt.CAM_ModelosCalidad ya existía.';
GO

INSERT INTO [mnt].[CAM_ModelosCalidad] ([Codigo], [Nombre], [Descripcion], [Estado], [CreadoPorUsuarioId], [ModificadoPorUsuarioId])
SELECT v.[Codigo], v.[Nombre], v.[Descripcion], N'EN_DESARROLLO', N'SCRIPT-46', N'SCRIPT-46'
FROM (VALUES
    (N'FALTANTE_PAQUETE_BOLSON', N'Falta un paquete en el bolsón',
     N'Detecta un bolsón al que le falta un paquete. Primer modelo de calidad (reunión del 01/12/2026); sirve igual para Tango 2, 3 y 5.'),
    (N'FALTANTE_ROLLO_PAQUETE', N'Falta un rollo en el paquete',
     N'Detecta un paquete con menos rollos de los que lleva (p. ej. 3 en vez de 4).')
) AS v ([Codigo], [Nombre], [Descripcion])
WHERE NOT EXISTS (SELECT 1 FROM [mnt].[CAM_ModelosCalidad] m WHERE m.[Codigo] = v.[Codigo]);
PRINT CONCAT('Modelos de calidad agregados: ', @@ROWCOUNT);
GO

-- ============================================================================
-- 3. CAM_Camaras: columnas nuevas
-- ============================================================================
IF COL_LENGTH(N'mnt.CAM_Camaras', N'Cuenta') IS NULL
    ALTER TABLE [mnt].[CAM_Camaras] ADD [Cuenta] BIT NOT NULL CONSTRAINT [DF_CAM_Camaras_Cuenta] DEFAULT 0;
GO
IF COL_LENGTH(N'mnt.CAM_Camaras', N'ControlaCalidad') IS NULL
    ALTER TABLE [mnt].[CAM_Camaras] ADD [ControlaCalidad] BIT NOT NULL CONSTRAINT [DF_CAM_Camaras_ControlaCalidad] DEFAULT 0;
GO
IF COL_LENGTH(N'mnt.CAM_Camaras', N'ModeloCalidadId') IS NULL
    ALTER TABLE [mnt].[CAM_Camaras] ADD [ModeloCalidadId] INT NULL
        CONSTRAINT [FK_CAM_Camaras_CAM_ModelosCalidad_ModeloCalidadId] FOREIGN KEY REFERENCES [mnt].[CAM_ModelosCalidad] ([ModeloCalidadId]);
GO
IF COL_LENGTH(N'mnt.CAM_Camaras', N'GrabadorId') IS NULL
    ALTER TABLE [mnt].[CAM_Camaras] ADD [GrabadorId] INT NULL
        CONSTRAINT [FK_CAM_Camaras_CAM_Grabadores_GrabadorId] FOREIGN KEY REFERENCES [mnt].[CAM_Grabadores] ([GrabadorId]);
GO
IF COL_LENGTH(N'mnt.CAM_Camaras', N'StreamGrabador') IS NULL
    ALTER TABLE [mnt].[CAM_Camaras] ADD [StreamGrabador] NVARCHAR(10) NULL;
GO
IF COL_LENGTH(N'mnt.CAM_Camaras', N'RutaRtsp') IS NULL
    ALTER TABLE [mnt].[CAM_Camaras] ADD [RutaRtsp] NVARCHAR(200) NULL;
GO
IF COL_LENGTH(N'mnt.CAM_Camaras', N'CalibracionJson') IS NULL
    ALTER TABLE [mnt].[CAM_Camaras] ADD [CalibracionJson] NVARCHAR(MAX) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'mnt.CAM_Camaras') AND name = N'IX_CAM_Camaras_GrabadorId')
    CREATE INDEX [IX_CAM_Camaras_GrabadorId] ON [mnt].[CAM_Camaras] ([GrabadorId]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'mnt.CAM_Camaras') AND name = N'IX_CAM_Camaras_ModeloCalidadId')
    CREATE INDEX [IX_CAM_Camaras_ModeloCalidadId] ON [mnt].[CAM_Camaras] ([ModeloCalidadId]);
GO

-- ============================================================================
-- 4. Funcion → Cuenta / ControlaCalidad, y se elimina Funcion con sus CHECK. Todo o nada.
-- ============================================================================
IF COL_LENGTH(N'mnt.CAM_Camaras', N'Funcion') IS NOT NULL
BEGIN
    BEGIN TRANSACTION;

    -- Funcion se lee con SQL dinámico: en una re-ejecución ya no existe y el lote no compilaría.
    EXEC sys.sp_executesql N'
        UPDATE [mnt].[CAM_Camaras]
        SET [Cuenta] = CASE WHEN [Funcion] = N''CONTEO'' THEN 1 ELSE 0 END,
            [ControlaCalidad] = CASE WHEN [Funcion] = N''CALIDAD'' THEN 1 ELSE 0 END;
        PRINT CONCAT(''Cámaras migradas a las funciones combinables: '', @@ROWCOUNT);';

    IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_CAM_Camaras_PorFuncion' AND parent_object_id = OBJECT_ID(N'mnt.CAM_Camaras'))
        ALTER TABLE [mnt].[CAM_Camaras] DROP CONSTRAINT [CK_CAM_Camaras_PorFuncion];
    IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_CAM_Camaras_Funcion' AND parent_object_id = OBJECT_ID(N'mnt.CAM_Camaras'))
        ALTER TABLE [mnt].[CAM_Camaras] DROP CONSTRAINT [CK_CAM_Camaras_Funcion];

    -- Por las dudas: cualquier otra restricción o default que dependa de Funcion.
    DECLARE @Sql NVARCHAR(MAX) = N'';
    SELECT @Sql = @Sql + N'ALTER TABLE [mnt].[CAM_Camaras] DROP CONSTRAINT ' + QUOTENAME(d.[name]) + N';'
    FROM sys.default_constraints d
    INNER JOIN sys.columns c ON c.[object_id] = d.[parent_object_id] AND c.[column_id] = d.[parent_column_id]
    WHERE d.[parent_object_id] = OBJECT_ID(N'mnt.CAM_Camaras') AND c.[name] = N'Funcion';
    IF @Sql <> N'' EXEC sys.sp_executesql @Sql;

    ALTER TABLE [mnt].[CAM_Camaras] DROP COLUMN [Funcion];
    PRINT 'Columna CAM_Camaras.Funcion eliminada (reemplazada por Cuenta y ControlaCalidad).';

    COMMIT TRANSACTION;
END
ELSE
    PRINT 'CAM_Camaras.Funcion ya no existe: sin cambios.';
GO

-- ============================================================================
-- 5. CHECK nuevos (mismas reglas que CamaraReglas.MotivoInvalida y la configuración de EF)
-- ============================================================================
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_CAM_Camaras_Stream' AND parent_object_id = OBJECT_ID(N'mnt.CAM_Camaras'))
    ALTER TABLE [mnt].[CAM_Camaras] ADD CONSTRAINT [CK_CAM_Camaras_Stream]
        CHECK ([StreamGrabador] IS NULL OR [StreamGrabador] IN ('PRINCIPAL', 'SECUNDARIO'));
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_CAM_Camaras_Funciones' AND parent_object_id = OBJECT_ID(N'mnt.CAM_Camaras'))
BEGIN
    -- Datos que no cumplen (no debería haber: se migra desde el CHECK viejo). Se listan y no se crea el CHECK.
    IF EXISTS (
        SELECT 1 FROM [mnt].[CAM_Camaras]
        WHERE NOT (
            ([CreaDetenciones] = 0 OR [DetectaParadas] = 1)
            AND ([Cuenta] = 1 OR ([Magnitud] IS NULL AND [CuentaProduccionOficial] = 0))
            AND ([Cuenta] = 0 OR [Magnitud] IS NOT NULL)
            AND (([Cuenta] = 0 AND [DetectaParadas] = 0) OR [MetodoDeteccion] IS NOT NULL)
            AND ([Cuenta] = 1 OR [DetectaParadas] = 1 OR ([MetodoDeteccion] IS NULL AND [CantidadCarriles] IS NULL AND [CalibracionJson] IS NULL))
            AND ([DetectaParadas] = 1 OR [UmbralDetencionSegundos] IS NULL)
            AND ([ControlaCalidad] = 1 OR [ModeloCalidadId] IS NULL)))
    BEGIN
        -- Un umbral cargado en una cámara que no detecta paradas no se usaba: se limpia (es el único caso posible desde el 36).
        UPDATE [mnt].[CAM_Camaras] SET [UmbralDetencionSegundos] = NULL
        WHERE [DetectaParadas] = 0 AND [UmbralDetencionSegundos] IS NOT NULL;
        PRINT CONCAT('Umbral limpiado en cámaras que no detectan paradas: ', @@ROWCOUNT);
    END

    ALTER TABLE [mnt].[CAM_Camaras] ADD CONSTRAINT [CK_CAM_Camaras_Funciones] CHECK (
        ([CreaDetenciones] = 0 OR [DetectaParadas] = 1)
        AND ([Cuenta] = 1 OR ([Magnitud] IS NULL AND [CuentaProduccionOficial] = 0))
        AND ([Cuenta] = 0 OR [Magnitud] IS NOT NULL)
        AND (([Cuenta] = 0 AND [DetectaParadas] = 0) OR [MetodoDeteccion] IS NOT NULL)
        AND ([Cuenta] = 1 OR [DetectaParadas] = 1 OR ([MetodoDeteccion] IS NULL AND [CantidadCarriles] IS NULL AND [CalibracionJson] IS NULL))
        AND ([DetectaParadas] = 1 OR [UmbralDetencionSegundos] IS NULL)
        AND ([ControlaCalidad] = 1 OR [ModeloCalidadId] IS NULL));
    PRINT 'CHECK CK_CAM_Camaras_Funciones creado.';
END
GO

-- ============================================================================
-- Resumen
-- ============================================================================
SELECT [Codigo], [Nombre], [Habilitada], [DetectaParadas], [CreaDetenciones], [Cuenta], [Magnitud], [MetodoDeteccion],
       [ControlaCalidad], [GrabadorId], [NumeroCanalGrabador], CASE WHEN [CalibracionJson] IS NULL THEN N'appsettings' ELSE N'Maestros' END AS [Calibracion]
FROM [mnt].[CAM_Camaras]
ORDER BY [Codigo];
GO
