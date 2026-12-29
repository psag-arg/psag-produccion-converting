# T-798 · Rediseño del modelo de producción: el evento Turno

Este documento cubre la **Fase 1 (diagnóstico)** y la **Fase 2 (diseño)**.

**v3 (21/11): aplica las decisiones de Emiliano. El punto de control está levantado y la ejecución en DEV es por etapas (2.13).**
La Fase 2 vigente es la sección 2 (v3). Las secciones 0 y 1 son el diagnóstico del v1, con los datos del cliente de la v2.

Base del análisis: `main` en `158d535`, más las ramas sin mergear T-783, T-784, T-785 y T-786.

**Versión 2 (21/11):** incorpora los datos del cliente que ya existían: el mail de Ferretti del 04/11 (T-607) y el de Francisco del 10/11 (T-779). Se usan como datos, no como preguntas. Los cambios están marcados con **[v2]**.

---

## 0. Resumen

- Hoy el eje del sistema es la **detención**. El "turno" es solo una etiqueta (`TurnoId` + `Fecha`) que cada tabla calcula por su
  cuenta a partir de la hora. No existe **la instancia** "Tango 2, T2 del 12/11". Por eso nadie puede responder qué se
  produjo, con qué producto, quién operó y con qué eficiencia.
- Propuesta: un evento **`TurnosProduccion`** (línea + definición de turno + fecha de producción), con estas tablas hijas:
  - **operadores** (relevos; absorbe T-783);
  - **tramos de producto** (con snapshot del objetivo);
  - **producción declarada** (dato oficial, separado del conteo crudo);
  - las **detenciones**.
- El objetivo pasa al **producto maestro por línea**, con vigencia. Las cámaras salen de `PuntosControlCalidad` a una tabla
  propia, **`CamarasConteo`**, que es la única fuente de verdad de si la cámara está habilitada.
- Tres decisiones del cliente cambian los números:
  - objetivo de un turno que no dura 8 h;
  - relación entre manga y bolsón;
  - quién valida el conteo de la cámara.
  
  Van en la sección 2.9 con opciones.

### Correcciones al estado descrito en el pedido

| El pedido dice | En el código |
|---|---|
| "No hay tabla de productos" | **Sí existe `mnt.Productos`** (Código, Nombre, Descripción, Orden), con `mnt.LineasProductos`. La usan Control de Proceso (`EstandaresParametro`, `RegistrosProceso.ProductoId`) y Calidad (`RegistrosCalidad.ProductoId`). En producción el script 24 cargó **`HIGIENICO 30 MTS`** en Tango 2, con 54 estándares. Es una lista plana: no tiene maestro/SKU, ni objetivos, ni metros. |
| `mnt.Turnos` = T1/T2/T3 | Es **global, no por línea**. Cada línea solo elige, por día de la semana, cuáles corre (`CalendarioLinea` + `CalendarioLineaTurno`). La búsqueda del turno por hora toma el primer turno que contiene la hora. **No admite esquemas distintos por línea.** |
| T-783, T-784, T-785 y T-786 | Ninguna está en `main` ni en producción: son ramas. En DEV corren juntas, en la integración local. |

### Datos del cliente incorporados [v2]

| Dato | Valor | Fuente | Uso en el diseño |
|---|---|---|---|
| Turnos de Tango 2 | T1 05–13, T2 13–21, T3 21–05 (**8 h cada uno**) | Francisco 10/11, confirmado por Emiliano | `DefinicionesTurno` de Tango 2. **En producción el T3 está cargado de 21 a 06** (por eso el día suma 25 h, T-541): la migración lo corrige a 21–05. |
| Rollos por manga (tronco), SH 30 | **28** | Ferretti 04/11 | `ProductosMaestro.RollosPorManga`. SH 50: **sin dato** (abierto). |
| Metros por manga (tronco) | 30 m en SH 30 (largo del tronco = largo de cada rollo que sale de él) | Ferretti 04/11 | `ProductosMaestro.MetrosPorManga`. Velocidad = mangas/min × metros por manga. |
| Velocidad normal de marcha de Tango 2 | ~~670 m/min~~ → **calculada** (T-1216) | Ferretti 04/11; Emiliano 22/12 | Desde T-1216 la referencia del gráfico es la velocidad esperada del parámetro línea + producto: mangas objetivo × metros por manga ÷ minutos del turno (SH 30: 11.200 × 30 ÷ 480 = 700 m/min). Ver sección T-1216. |
| Producto habitual | SH 30 el 95 % del tiempo | Ferretti 04/11 | Los cambios de producto son raros: el tramo único es el caso normal. |
| Qué cuenta la máquina | Troncos o mangas, no rollos de la cortadora | Ferretti 04/11 | La magnitud oficial de Tango 2 es **MANGAS**. Los rollos de la cámara 09 quedan como dato de control. |
| Producción real típica | 9.000–9.500 mangas por turno (11.200 = 100 %) | Ferretti 04/11 | Eficiencia típica esperada: **80–85 %**. Sirve para validar el cálculo. |
| Empalme de bobina madre | Automático: baja la velocidad, se descarta un tronco, **no es detención** | Ferretti 04/11 | Coincide con T-784 (empalme ≠ parada). Ferretti pide declarar solo lo de más de 5 min; para Emiliano (20/11) toda microparada se registra y el reporte decide. |
| Paquetes por bolsón | **Un solo lugar**: es el contenido del SKU bolsón y lo controla la cámara 3 de calidad (embolsadora, T-608/T-613) | Orden 21/11 | `ProductosSku.PaquetesPorBolson` (ver 2.2). |
| Hipótesis **a confirmar** (no es dato) | 28 rollos ÷ 4 por paquete = 7 paquetes por manga, así que ≈ 12 paquetes por bolsón en SH 30 (11.200 × 7 ÷ 6.500) y ≈ 10 en SH 50 (si también tiene 28 rollos) | Orden 21/11 | Pregunta abierta 5. **No se carga.** |

---

## 1. FASE 1 – Diagnóstico

### 1.1 Modelo actual (lo relevante para producción)

```mermaid
erDiagram
    Lineas ||--o{ Equipos : tiene
    Lineas ||--o{ CalendarioLinea : "plan por vigencia"
    CalendarioLinea ||--o{ CalendarioLineaTurno : "día de la semana → turno"
    Turnos ||--o{ CalendarioLineaTurno : ""
    Lineas ||--o{ TiemposProgramadosDia : "excepción de horas del día"
    Lineas ||--o{ UsuariosLineas : "usuario ↔ línea (+turno)"
    Turnos |o--o{ UsuariosLineas : "turno habitual"
    Lineas ||--o{ LineasProductos : ""
    Productos ||--o{ LineasProductos : ""
    Productos ||--o{ EstandaresParametro : "estándar por línea+producto"
    Lineas ||--o{ RegistrosProceso : ""
    Turnos ||--o{ RegistrosProceso : "TurnoId + Fecha"
    Productos |o--o{ RegistrosProceso : "opcional"
    Lineas ||--o{ PuntosControlCalidad : "cámaras + puntos de calidad"
    PuntosControlCalidad ||--o{ ConteosCamaraMinuto : ""
    PuntosControlCalidad ||--o{ ParadasCamara : ""
    PuntosControlCalidad ||--o{ AlertasCamara : ""
    PuntosControlCalidad ||--o{ RegistrosCalidad : "defectos T-611"
    Turnos |o--o{ ConteosCamaraMinuto : "TurnoId por hora"
    Turnos |o--o{ ParadasCamara : "TurnoId por hora"
    Lineas ||--o{ Detenciones : ""
    Turnos ||--o{ Detenciones : "FK_Detenciones_Turnos"
    UsuariosLineas |o--o{ Detenciones : "FK_Detenciones_UsuariosLineas (maquinista)"
    PuntosControlCalidad |o--o{ Detenciones : "cámara que la creó"
```

| Dato | Dónde | De dónde sale |
|---|---|---|
| Turno de una detención | `Detenciones.TurnoId` + `Fecha` | Manual: de la hora desde, del turno fijo del maquinista o de la hora actual (`DetencionCargaReglas.ElegirFuenteTurno`). Cámara: de la hora de parada. `Fecha`: manual = la tipeada; cámara = la fecha de la parada. |
| Maquinista de una detención | `Detenciones.UsuarioLineaId` → `UsuariosLineas` | Copia de la asignación (confirmada en T-783, o fija). |
| Producción | `ConteosCamaraMinuto.Rollos` (cámara 09 = rollos, cámara 10 = **mangas**) | Servicio de cámara, minuto a minuto. `TurnoId` calculado por hora. `LineaId` copiado del punto. |
| Objetivo | `PuntosControlCalidad.ObjetivoPorHora` × horas programadas del turno | Por cámara, fijo, sin producto. |
| Horas programadas | `CalendarioLinea` (+ `CalendarioLineaTurno`) + `TiemposProgramadosDia` | `TiempoProgramadoCalculador` (por día) y `EficienciaCamaraCalculador.MinutosProgramadosTurno` (por turno). |
| Indisponibilidad | Σ `Detenciones.MinutosEfectivos` del mes ÷ minutos programados del mes | `DashboardService.ObtenerIndisponibilidadAsync`. |
| Acumulado del turno | Detenciones con `TurnoId` = turno actual **y `Fecha` = hoy** | `DetencionesController.GetResumenTurno`. |
| Producto del turno | — | **No existe.** `RegistrosProceso.ProductoId` es opcional y es de otra cosa (control de proceso). |
| Estado de una cámara | `PuntosControlCalidad.Activo` **y** `appsettings(.local).json` → `Camaras[i].Activa` | Dos fuentes, unidas por `Codigo`. |

### 1.2 Problemas concretos

**El turno no existe como hecho**

1. **No hay instancia de turno.** Cada tabla "re-deriva" el turno con su propia regla: detenciones, conteos, paradas, registros de proceso y calidad. No se puede saber si un turno se trabajó, quién lo abrió ni cuándo empezó y terminó de verdad.
2. **"Fecha" significa cosas distintas.**
   - La eficiencia asigna el turno noche al día en que empieza.
   - `Detenciones.Fecha` guarda la fecha de la parada (después de medianoche, el día siguiente).
   - En las manuales, la fecha es la que se tipea.
   
   El mismo turno T3 queda partido en dos días según el reporte.
3. **El acumulado del turno pierde el T3**: filtra `Fecha = hoy`, así que después de medianoche no ve lo que pasó antes.
4. **Los turnos son globales.** No hay esquema por línea: un T3 de 9 h en una línea y de 8 h en otra es imposible. Si se cargan turnos que se superponen, `GetTurnoPorHoraAsync` toma el primero.
   - [v2] Ya pasó: en producción el T3 está cargado de 21 a 06 (el real es 21–05), el día suma 25 h (T-541) y entre las 05:00 y las 06:00 el turno queda ambiguo.

**Maquinista y usuarios**

5. **`UsuariosLineas` mezcla dos conceptos**: el permiso para operar en una línea (restricción del operario, validada en backend) y el maquinista habitual de un turno. El índice único usuario+línea impide dar dos turnos habituales.
6. **`Detenciones.UsuarioLineaId` apunta a una asignación editable.**
   - Si el admin cambia la línea o el turno de esa asignación (`PUT catalogos/maquinistas`), las detenciones históricas "cambian" de maquinista.
   - Por esa FK, una asignación usada no se puede borrar y se desactiva.
   - El maquinista es una persona en un momento: debería guardarse el usuario (snapshot), no la asignación.
7. **T-783 (rama)** agregó `MaquinistasTurno` (línea + turno + día) sin FK desde `Detenciones`, y copia el `UsuarioLineaId`. Es un evento turno a medias.

**Producto y objetivo**

8. **El objetivo está en la cámara** (`ObjetivoPorHora`), no en el producto. No puede variar entre SH 30 y SH 50.
9. **`Productos` es plano**: no distingue producto maestro de SKU, ni tiene metros por manga ni unidades por pack.
   - No se sabe si `HIGIENICO 30 MTS` (producción) es el mismo maestro que "HIGIÉNICO SH 30 mts x 4 – PH1 20".
10. **No hay producto por turno ni por tramo horario.** Velocidad (m/min) y eficiencia por producto no se pueden calcular.

**Cámaras y conteos**

11. **Nombres que engañan.**
    - `ConteosCamaraMinuto.Rollos` guarda mangas en la cámara 10.
    - `PuntosControlCalidad` guarda cámaras de producción.
    - "Puntos de control de proceso" en Maestros son `GruposParametro`.
    - `Detenciones.PuntoControlCalidadId` es en realidad "la cámara que la creó".
12. **`PuntosControlCalidad` mezcla dos cosas**: cámaras de conteo (método, umbrales, objetivo) y puntos de inspección de defectos (T-611). Cada uno usa la mitad de las columnas.
13. **Dos fuentes de verdad del estado de la cámara** (`Activo` en la tabla, `Activa` en appsettings). Ya se contradijeron con la cámara 10.
14. **El tipo de cámara se deduce.**
    - La línea de la cámara está por FK, pero el código lleva el prefijo `T2-` y se usa como convención.
    - La cantidad de carriles no está en ningún lado: se deduce de los datos (`Unidad` "1 carril = mangas").
15. **No se distingue "sin datos" de "producción cero"** en los reportes.
    - El minuto trae `SegundosSinSenal`, pero si no llega ningún minuto, el turno muestra 0.
    - No se ve cuándo fue el último dato de cada cámara (solo hay alertas de video congelado o sin video).
16. **El conteo crudo es el dato oficial.** No hay confirmación, corrección ni origen.

**Datos copiados**

17. `LineaId` está copiado en `ConteosCamaraMinuto`, `ParadasCamara`, `AlertasCamara` y `RegistrosCalidad`, cuando se deriva del punto. `TurnoId` se recalcula por fila.

**No escala a 5 líneas**

18. Además de 4, 8 y 13:
    - `ObjetivoPorHora` es uno solo por cámara;
    - la eficiencia toma una cámara como "la" producción de la línea;
    - las convenciones de código (`T2-CAM09`) son el único vínculo entre cámara y appsettings.

### 1.3 Preguntas que hoy el sistema no puede responder

1. ¿Qué produjo Tango 2 en el T2 del 12/11, **con qué producto** y con qué eficiencia?
2. ¿Quién operó Tango 2 el T3 del 19/11, hubo relevo, y a qué hora?
3. ¿Ese turno se trabajó? (¿o no hay datos porque la cámara estaba apagada?)
4. ¿Cuántas mangas por minuto, o qué velocidad en m/min, tuvo SH 50 la semana pasada?
5. ¿Cuánto tiempo de cambio de producto hubo en noviembre?
6. ¿El 0 de producción de un turno es cero real o falta de datos?
7. ¿Qué detenciones pasaron en el T3 del 19/11 completo (antes y después de medianoche) y cuánto suman?
8. ¿Qué cámaras están mandando datos ahora y cuál fue su último minuto?

---

## 2. FASE 2 – Diseño v3 (vigente)

> **v3 (21/11):** aplica las decisiones de Emiliano del 21/11. **Esta sección manda** sobre la v1 y la v2.
> Las secciones 0 y 1 (resumen y diagnóstico) siguen valiendo como diagnóstico.

### 2.0 Qué cambió respecto del v1

| # | v1 / v2 | v3 (decisión de Emiliano) |
|---|---|---|
| 1 | Turnos por línea (`DefinicionesTurno` + `LineaId`) | **Turnos = ABM global** `ABM_Turnos` (T1 05–13, T2 13–21, T3 21–05), sin `LineaId`. La planta trabaja 24 h con 3 turnos iguales; cambia el operador, no la máquina. |
| 2 | Calendario de 2 tablas sin tocar | **Programación** = plan: `PRD_ProgramacionLinea` (versión por vigencia) + `PRD_ProgramacionLineaTurnos` (día de la semana × turno). Se mantienen las 2 tablas: ver 2.3. `PRD_ExcepcionesHorasDia` es la excepción por fecha. |
| 3 | `ObjetivosProduccion` aparte de `LineasProductos` | **Una sola parametrización** `PRD_ParametrosLineaProducto` (habilitado + objetivos por turno, con vigencia) = **PRESUPUESTO**. `PRD_ProduccionesTurno` = **REAL**. |
| 4 | `ProductosSku` opcional | `ABM_ProductosSku` con FK **NOT NULL** al maestro y **jerarquía BOLSON / PALLET** (paquetes por bolsón, bolsones por pallet; aceptan nulo). |
| 5 | Nombres sin prefijo | **Prefijo por módulo** (`ABM_`, `PRD_`, `CAM_`, `DET_`, `MNT_`, `CPR_`, `INS_`, `CAL_`, `CFG_`). Mapeo completo en 2.2. |
| 6 | `CamarasConteo` separada de los puntos de calidad | **Un solo maestro de cámaras** `CAM_Camaras` (el dispositivo) con su **función** (CONTEO o CALIDAD). `CAL_PuntosControl` **referencia** la cámara. Ver 2.4. |
| 7 | Magnitudes MANGAS / BOLSONES / ROLLOS | **MANGAS, ROLLOS, PAQUETES, BOLSONES, PALLETS**. Sin dato: "sin datos", nunca 0 %. |
| 8 | Detenciones sin clasificar | `ABM_TiposFalla.CuentaParaIndicadores` (parametrizable): si la detención de ese tipo cuenta para indisponibilidad y eficiencia (no programada) o no (programada). |
| 9 | Metros por manga y "x 4" en duda | **Confirmado por Emiliano**: metros por manga = 30 / 50 y "x 4" = **rollos por paquete**. Rollos por manga 28 en SH 30 (Ferretti); el resto se deja en nulo. |
| 10 | Datos de prueba: recomendación | **Decidido: opción B** (convertir con turnos inferidos, sin inventar producto). |
| 11 | Punto de control | **Levantado**: se ejecuta en DEV por etapas (2.10). |

### 2.1 Principios (se mantienen)

- El eje es `PRD_TurnosProduccion` (transacción, no ABM). Toda detención, conteo, parada, registro de proceso y de calidad cuelga de un turno de producción.
- Presupuesto (`PRD_ParametrosLineaProducto` y la programación) **vs.** real (`PRD_TurnosProduccion` + `PRD_ProduccionesTurno` + `DET_Detenciones`).
- Snapshot de lo que puede cambiar (objetivo, metros, minutos programados, operador). Insert-only en lo transaccional; borrado lógico donde ya existe.
- Un dato en un solo lugar (paquetes por bolsón: en el SKU bolsón; también lo usa la cámara 3 de calidad).
- Nombres que no engañan (`Rollos` → `Cantidad`; la magnitud la da la cámara).
- Esquema SQL: sigue siendo `mnt` (`mnt.ABM_Lineas`). `AspNet*` y `Auditoria` no se renombran.

### 2.2 Mapeo de nombres: tablas

| Módulo | Tabla actual | Tabla nueva | Cambio |
|---|---|---|---|
| Maestros | `Lineas` | `ABM_Lineas` | Renombre |
| Maestros | `Equipos` | `ABM_Equipos` | Renombre |
| Maestros | `Turnos` | `ABM_Turnos` | Renombre. **Datos: T3 21–06 → 21–05**; T1 05–13 y T2 13–21. |
| Maestros | `Productos` | `ABM_ProductosMaestro` | Renombre + columnas (2.5) |
| Maestros | — | `ABM_ProductosSku` | **Nueva** |
| Maestros | `TiposFalla` | `ABM_TiposFalla` | Renombre + `CuentaParaIndicadores` |
| Maestros | `DetallesFalla` | `ABM_DetallesFalla` | Renombre |
| Maestros | `UsuariosLineas` | `ABM_OperadoresLinea` | Renombre: **habilitación** del usuario en la línea (y turno habitual opcional). Ya no es el "maquinista" histórico. |
| Producción | `CalendariosLinea` | `PRD_ProgramacionLinea` | Renombre (versión del plan por vigencia) |
| Producción | `CalendariosLineaTurnos` | `PRD_ProgramacionLineaTurnos` | Renombre |
| Producción | `TiemposProgramadosDia` | `PRD_ExcepcionesHorasDia` | Renombre (excepción por fecha) |
| Producción | `LineasProductos` | `PRD_ParametrosLineaProducto` | **Transforma**: se le suman vigencia y objetivos (presupuesto) |
| Producción | — | `PRD_TurnosProduccion` | **Nueva** (eje) |
| Producción | `MaquinistasTurno` (T-783, no desplegada) | `PRD_TurnosProduccionOperadores` | **Reemplaza** (relevos) |
| Producción | — | `PRD_TurnosProduccionProductos` | **Nueva** (tramos de producto) |
| Producción | — | `PRD_ProduccionesTurno` | **Nueva** (real oficial) |
| Cámaras | filas de cámara de `PuntosControlCalidad` | `CAM_Camaras` | **Nueva** (maestro único de cámaras) |
| Cámaras | `ConteosCamaraMinuto` | `CAM_ConteosMinuto` | Renombre + columnas |
| Cámaras | `ParadasCamara` | `CAM_Paradas` | Renombre + columnas (incluye la marca de umbral de T-784) |
| Cámaras | `AlertasCamara` | `CAM_Alertas` | Renombre + columnas |
| Detenciones | `Detenciones` | `DET_Detenciones` | Renombre + columnas (2.7) |
| Detenciones | `DetencionesEstadoHistorial` | `DET_HistorialEstados` | Renombre |
| Detenciones | `DetencionesNotas` | `DET_Notas` | Renombre |
| Detenciones | `AnalisisCambios` | `DET_AnalisisCambios` | Renombre |
| Detenciones | `AnalisisAdjuntos` | `DET_AnalisisAdjuntos` | Renombre |
| Detenciones | `ReglasAnalisis` | `DET_ReglasAnalisis` | Renombre |
| Tareas de mantenimiento | `TareasMantenimiento` | `MNT_Tareas` | Renombre |
| Control de Proceso | `GruposParametro` | `CPR_GruposParametro` | Renombre |
| Control de Proceso | `Parametros` | `CPR_Parametros` | Renombre |
| Control de Proceso | `EstandaresParametro` | `CPR_Estandares` | Renombre |
| Control de Proceso | `RegistrosProceso` | `CPR_Registros` | Renombre + `TurnoProduccionId` |
| Control de Proceso | `RegistrosProcesoDetalle` | `CPR_RegistrosDetalle` | Renombre |
| Inspecciones | `PlanesInspeccion` | `INS_Planes` | Renombre |
| Inspecciones | `ItemsPlanInspeccion` | `INS_ItemsPlan` | Renombre |
| Inspecciones | `EjecucionesInspeccion` | `INS_Ejecuciones` | Renombre |
| Inspecciones | `EjecucionesInspeccionDetalle` | `INS_EjecucionesDetalle` | Renombre |
| Inspecciones | `HallazgosNoOk` | `INS_HallazgosNoOk` | Renombre |
| Calidad | `PuntosControlCalidad` | `CAL_PuntosControl` | Renombre; **pierde** las columnas de cámara y **gana** `CamaraId` |
| Calidad | `TiposDefectoCalidad` | `CAL_TiposDefecto` | Renombre |
| Calidad | `RegistrosCalidad` | `CAL_Registros` | Renombre + `TurnoProduccionId`; `PuntoControlCalidadId` → `PuntoControlId` |
| Calidad | `RegistrosCalidadRevisiones` | `CAL_RegistrosRevisiones` | Renombre |
| — | `Auditoria`, `AspNet*` | sin cambio | Excepción pedida |

`CFG_` queda reservado: hoy no hay tablas de configuración del sistema fuera de Identity y `ABM_Turnos`. El ABM de turnos está en `/configuracion/turnos`, pero se lo deja en `ABM_` como pidió Emiliano.

### 2.3 Programación (plan) vs. turno de producción (real)

- **Plan**: `PRD_ProgramacionLinea` (`LineaId`, `VigenteDesde`, `Activo`) + `PRD_ProgramacionLineaTurnos` (`DiaSemana`, `TurnoId`).
  - Responde qué turnos de qué línea están programados cada día, desde qué fecha.
  - **Se mantienen 2 tablas** (no se reduce a 1) por dos razones. (a) Una versión **vacía** ("desde el 01/12 la línea no trabaja") necesita existir aunque no tenga turnos, y con una sola tabla no hay dónde ponerla. (b) El alta, la baja y la auditoría se hacen por versión.
  - Es la estructura que ya usan las horas programadas (T-541/542), con otro nombre.
- **Excepción por fecha**: `PRD_ExcepcionesHorasDia` (horas de un día puntual).
- Del plan salen:
  - `PRD_TurnosProduccion.MinutosProgramados` (snapshot al abrir el turno o al convertir datos);
  - la detección de **`SIN_APERTURA`**: turno programado, pasó su inicio más la tolerancia y nadie lo abrió.
- **Real**: `PRD_TurnosProduccion`.

### 2.4 Cámaras: maestro único vs. `CamarasConteo` separado (elección)

Se elige el **maestro único `CAM_Camaras`**, como propuso Emiliano. La cámara es un dispositivo: tiene canal, línea y equipo, y está habilitada o no, sea de conteo o de calidad. Separarlas duplicaba esos datos y dejaba dos lugares para decirle al servicio qué leer.

Las columnas que son solo del conteo quedan en nulo en las cámaras de calidad. Lo controla un CHECK por función.

| Columna | Tipo | Notas |
|---|---|---|
| `CamaraId` | INT PK | |
| `Codigo` | NVARCHAR(30) UNIQUE | Clave con el servicio (`appsettings` → `Camara`). Sin significado: la línea va por FK. |
| `Nombre` | NVARCHAR(100) | |
| `LineaId` | INT FK `ABM_Lineas` | |
| `EquipoId` | INT NULL FK `ABM_Equipos` | Equipo que ve. |
| `NumeroCanalGrabador` | INT NULL | 8, 9, 10. |
| `Funcion` | NVARCHAR(10) | `CONTEO` o `CALIDAD` (CHECK). |
| `Magnitud` | NVARCHAR(10) NULL | `MANGAS`, `ROLLOS`, `PAQUETES`, `BOLSONES`, `PALLETS`. Obligatoria si es CONTEO. |
| `CantidadCarriles` | TINYINT NULL | 4 en la 09, 1 en la 10 y la 8. |
| `DetectaParadas`, `CreaDetenciones` | BIT | Solo CONTEO. |
| `UmbralDetencionSegundos` | INT NULL | Un solo campo (30 a 14400). Reemplaza minutos y segundos. |
| `CuentaProduccionOficial` | BIT | La cámara que alimenta el real de su magnitud. Una por línea y magnitud (índice filtrado). Reemplaza `IncluirEnEficiencia` (T-785). |
| `Habilitada` | BIT | **Única fuente de verdad**: el servicio pide `GET api/camaras/configuracion` y corre solo las habilitadas. |
| `UltimoDatoRecibido` | DATETIMEOFFSET NULL | Se actualiza en cada lote. |
| `Activo` | BIT | Catálogo (borrado lógico). |

- `CAL_PuntosControl.CamaraId` (NULL FK): el punto de calidad **usa** una cámara, por ejemplo la cámara 3 de la embolsadora. No la duplica.
- `CAM_ConteosMinuto`, `CAM_Paradas` y `CAM_Alertas` cuelgan de `CamaraId`.
- `DET_Detenciones.CamaraId` indica la cámara que la creó.

### 2.5 Productos, SKU y parametrización (presupuesto)

**`ABM_ProductosMaestro`** (ex `Productos`; conserva los ids, así no se rompen los estándares de Control de Proceso)

| Columna | Tipo | Notas |
|---|---|---|
| `ProductoMaestroId` | INT PK | Ex `ProductoId`. |
| `Codigo`, `Nombre`, `Descripcion`, `Orden`, `Activo` | | Como hoy. |
| `TipoProducto` | NVARCHAR(30) NULL | Texto libre por ahora (pregunta abierta). |
| `MetrosPorManga` | DECIMAL(9,2) NULL | 30 / 50 (confirmado). Null si no se conoce. |
| `RollosPorManga` | INT NULL | 28 en SH 30; SH 50 = null. |
| `RollosPorPaquete` | INT NULL | El "x 4". |

**`ABM_ProductosSku`**

| Columna | Tipo | Notas |
|---|---|---|
| `ProductoSkuId` | INT PK | |
| `ProductoMaestroId` | INT **NOT NULL** FK | No existe un SKU sin maestro. |
| `CodigoSku` | NVARCHAR(50) UNIQUE | |
| `Descripcion` | NVARCHAR(200) | |
| `TipoSku` | NVARCHAR(10) | `BOLSON` o `PALLET` (CHECK). |
| `PaquetesPorBolson` | INT NULL | Solo BOLSON (CHECK). **Único lugar** del dato; también lo usa la cámara 3 de calidad. |
| `SkuContenidoId` | INT NULL FK self | Solo PALLET: el SKU bolsón que lleva. |
| `BolsonesPorPallet` | INT NULL | Solo PALLET (CHECK). |
| `Activo` | BIT | |

**`PRD_ParametrosLineaProducto`** (presupuesto; transforma `LineasProductos` y absorbe `ObjetivosProduccion`)

| Columna | Tipo | Notas |
|---|---|---|
| `ParametroLineaProductoId` | INT PK | |
| `LineaId` | INT FK | |
| `ProductoMaestroId` | INT FK | |
| `VigenteDesde` | DATE | Único (Línea, Producto, VigenteDesde). |
| `Habilitado` | BIT | Se puede producir en la línea (lo usa Control de Proceso para listar productos). |
| `MangasObjetivoTurno` | INT NULL | 11.200 / 6.720. |
| `BolsonesObjetivoTurno` | INT NULL | 6.500 / 4.700. Null = no se mide (sin datos). |
| `MinutosTurnoReferencia` | INT NOT NULL DEFAULT 480 | |

El vigente para una fecha es el registro con el mayor `VigenteDesde` menor o igual a esa fecha. Las filas actuales de `LineasProductos` se convierten en una fila con `VigenteDesde = 2026-01-01`, `Habilitado = 1` y sin objetivos.

### 2.6 Turno de producción y sus hijas

Igual que en el v1/v2 (2.2 y 2.5 de las versiones anteriores), con los nombres nuevos:

- **`PRD_TurnosProduccion`**: `LineaId`, `TurnoId` (de `ABM_Turnos`), `FechaProduccion` (día de inicio), `InicioProgramado`/`FinProgramado` (snapshot), `MinutosProgramados` (snapshot del plan), `InicioReal`/`FinReal`, `Estado` (`ABIERTO`, `CERRADO`, `CERRADO_AUTOMATICO`, `SIN_APERTURA`), `OrigenApertura` (`LOGIN`, `SUPERVISOR`, `SISTEMA`), quién lo abrió y quién lo cerró, `ObservacionCierre` y `RowVersion`.
  - Único (`LineaId`, `TurnoId`, `FechaProduccion`).
  - **Un solo ABIERTO por línea**: índice único filtrado.
- **`PRD_TurnosProduccionOperadores`**: relevos (operador = usuario, desde/hasta, origen, motivo, `AnuladoPorId`).
- **`PRD_TurnosProduccionProductos`**: tramos, con snapshot del objetivo (`MangasObjetivoTurno`, `BolsonesObjetivoTurno`, `MinutosTurnoReferencia`), `MetrosPorManga`, `ParametroLineaProductoId` usado, `ProductoSkuId` opcional, `AnuladoPorId`. **"A completar"**: un turno convertido o abierto por SISTEMA sin tramo de producto.
- **`PRD_ProduccionesTurno`**: real oficial por tramo y `Magnitud`. `CantidadCamara`, `MinutosConDatos`, `CantidadOficial`, `Origen` (`CAMARA`, `CAMARA_CORREGIDA`, `MANUAL`), `EstadoValidacion` (`PENDIENTE`, `VALIDADA`, `SIN_DATOS`) y `AnuladoPorId`.

**Reglas** (las de 2.5 de la v1, con los turnos globales):

(Desde el turno automático, ver 2.6 bis: el job abre y cierra el turno de máquina; las reglas 1, 3 y 5 quedan reemplazadas.)

1. Se abre en el login (T-783 rehecho) o por SISTEMA si llega un dato sin turno.
2. Un solo turno abierto por línea. Abrir el siguiente cierra el anterior (`CERRADO_AUTOMATICO`).
3. Cierre automático a `FinProgramado` + 30 min.
4. El T3 (21–05) es **un solo turno**, de `FechaProduccion` = día de las 21:00.
5. `SIN_APERTURA` si el turno está programado y pasó su inicio + 30 min sin apertura.
6. Fuera de programación: se abre igual, con `MinutosProgramados = 0`.

### 2.6 bis · Turno de máquina vs. sesión del operario (turno automático, 24/11, script 44)

**Concepto (definición de Emiliano).** El TURNO es un evento de la **máquina**, no del operario: a las 05:00 la TANGO 2 empieza
su turno productivo aunque nadie se loguee. Que un operario entre, salga o sea relevado son **novedades** de ese turno.
Todo lo que pasa en la máquina a las 13:05 es del T2, aunque nadie del T2 se haya logueado y aunque el del T1 siga en la app.
Las reglas 1, 3 y 5 de 2.6 quedan reemplazadas por esto.

**A. Turno automático** (`TurnosProduccionJob` → `TurnoProduccionService.ProcesarAsync`, cada minuto; nada de SQL Agent)

| # | Regla | Dónde |
|---|---|---|
| A.1 | A la hora de inicio, el job abre el turno de cada línea con ese turno **programado** (minutos > 0): `ABIERTO`, origen `SISTEMA`, `InicioReal = InicioProgramado`, **sin operador**. Ya no se genera `SIN_APERTURA` (los viejos quedan como historia: "Sin apertura (histórico)"). Idempotente. Si el job estuvo parado, abre **sólo el vigente**; los programados de las últimas 24 h que falten se crean ya terminados (`CERRADO_AUTOMATICO`, `FinReal = FinProgramado`). | `AbrirProgramadosAsync`, `TurnoProduccionReglas.CorrespondeAperturaAutomatica` |
| A.2 | Línea **no programada** en ese turno: no se abre sola. Si llega un dato (cámara, detención), la abre el SISTEMA como siempre (turno extra, sin producto). | `AsegurarTurnoAsync` |
| A.3 | **Producto heredado**: el turno que abre el sistema (programado) hereda el producto con que terminó el turno anterior de la línea (mirando hasta `TurnosProduccion:DiasHerenciaProducto` = 3 días): tramo nuevo desde el inicio, origen `HEREDADO`, con snapshot del parámetro **vigente a la fecha del turno nuevo**, **sin confirmar** (`ConfirmadoPorUsuarioId` null). Si el producto ya no tiene parámetro vigente y habilitado en la línea, no hereda. | `HeredarProductoAsync` |
| A.4 | Línea sin productos con objetivo: el turno se abre igual, con la alerta "TANGO 1 no tiene objetivos cargados: Maestros → Parámetros línea + producto". | `TurnoProduccionDto.Alertas`, `TableroTurnoDto.Alertas` |

**B. Cierre del turno de máquina vs. tolerancia del operario**

| # | Regla |
|---|---|
| B.5 | El turno de máquina cierra a la hora de fin exacta (`FinReal = FinProgramado`, `CERRADO_AUTOMATICO`) y el siguiente abre en ese mismo instante. Nunca dos ABIERTOS por línea (índice único). Los tramos de **producto** terminan en `FinReal`; el tramo del **operador no** (es su sesión). |
| B.6 | **Tolerancia del operario**, por turno: `ABM_Turnos.ToleranciaCierreOperadorMinutos` (default 30 = el valor que tenía `ToleranciaCierreAutomaticoMinutos`; 0–240; Configuración → Turnos). Durante la tolerancia el operario del turno que cerró puede declarar y corregir **las detenciones de su turno** y "terminar su turno". Vencida, el job le cierra el tramo (`Hasta = FinReal`) y el obligado vuelve a *Inicio de turno*. `TurnosProduccion:ToleranciaCierreAutomaticoMinutos` queda sólo como margen para corregir tramos y cambiar producto; `ToleranciaSinAperturaMinutos` ya no se usa. |
| B.7 | **"Lo pisa"**: si el operario entra al turno siguiente y el anterior sigue abierto (el job no corrió), el anterior se cierra con `FinReal = FinProgramado` y se abre el nuevo. **Interpretación**: el operario anterior conserva su tolerancia — vence por tiempo (fin + tolerancia), no por el logueo del otro; no se le corta lo pendiente. |
| B.8 | "Cerrar turno" pasa a **"Terminar mi turno"** (`POST api/turnos-produccion/{id}/terminar`): cierra SU tramo. Antes de la hora de fin el turno de máquina sigue abierto "sin operador"; en la tolerancia, el tramo termina donde terminó el turno. El operario **no** cierra el turno de máquina antes de hora (`cerrar` responde 400 antes de `FinProgramado`; pasada la hora, si el job no corrió, cierra con `FinReal = FinProgramado`). El cierre anticipado por supervisor **no se agregó** (duda). |
| B.9 | Obligado a turno (T-802): "abrir/tomar" = entrar al turno ya abierto (o abrirlo si no existe). En la tolerancia opera sólo sobre las detenciones de su turno anterior: `[PermitidoEnTolerancia]` en `TurnoObligatorioFilter` (detalle `docs/PERMISOS.md`). **Decisión**: si un operario en tolerancia entra a otro turno, su sesión anterior termina en ese momento (un turno por operario). |

**C. Operario**

| # | Regla |
|---|---|
| C.10 | Producto **obligatorio** al entrar: si el turno tiene producto (heredado o cargado) se sugiere y lo **confirma** (sin tramo nuevo; queda `ConfirmadoPorUsuarioId`) o lo **cambia** (T-1114: se le pregunta desde qué hora corre, ver C.10 bis). Sin producto: 400 `PRODUCTO_REQUERIDO`. La API valida parámetro vigente y habilitado para la línea y la fecha. Línea sin productos con objetivo: entra igual (la máquina trabaja) con el aviso "avisale al supervisor". El obligado que ya está en un turno sin producto (casos viejos) vuelve a *Inicio de turno* hasta confirmarlo o elegirlo. |
| C.10 bis | **T-1114 · "¿Desde qué hora corre este producto?"** (pedido 03/12). Al entrar con un producto **distinto** del vigente (el mismo confirma, sin pregunta) el operario elige: **1. Desde el inicio del turno** (sugerida si el vigente es HEREDADO sin confirmar): el vigente queda **ANULADO** (`AnuladoPorId` → el nuevo, insert-only) y el tramo nuevo (origen `LOGIN`, snapshot del parámetro vigente) arranca en el `Desde` del anulado (el inicio del turno). Si el vigente es un tramo **propio** que empezó después, la opción dice "Desde que empezó SH 30 (09:15)". **2. Desde ahora** (sugerida en los demás casos): el vigente se corta ahora (si era HEREDADO sin confirmar queda **confirmado** por el operario hasta esa hora) y el nuevo (`CAMBIO`) arranca ahora. **3. Desde otra hora** hh:mm: igual que 2, a esa hora (el T3 resuelve el día por cercanía al medio del turno: 02:00 es del día siguiente). **Límites**: no antes del inicio del turno (`InicioProgramado`) ni del `Desde` del tramo vigente; si el vigente lo **declaró o confirmó otra persona** (relevo, supervisor) no se ofrece la opción 1 y la hora tiene que ser **posterior** a su `Desde` (igual = reescribirlo: no; lo corrige el supervisor con "Corregir producto"); hora igual al `Desde` de un vigente reemplazable = reemplazo (no un tramo de 0 min; al minuto); hora futura: rechazada. Sin producto vigente: desde el inicio o desde el fin del último tramo cerrado. Códigos (400, extensión `codigo`): `DESDE_INVALIDA`, `DESDE_HORA_REQUERIDA`, `DESDE_INICIO_NO_DISPONIBLE`, `DESDE_ANTERIOR_AL_TURNO`, `DESDE_ANTERIOR_AL_TRAMO`, `DESDE_FUTURA`; se valida también parámetro vigente y habilitado (como antes). **Motivo automático** del tramo nuevo: "Declarado al entrar: corre desde el inicio del turno (05:00); reemplaza SH 30 (heredado, sin confirmar)." / "…cambio de producto desde ahora (05:20); SH 30 queda hasta esa hora (confirmado)." **Qué se corrige hacia atrás**: sólo tramos de producto; objetivo prorrateado, objetivo a la hora, eficiencia y velocidad (`MetrosPorManga` del tramo) se calculan al vuelo desde los tramos no anulados (`IndicadoresService`, `ObjetivoTurnoReglas`), así que quedan con el producto correcto desde la hora indicada (SH 50 desde 05:00 → objetivo 8.960). Producción oficial: el tramo anulado estaba abierto (no tenía filas); el cortado registra la suya al cortarse ([Desde, corte)). Los conteos y paradas cuelgan del turno, no del tramo. Sin opción en el pedido (cliente viejo): la sugerida. API: `POST api/turnos-produccion/abrir` con `desdeProducto` (`INICIO`/`AHORA`/`HORA`) y `desdeHora` ("hh:mm"); la propuesta trae `InicioTurno`, `ProductoActualDesde`, `ProductoActualDeOtro`, `DesdeReemplazo`, `DesdeMinimo`, `DesdeSugerido` y `Ahora`. Regla: `DeclaracionProductoReglas` (Domain); Web: `PreguntaDesdeProducto` + `DesdeProductoUi`. **Sin script** (no hace falta columna ni CHECK: `LOGIN`/`CAMBIO` ya existen). "Cambiar producto" de la barra y "Corregir producto" del supervisor no cambian. |
| C.11 | Alertas para el supervisor (tablero gerencial y Turnos de producción): "Turno sin producto", "Producto supuesto sin confirmar" y "línea sin objetivos". Se resuelven con `corregir-producto` (con motivo), que funciona sobre turnos abiertos sin operador y cerrados: el tramo de supervisor que **anula** al heredado lo reemplaza (confirmado); si la corrección cierra el heredado vigente en la hora del cambio, el heredado queda confirmado por el supervisor. |

**D. Detenciones que cruzan de turno**

| # | Regla |
|---|---|
| D.12 | Una parada de cámara que sigue abierta al cierre del turno de máquina se **corta en dos detenciones vinculadas**: la del T1 termina en el fin del turno (su `FechaHoraArranqueDetectada` = el corte) y se crea otra en el T2 desde esa hora, con `DET_Detenciones.DetencionAnteriorId` → la parte anterior (FK a sí misma, índice único filtrado: una continuación por parte) e `IdentificadorParadaCamara` = el de la parada + `#2`, `#3`… Se hace al cerrar el turno (job, "lo pisa", cierre pasado de hora) y en la **ingesta tardía** (una parada que ya abarca dos turnos llega en dos partes). Si después llega el arranque, actualiza la última parte. Insert-only: no se borra ni se reescribe nada declarado; pendiente = 0 efectivos (trampa 2). Los minutos pendientes de cada parte salen de **su** ventana (parada → arranque detectado/corte, `DetencionCamaraReglas.SegundosDetectados`). El tablero del T2 la muestra desde el arranque ("viene del turno anterior", sigue parada). **Interpretaciones**: la parte siguiente sólo se crea si el turno siguiente existe o está programado (una línea no programada no se abre sola); y sólo si la cámara mandó datos en los últimos 15 min del turno (una parada "abierta" de una cámara que dejó de mandar no se arrastra de turno en turno: ya la avisa SIN_DATOS). Una parada que ya llegó cerrada (está en `CAM_Paradas`) no se continúa. |
| D.13 | Las dos partes se **declaran por separado** (cada operario la suya; dos pendientes). No se hereda la causa. La parte que siguió en el turno siguiente se declara **hasta el corte** (arranque o minutos más allá del fin del turno: 400). |
| D.14 | **Microcortes**: la clasificación (microcorte o detención real) se decide con la **duración total** de la parada (no por parte): una parada larga partida no son dos microcortes, y 12:58–13:02 con umbral 5 min es un microcorte. La parada es una sola fila de `CAM_Paradas`, del turno donde empezó. **Decisión**: cada turno se queda con sus segundos (la que cruza se reparte) y la **cantidad cuenta 1 en el turno donde empezó** (0 en el otro; el día suma 1). `ParadasTurnoReglas.DelTurno`, usado por el tablero e `IndicadoresService`. |

**Pedido 24/11 · duración detectada de una pendiente.** Una detención pendiente de declarar tiene `MinutosEfectivos = 0` (no se
toca); el detalle, el listado, *Mis pendientes*, la declaración y el tablero muestran la **duración detectada por la cámara**
(parada → arranque detectado, o → ahora si sigue: "en curso"), con **una sola función** (`DetencionCamaraReglas.SegundosDetectados`,
la misma de los minutos pendientes del tablero) y "(detectados, sin declarar)"; menos de un minuto se muestra en segundos ("40 s").

**Base de datos**: script `44_turno_automatico.sql` (idempotente, con rollback que respalda lo que saca); deploy en
`deploy/TURNO_AUTOMATICO_DEPLOY.md`.

### 2.7 Detenciones

| Columna actual | Nueva | Notas |
|---|---|---|
| `TurnoId` + `Fecha` | `TurnoProduccionId` NOT NULL | La fecha y el turno salen del turno. Arregla el acumulado del T3. |
| `UsuarioLineaId` | `OperadorUsuarioId` NULL | Usuario vigente a la hora de la parada (snapshot). |
| `PuntoControlCalidadId` | `CamaraId` NULL | La cámara que la creó. |

**Clasificación**: `ABM_TiposFalla.CuentaParaIndicadores` (BIT, por defecto 1).
- Las detenciones cuyo tipo tiene 0 (por ejemplo, paradas programadas) se registran igual, pero **no suman** en indisponibilidad ni en eficiencia.
- Una detención sin tipo (pendiente de declarar) cuenta: es lo conservador.
- Qué tipos tienen 0 lo define el cliente en Maestros.

### 2.8 Mapeo de columnas que cambian

| Tabla nueva | Columna actual | Columna nueva |
|---|---|---|
| `CAM_ConteosMinuto` | `Rollos` | `Cantidad` |
| `CAM_ConteosMinuto` | `PuntoControlCalidadId` | `CamaraId` |
| `CAM_ConteosMinuto` | `TurnoId` | `TurnoProduccionId` (NULL) |
| `CAM_ConteosMinuto` | `LineaId` | (se elimina) |
| `CAM_Paradas` | `PuntoControlCalidadId` / `TurnoId` / `LineaId` | `CamaraId` / `TurnoProduccionId` / (se elimina) |
| `CAM_Alertas` | `PuntoControlCalidadId` / `LineaId` | `CamaraId` / (se elimina) |
| `DET_Detenciones` | `TurnoId`, `Fecha`, `UsuarioLineaId`, `PuntoControlCalidadId` | `TurnoProduccionId`, (se elimina), `OperadorUsuarioId`, `CamaraId` |
| `CAL_PuntosControl` | `NumeroCamara`, `MetodoConteo`, `CreaDetenciones`, `MinutosUmbralDetencion`, `SegundosUmbralDetencion`, `ObjetivoPorHora`, `EquipoId` | pasan a `CAM_Camaras` (o al parámetro); se suma `CamaraId` |
| `CAL_Registros` | `PuntoControlCalidadId`, `TurnoId` | `PuntoControlId`, `TurnoProduccionId` |
| `CPR_Registros` | `TurnoId` + `Fecha` | `TurnoProduccionId` (se mantienen `TurnoId` y `Fecha` como hoy hasta la etapa 3; después salen del turno) |
| `ABM_ProductosMaestro` | `ProductoId` | `ProductoMaestroId` (más `MetrosPorManga`, `RollosPorManga`, `RollosPorPaquete`, `TipoProducto`) |
| `ABM_OperadoresLinea` | `TurnoId` | `TurnoHabitualId` |
| `ABM_TiposFalla` | — | `CuentaParaIndicadores` |
| `PRD_ParametrosLineaProducto` | (`LineasProductos`: `LineaId`, `ProductoId`) | + `ParametroLineaProductoId`, `VigenteDesde`, `Habilitado`, objetivos |
| `CPR_Estandares`, `CPR_Registros`, `CAL_Registros` | `ProductoId` | `ProductoMaestroId` |

### 2.9 Diagrama

```mermaid
erDiagram
    ABM_Lineas ||--o{ ABM_Equipos : ""
    ABM_Lineas ||--o{ PRD_ProgramacionLinea : "plan por vigencia"
    PRD_ProgramacionLinea ||--o{ PRD_ProgramacionLineaTurnos : "día × turno"
    ABM_Turnos ||--o{ PRD_ProgramacionLineaTurnos : ""
    ABM_Lineas ||--o{ PRD_ExcepcionesHorasDia : "excepción por fecha"
    ABM_ProductosMaestro ||--o{ ABM_ProductosSku : "NOT NULL"
    ABM_ProductosSku |o--o{ ABM_ProductosSku : "pallet contiene bolsón"
    ABM_Lineas ||--o{ PRD_ParametrosLineaProducto : "presupuesto"
    ABM_ProductosMaestro ||--o{ PRD_ParametrosLineaProducto : ""
    ABM_Lineas ||--o{ PRD_TurnosProduccion : ""
    ABM_Turnos ||--o{ PRD_TurnosProduccion : ""
    PRD_TurnosProduccion ||--o{ PRD_TurnosProduccionOperadores : "relevos"
    PRD_TurnosProduccion ||--o{ PRD_TurnosProduccionProductos : "tramos"
    PRD_ParametrosLineaProducto ||--o{ PRD_TurnosProduccionProductos : "snapshot"
    ABM_ProductosSku |o--o{ PRD_TurnosProduccionProductos : "opcional"
    PRD_TurnosProduccionProductos ||--o{ PRD_ProduccionesTurno : "real por magnitud"
    PRD_TurnosProduccion ||--o{ DET_Detenciones : ""
    ABM_TiposFalla |o--o{ DET_Detenciones : "CuentaParaIndicadores"
    PRD_TurnosProduccion |o--o{ CAM_ConteosMinuto : ""
    PRD_TurnosProduccion |o--o{ CAM_Paradas : ""
    PRD_TurnosProduccion |o--o{ CPR_Registros : ""
    PRD_TurnosProduccion |o--o{ CAL_Registros : ""
    ABM_Lineas ||--o{ CAM_Camaras : ""
    ABM_Equipos |o--o{ CAM_Camaras : ""
    CAM_Camaras ||--o{ CAM_ConteosMinuto : ""
    CAM_Camaras ||--o{ CAM_Paradas : ""
    CAM_Camaras ||--o{ CAM_Alertas : ""
    CAM_Camaras |o--o{ DET_Detenciones : "la creó"
    CAM_Camaras |o--o{ CAL_PuntosControl : "la usa"
    CAL_PuntosControl ||--o{ CAL_Registros : ""
    ABM_Lineas ||--o{ ABM_OperadoresLinea : "habilitación"
    ABM_ProductosMaestro ||--o{ CPR_Estandares : ""
```

### 2.10 Indicadores (presupuesto vs. real)

Ejemplos con turnos de 8 h (los de la v2, que siguen valiendo):

| Caso | Presupuesto (objetivo) | Real | Eficiencia |
|---|---|---|---|
| T1 típico, SH 30 | 11.200 | 9.300 | 83,0 % |
| T2 con cambio (SH 30 3 h + SH 50 5 h) | 4.200 + 4.200 = 8.400 | 7.750 | 92,3 % |
| T3 21–05 con SH 50 (cruza medianoche, un solo turno) | 6.720 | 6.200 | 92,3 % |
| Turno cortado a 6 h (excepción), prorrateado | 8.400 | 7.000 | 83,3 % |

- **Eficiencia** = Σ real (MANGAS) ÷ Σ objetivo prorrateado de los tramos.
- **Producción** = real vs. objetivo, por magnitud (mangas y bolsones). Sin `PRD_ProduccionesTurno` de BOLSONES: "sin datos".
- **Velocidad** = mangas/min × `MetrosPorManga` del tramo vigente. Desde T-1115, en **rangos de corrida** (de 3 min con T-1115;
  **de 1 minuto** desde la hija de T-779, 29/12/2026; ver abajo). Referencia (T-1216): la velocidad esperada del tramo = mangas objetivo × metros por manga ÷ minutos del turno.
- **Indisponibilidad** = Σ minutos de las detenciones **que cuentan** (`CuentaParaIndicadores`) ÷ Σ minutos programados de los turnos.
- **Presupuesto vs. real**: por línea, turno, producto y período.
  - Presupuesto = Σ objetivo prorrateado de los tramos (o, si el turno no tiene producto, "sin objetivo").
  - Real = Σ producción oficial.

**T-805 · Una sola regla de objetivo y un solo cálculo** (coherencia entre dashboard, barra de turno y tablero):

- **Regla única** (`Domain/Services/ObjetivoTurnoReglas`, función pura; la usa `IndicadoresService` y, a través de él, todas las pantallas):
  - Objetivo del turno = objetivos de los tramos prorrateados sobre los **minutos programados del turno**.
  - Minutos del turno **sin tramo de producto** (producto declarado tarde, huecos, cierre antes de hora) → al tramo **más cercano**
    (el hueco del principio al primero, el del final al último, uno del medio se parte por la mitad). **Decisión**; alternativa
    pendiente de Emiliano (pregunta 13): objetivo "sin producto" que se muestra aparte.
  - Ejemplo: T2 13–21 con SH 30 declarado a las 13:05 → objetivo 11.200 mangas / 6.500 bolsones (antes 11.083 / 6.432);
    a la hora 14:09:32 = 11.200 × 69,53 / 480 = 1.622 (minutos transcurridos **del turno**, no del tramo).
  - Si los minutos repartidos pasan los programados (cierre tarde, día cortado) se escalan a los programados. Fuera de programación
    (0 min) no se rellenan huecos. Sin ningún tramo: "sin objetivo".
  - Objetivo **a la hora** = la misma repartición cortada en "ahora"; un solo "ahora" por respuesta (`CalculadoEn`). El objetivo
    por hora del tablero usa la misma repartición.
- **Un solo cálculo**: `ComparacionProduccionDto.Objetivo` (a la hora si el turno está abierto; el del turno si cerró) y
  `ObjetivoTurno` (turno completo) salen de `IndicadoresService`. El tablero ya no calcula su objetivo: usa esos dos y le pasa
  su "ahora" a los indicadores. La barra de turno usa los indicadores que publica el tablero del mismo turno
  (`Web/Services/IndicadoresEnPantalla`); sin tablero abierto los pide a `api/indicadores/turno/{id}`.
- **Un solo semáforo** de eficiencia: rojo < 65, amarillo 65–85, verde > 85 (`TableroIndicadoresReglas.NivelEficiencia` en la API,
  `GraficosUi.NivelEficiencia` en la Web; `EficienciaUi.ClasePorcentaje` lo usa). Se fueron los cortes viejos 95/85.

### 2.11 Datos de prueba (opción B, decidida)

Script T-SQL idempotente, con rollback (es el mismo para producción):

1. Corrige el T3 a 21–05 y el T1 a 05–13 si están distintos.
2. Por cada (línea, turno, fecha de producción) con datos (detenciones, conteos, paradas, registros de proceso y calidad), crea un `PRD_TurnosProduccion` en `CERRADO`, con `OrigenApertura = SISTEMA`, `MinutosProgramados` sacados del plan y **sin tramo de producto** ("a completar").
   - Fecha de producción: la del día de inicio del turno, recalculada con los horarios corregidos. Lo de 05:00–06:00 pasa al T1.
3. Cuelga ahí todos los registros.
4. Operador: el usuario del `UsuarioLineaId` de la detención, si lo hay. Si no, el turno queda sin operador.
5. Conteos de cámara: `PRD_ProduccionesTurno` **no** se crea para los turnos convertidos, porque no hay tramo de producto. El conteo crudo queda colgado del turno y la eficiencia histórica dice "sin objetivo".

### 2.12 Preguntas abiertas (una sola lista, priorizada)

Primero las que cambian números.

| # | Pregunta | Opciones | Responde |
|---|---|---|---|
| 1 | Objetivo de un turno **cortado** (excepción del día) y en cambios de producto | (a) prorrateo por minuto, la propuesta; (b) fijo por turno; (c) por hora de la línea (700 m/min) | Emiliano |
| 2 | Validación del conteo de cámara contra el contador de la máquina, y quién valida | (a) el supervisor, cada turno; (b) automática si la cobertura es ≥ 90 %; (c) carga manual del contador | Cliente |
| 3 | Qué tipos de falla **no cuentan** para indicadores (programadas: preventivo, limpieza, cambio de formato…) | Lista del cliente → `CuentaParaIndicadores = 0` | Cliente |
| 4 | Paquetes por bolsón (hipótesis 12 en SH 30 y 10 en SH 50) y si hay un solo SKU bolsón por maestro | Confirmar el número y el código SKU | Cliente |
| 5 | Rollos por manga de SH 50 | Dato | Cliente |
| 6 | Bolsones por pallet (SKU pallet) | Dato | Cliente |
| 7 | Tiempo de cambio de producto: ¿cuenta contra el objetivo? | (a) del producto nuevo; (b) se descuenta como programada | Emiliano |
| 8 | Producción fuera de programación: ¿cuenta para eficiencia? | (a) sí, con objetivo completo; (b) solo informativa | Emiliano |
| 9 | Quién corrige un turno cerrado | (a) supervisor de la línea; (b) más mantenimiento; (c) plazo de 48 h y después admin | Emiliano |
| 10 | Otras líneas: ¿mismas magnitudes (mangas y bolsones) y objetivos? | Datos por línea | Cliente |
| 11 | `TipoProducto`: ¿catálogo fijo (higiénico, cocina, servilleta…)? | Lista | Cliente |
| 12 | Tolerancias: cierre automático (+30 min) y cobertura mínima de datos (90 %) | Confirmar | Emiliano |
| 13 | T-805 · Minutos del turno sin producto (declaración tardía, huecos): ¿a qué objetivo van? | (a) al tramo más cercano, **lo implementado**; (b) objetivo "sin producto" que se muestra aparte | Emiliano |

### 2.13 Ejecución (etapas en DEV)

Rama `agente-psag-conv/T-798`, sobre `main` + T-784 + T-785 + T-786. Los scripts del paquete se numeran **desde 31**: los 31, 32 y 33 de las ramas anteriores se descartan y su contenido útil (la marca de umbral de T-784) entra en los scripts nuevos. Al cierre de cada etapa va una nota en PILL.

1. Renombre por módulo + maestros (turnos corregidos, productos maestro, SKU, parametrización con los 2 productos de Tango 2, `CuentaParaIndicadores`).
2. `PRD_TurnosProduccion` y sus hijas + login (T-783 rehecho) + cierre automático + `SIN_APERTURA`.
3. Detenciones colgadas del turno + acumulado del turno.
4. Cámaras unificadas + conteos + T-785 alineada.
5. Indicadores desde turno + parámetro.
6. Pantallas: barra de turno, turnos de producción (supervisor), maestros y dashboard.
7. Conversión de los datos de prueba + paquete para producción (scripts, backup, appsettings, verificación).

## T-1115 · Velocidad en rangos de 3 min de corrida (03/12/2026)

> **T-779 hija (29/12): rango de 1 minuto.** A pedido de Emiliano el gráfico (tablero operador y gerencial) y "Ahora" vuelven
> a un punto **por minuto de corrida** (`VelocidadCorridaReglas.MinutosRango = 1`; leyenda "un punto por minuto de corrida").
> Se mantiene todo lo demás de T-1115: minutos parciales por sus segundos de marcha, paradas en 0, huecos que cortan la línea,
> el cambio de producto que corta. La **media** (Σ mangas × metros ÷ Σ minutos de corrida) y la velocidad por tramo de
> Presupuesto vs. real **no cambian** (no dependen del largo del rango; hay un test que lo compara con rangos de 3). Lo que
> sigue describe la regla con rangos de 3 min; donde dice "3", hoy es 1 (sin resto: cada rango es un minuto).

Pedido de la reunión con PSAG (03/12): la velocidad por minuto oscilaba y la media "daba más alta que la real". Un solo
cálculo, puro: `Domain/Services/VelocidadCorridaReglas` (lo usan el tablero operador y gerencial —gráfico, "Ahora" y media—,
`IndicadoresService` —detalle del turno, `api/indicadores/produccion`, Presupuesto vs. real, modales— a través de
`IndicadoresService.VelocidadDelTurno`).

- **Minuto de corrida**: `SegundosMarcha > 0` en la cámara oficial de mangas; cuenta **sus segundos de marcha** (un minuto
  parcial, al parar o arrancar, aporta lo que corrió). La cámara marca MARCHA sólo las ventanas de 10 s con rodillo girando y
  alguna manga, y con la parada abierta no cuenta mangas (regla F): las mangas del minuto son las de sus segundos de marcha.
  `SegundosAcumulacion` (rodillo sin mangas) no es corrida: en la cámara de mangas es la parada `SIN_MANGAS`; con mangas cada
  ≤ 7 s (empalme) toda ventana de 10 s en marcha tiene alguna manga.
- **Corrida**: minutos de corrida seguidos del mismo tramo de producto. La cortan un minuto sin marcha (parada o microcorte),
  un minuto sin datos (sin fila, o sin marcha y más de 30 s sin señal: hueco, no parada), el cambio de producto y un tramo
  sin metros por manga.
- **Rangos**: de a 3 min desde el inicio de cada corrida; el resto (1 o 2 min) se une al último rango (queda de 4 o 5); una
  corrida de menos de 3 min es un rango solo. Velocidad del rango = mangas × metros por manga ÷ minutos de corrida del rango.
- **Media** = Σ mangas de corrida × metros ÷ Σ minutos de corrida (ponderada por tiempo; igual por rangos o por minutos).
- **"Ahora"** = la del último rango (el de la corrida en curso, de 3 a 5 min) o 0 si lo último es una parada.
- **Gráfico**: un punto por rango (en su centro); las paradas en 0 de punta a punta; los huecos sin datos cortan la línea;
  raya de referencia (670 m/min hasta T-1216; ahora la velocidad esperada de cada tramo). La API manda `Velocidad.Rangos` y, por compatibilidad, `MetrosPorMinuto` en escalones (cada minuto con la
  velocidad de su rango).
- **Histórico**: la velocidad no se guarda en ninguna tabla (se calcula al vuelo desde `CAM_ConteosMinuto`): los turnos viejos
  se ven con el cálculo nuevo. `PRD_ProduccionesTurno` guarda mangas, no velocidad.
- **Ojo con la referencia de la reunión** (4.200 mangas ÷ 480 min × 80 m = 700 m/min): son 336.000 m por turno, lo mismo que
  el objetivo 11.200 mangas × 30 m de SH 30 (= 700 m/min sobre los 480 min del turno). Dividir por el turno entero (con
  paradas) es productividad, no velocidad de corrida: con paradas, la velocidad de corrida siempre da más que metros ÷ 480.

> **T-1252 (29/12): minutos de cada parada y acceso a sus detenciones.** En el gráfico de velocidad (tablero operador y
> gerencial, y su modal) las paradas que llegan al **mínimo para crear una detención** se marcan con una franja roja: al pasar
> el mouse (tooltip SVG) dicen cuántos minutos duraron; en la tablet el primer toque muestra el número y el segundo abre; con
> el mouse el clic abre un modal del tablero con **las detenciones registradas de ese tramo** (misma presentación que
> Totales; declarar sólo con el turno abierto y la regla de hoy `SoloLectura`/`PuedeDeclarar`; turno cerrado, sólo lectura).
> - **Mínimo**: el umbral efectivo de la cámara oficial de mangas de la línea (`CAM_Camaras.UmbralDetencionSegundos` vía
>   `DetencionCamaraReglas.UmbralSegundos`; vacío o fuera de rango, 5 min). No está fijo en el código. Va en
>   `Velocidad.UmbralDetencionSegundos` / `UmbralDetencionTexto` / `CamaraCreaDetenciones`.
> - **Duración de la parada del gráfico** (`Domain/Services/ParadasVelocidadReglas`): minutos enteros sin marcha × 60 + los
>   segundos sin marcha de los minutos parciales vecinos (el que paró y el que arrancó); un hueco sin datos no suma. Marcada si
>   llega al umbral (inclusive) o si se superpone con una detención **de cámara** (la cámara mide al segundo).
> - **Detenciones del tramo**: las del turno (`TableroTurnoDto.Detenciones`) cuyo intervalo parada → arranque (declarado; si
>   no, el detectado; pendiente que sigue, hasta ahora/fin del turno; declarada sin horas, sus minutos efectivos) se superpone
>   con la parada. Debajo del umbral sólo se cruzan las de cámara (una manual larga no marca cada microcorte). Van en
>   `Rangos[i].DetencionIds` (y `SegundosParada`, `SuperaUmbral`), sólo en las paradas.
> - **Minutos que se muestran = los de la detención**, igual que la lista del tablero: pendiente, los detectados
>   (`SegundosDetectados`, "12 min a declarar"); declarada, `MinutosEfectivos`. Varias: la suma. Sin detención registrada
>   (no llegó todavía, o la cámara no crea detenciones): la duración del tramo y "sin detención registrada"; el clic no abre.
> - Sin SQL y sin tocar ConteoCamara.

## T-1216 · Velocidad de marcha esperada por línea + producto (22/12/2026)

Pedido de Emiliano (N12 de la planilla T-1143): la raya de referencia del gráfico de velocidad deja de ser 670 m/min fijo.

- **Regla única** (`Domain/Services/VelocidadEsperadaReglas`): velocidad esperada (m/min) = `MangasObjetivoTurno` ×
  `MetrosPorManga` ÷ `MinutosTurnoReferencia`. **Redondeo a 1 decimal**, punto medio hacia arriba; se muestra sin decimales si
  es entero ("700 m/min") y con uno si no ("638,3 m/min"). Control: TANGO 2 + SH 30 = 11.200 × 30 ÷ 480 = **700 m/min**.
  Sin objetivo (vacío o 0), sin metros por manga (vacío o 0) o sin minutos (≤ 0): **sin valor**, dice qué falta; nunca se
  inventa un fijo. Es calculada: **sin columna ni SQL**. La Web compila el mismo archivo enlazado (`PSAG_WEB`, interno) para
  el preview: no hay segunda fórmula.
- **Tablero (operador y gerencial, todas las líneas)**: se calcula con el **snapshot del tramo** (`PRD_TurnosProduccionProductos`:
  objetivo, minutos y metros al declararlo), como el resto de los indicadores: corregir el parámetro o el producto después no
  cambia la raya de un turno ya empezado. Con cambio de producto: **escalón por tramo** (cada tramo con su valor, desde su
  inicio hasta el tramo siguiente; el vigente, hasta el fin del eje) y la leyenda muestra el del **tramo vigente** con la
  cuenta. API: `Velocidad.Referencia` (vigente; 0 = sin referencia), `ReferenciaCuenta`, `ReferenciaFalta`, y por tramo
  `VelocidadEsperada`, `VelocidadEsperadaCuenta`, `VelocidadEsperadaFalta`, `Hasta`. Sin producto, sin objetivo o sin metros:
  sin raya y el texto "sin referencia: falta objetivo o metros por manga" (con lo que falta). El modal de detalle agrega la
  columna "Velocidad esperada" por tramo.
- **Maestros → Parámetros línea + producto**: campo no editable "Velocidad de marcha esperada" que se recalcula en vivo al
  cargar producto, mangas y minutos (metros del producto elegido), con la cuenta ("11.200 mangas × 30 m ÷ 480 min = 700 m/min")
  o qué falta; columna en el listado (la API la manda calculada con los metros por manga de hoy del producto).
- **Otros usos del 670**: no había en Presupuesto vs. real, Excel ni PDF (ahí sólo va la velocidad real). Se sacó la constante
  `TableroIndicadoresReglas.VelocidadReferenciaMetrosMinuto`.
- **Producción**: `deploy/velocidad_esperada_prod.sql` (sólo SELECT) lista por línea + producto + vigencia los datos, la
  velocidad esperada y qué falta, más las líneas activas sin parámetro vigente.

## T-1217 · Mínimo entre mangas por línea + producto (22/12/2026, script 49)

Pedido de Emiliano desde planta: en Tango 3 (T3-CAM28, mínimo de la cámara 3 s) el producto rápido va a 55 mangas/min (≈ 1,1 s)
y el Maxirollo 200 a ≈ 19/min (≈ 3,2 s): con un mínimo fijo por cámara el rápido se saltea mangas.

- **Parámetro**: `PRD_ParametrosLineaProducto.SegundosMinimosEntreMangas` (DECIMAL(4,2) NULL, CHECK NULL, 0 o 0,1–60), opcional,
  por vigencia como el resto del presupuesto. Vacío o 0 = la cámara usa el suyo (calibración). **No se cargan valores**: quedan
  "a definir" (el 49 no toca datos).
- **Regla única** (`Domain/Services/MinimoEntreMangasReglas`): efectivo = el del producto si está cargado y ≠ 0; si no, el de la
  cámara (origen `PRODUCTO`/`CAMARA`). Avisos por ritmo (segundos por manga = minutos × 60 ÷ mangas objetivo, la base de T-1216):
  > 80 % "se pueden saltear mangas", < 25 % "puede contar dos veces la misma manga". Sólo avisos.
- **Sin snapshot en el tramo** (decisión): `PRD_TurnosProduccionProductos` no copia el mínimo. No es un dato de indicadores
  (no cambia objetivo, real ni %), es operación del servicio de conteo: rige el **parámetro vigente hoy** del producto del
  **tramo vigente del turno ABIERTO** (`MinimoEntreMangasCamara.DelProductoCorriendo`). Corregirlo rige enseguida.
- **Servicio**: llega por `api/camaras/configuracion` (5 min) y por `api/camaras/configuracion/minimos-mangas` (60 s); se aplica
  en caliente, sin reiniciar la cámara. Sólo cámaras de pasos que cuentan MANGAS. Detalle: `docs/CONTEO_CAMARA.md` sección 14.
- **Pantalla**: Maestros → Parámetros línea + producto (campo, ayuda con el mínimo de la cámara de mangas de la línea, aviso en
  vivo, columna).

## T-1143 P4 · La producción de la cámara se ve aunque no haya operador ni producto (21/12/2026)

Pedido de Emiliano: si nadie inició turno, no se veía lo que contaba la cámara. Causa: el real se calculaba sólo dentro de
los tramos de producto (y sin tramos ni se leían los minutos); la fila oficial al cerrar el tramo y el recálculo B1 contaban
sólo [Desde, Hasta) del tramo, así que con "Desde ahora" los minutos previos quedaban fuera para siempre.

- **Real del turno = todos los minutos de la cámara oficial dentro de la ventana del turno** [inicio, fin): inicio = el
  programado (o el real si fue antes, como el tablero y la herencia); fin = FinReal, "ahora" si está abierto, o el programado.
- **Ventana efectiva de cada tramo** (`ObjetivoTurnoReglas.VentanasEfectivas`, misma función de reparto que el objetivo
  T-805): hueco del principio → primer tramo, del final → último, del medio → mitad y mitad. `ProduccionOficialReglas.VentanasDelTurno`
  la arma para un turno (tramos no anulados) y la usan los indicadores (parcial del tramo abierto, velocidad T-1115 por tramo),
  el cierre del tramo (fila CAMARA, cobertura sobre la ventana) y B1 (la ventana de 15 min corre desde el fin de la ventana).
- **Turno abierto con el último tramo ya cerrado**: el hueco del final todavía no es oficial (puede llegar otro producto);
  en vivo se suma como PARCIAL a ese tramo y, al cerrar el turno, B1 lo recuenta en su fila.
- **Turno SIN ningún tramo**: por magnitud, lo que contó la cámara (estado `SIN_PRODUCTO`, provisorio, no oficial; no se
  crean filas en PRD_ProduccionesTurno). `ComparacionProduccionDto.SinProducto` (todo el grupo sin producto) y
  `RealSinProducto` (la parte del real que viene de turnos sin producto). El real suma en filas y totales; el objetivo y el %
  no. Eficiencia: SIN_DATOS con SinProducto ("Sin datos (sin producto declarado)"). Pantallas: tablero (bloque producción,
  medidor), barra de turno, Presupuesto vs. real (fila con badge "Sin producto", nota en el real y en los totales), detalle,
  Turnos de producción, Excel y PDF.
- **Velocidad sin producto (decisión)**: no hay metros por manga. El gráfico del tablero muestra **mangas por minuto de
  corrida** (T-1115 con factor 1), con la unidad "mangas/min" y sin raya de referencia, y lo avisa. Las columnas en m/min
  (Presupuesto vs. real, detalle, Excel, PDF) quedan "sin producto": mezclar unidades en una columna m/min o sumarlas en un
  total sería engañoso.
- **No cambia**: el objetivo (T-805), los permisos, lo histórico (no se recalculan filas viejas: sólo las que B1 alcanza en su
  ventana de 15 min). La opción sugerida "Desde ahora" queda igual (los minutos previos ya se ven, asignados al tramo).
- **Límite conocido**: si la estructura de tramos cambia después de grabada una fila (p. ej. el supervisor agrega un tramo que
  deja un hueco al medio con un tramo ya cerrado), la fila vieja no se recuenta fuera de la ventana de B1.
- **Pregunta abierta**: en un turno sin producto, ¿conviene sugerir "Desde el inicio del turno" al operario que entra tarde?
  (no se cambió).
