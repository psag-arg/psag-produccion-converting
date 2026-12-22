# Roles y permisos configurables (T-802)

Hasta T-798 lo que cada rol veía y podía hacer estaba fijo en el código (políticas de `Api/Program.cs`,
`[Authorize(Roles=)]` en controllers y páginas, `AuthorizeView Roles=` en el menú y chequeos por rol en los servicios).
Desde T-802 sale de una **matriz rol × opción × VER / ALTA / MODIFICACIÓN / BAJA** que el administrador edita en
**Configuración → Roles y permisos** (`/configuracion/roles`).

La matriz que se carga al migrar (**script 39** y la semilla de la API en DEV/tests) **reproduce lo que hacía el código**:
nada cambia de comportamiento hasta que se edite. Está abajo para revisarla.

## Modelo

| Tabla (esquema `mnt`) | Qué guarda |
|---|---|
| `CFG_Opciones` | Catálogo de opciones: `Codigo` único, `Nombre`, `PadreId` (secciones del menú), `Ruta` de la Web, `Orden`, `AccionesAplicables` (qué de VER/ALTA/MODIFICACION/BAJA tiene sentido), `Activo`. No se edita desde la app: lo cargan el script 39 y la semilla desde `Domain/Permisos/CatalogoPermisos.cs` (única fuente). |
| `CFG_PermisosRol` | `RoleId` (AspNetRoles) + `OpcionId` + `PuedeVer`, `PuedeAlta`, `PuedeModificar`, `PuedeBaja`. Único (rol, opción). El configurador guarda **todas** las filas del rol (también las que quedan en 0). |
| `CFG_RolesConfiguracion` | `RoleId` (PK/FK) + `ObligadoATurno` + `Descripcion`. `ObligadoATurno` = 1 sólo OPERARIO (matriz migrada). Se aplica en la API y en la Web: ver **Obligado a turno**. |

Los cambios del configurador se auditan en `mnt.Auditoria` (`Accion` = CambioRol, `Entidad` = `CFG_PermisosRol`,
valores anterior y nuevo de cada opción que cambió). Las tablas de Identity no se tocan.

Reglas:

- Un usuario con varios roles tiene la **unión** de sus permisos.
- Si la opción tiene VER y no está tildado, no puede tener ALTA/MODIFICACIÓN/BAJA (el configurador y la API lo normalizan).
  Las "funciones" (opciones sin pantalla, p. ej. *Seguimiento y cierre*) sólo tienen la acción que aplica.
- El rol **ADMINISTRADOR no puede quedarse sin VER + MODIFICACIÓN de "Roles y permisos"** (la API rechaza el guardado).
- Rol nuevo creado a mano en `AspNetRoles`: sin filas no tiene ningún permiso hasta que se lo configure.

## Cómo se aplica

**API.** Cada acción de cada controller lleva `[Permiso("OPCION", AccionPermiso.X)]` (o
`[Permiso(AccionPermiso.Ver, "OPCION_1", "OPCION_2", …)]` = alcanza con una: lecturas que usan varias pantallas). Es un
`[Authorize]` (exige sesión: sin token, 401) con un requisito que resuelve `PermisoHandler`: permisos de los roles del token,
leídos de la base con **caché de 60 s que se invalida al guardar** desde el configurador (el cambio vale en la siguiente
request). Sin permiso: **403 con ProblemDetails** (`Title` = "Sin permiso", `Detail` en castellano con la opción y la acción).
Las políticas viejas se borraron. Los servicios que además chequeaban por rol (maestros de cámaras, calidad y producción,
carga/revisión de calidad, tareas, análisis cerrado, corrección de turnos) ahora preguntan el permiso
(`IPermisosUsuarioActual`); fuera de una request (jobs, tests de servicio) usan la regla por rol de antes, que es igual a la
matriz migrada.

**Web.** El menú (`NavMenu.razor`) se arma con `GET api/permisos/mios` (opciones que ve el usuario con sus acciones +
`ObligadoATurno`), cacheado en la sesión de la Web y vuelto a pedir al loguear/desloguear y al guardar en el configurador.
Cada página exige VER de su opción (`Shared/ControlPermiso.razor` + `Shared/RutasPermiso`; las páginas sin menú —alta,
detalle, impresión— usan la opción de su pantalla); sin VER muestra "No tenés permiso". Los botones de alta / editar /
dar de baja se muestran según el permiso (`<SiPermiso>` en maestros y configuración; detenciones, detalle, tareas, calidad
y presupuesto vs. real leen los permisos).

### Lo que queda en el código a propósito (alcance, no permiso de menú)

- **Alcance por línea**: el que es sólo operario carga y ve el turno sólo en sus líneas; la corrección de turnos de producción
  (T-793) es el permiso MODIFICACIÓN de "Turnos de producción", y el alcance sigue igual: ADMINISTRADOR y MANTENIMIENTO todas
  las líneas, el resto sus líneas (sin líneas asignadas, todas); horas programadas: ADMINISTRADOR todas, el resto sus líneas.
- **Responsable del análisis de falla** (`AnalisisFallaReglas`: lo completa el rol/usuario responsable o un administrador),
  quién ve la declaración de detenciones de cámara y el aviso de fin de turno (operario, supervisor, administrador), la
  propuesta de "Inicio de turno" (sólo para quien es operario), elegir operador al cargar (administrador y supervisor).
- `api/auth/logout`, `change-password`, `me` y `api/permisos/mios`: cualquier usuario logueado (sin opción).
- Sin sesión (como siempre): `api/auth/login`, `refresh`, `seed-passwords`, `/health`, ingesta de calidad y de conteo de
  cámara y `api/camaras/configuracion` (con clave de ingesta).

### Dependencias entre opciones (para tener en cuenta al editar)

- Las listas para combos (líneas, equipos, fallas, turnos, productos, operadores de línea) son **"Consultas comunes"**
  (`GENERAL.CATALOGOS`, sin menú): si se le saca a un rol, se le rompen casi todas las pantallas.
- "Declarar detención manual" guarda con ALTA de "Ver detenciones"; "Inicio de turno" opera con
  "Operar el turno"; las pantallas de maestros guardan con ALTA/MODIFICACIÓN de su opción pero leen las listas comunes.
- `GET api/usuarios` lo usan Usuarios, Maquinistas y Reglas de análisis (alcanza con VER de cualquiera de las tres).

### Cambios deliberados respecto de antes (sin efecto para el usuario)

Lecturas que antes eran de cualquier usuario logueado y ahora piden el VER de la única pantalla que las usa:
`GET api/calendario-lineas/*` y `GET api/catalogos/tiempos-programados` (Horas programadas: ADMINISTRADOR y SUPERVISOR),
`GET api/catalogos/reglas-analisis*` (Reglas de análisis: ADMINISTRADOR) y `GET api/parametros-linea-producto`
(Parámetros línea + producto: ADMINISTRADOR). `PUT api/analisis/{id}/cerrado` dejaba pasar a todos en el endpoint pero el
servicio sólo aceptaba ADMINISTRADOR y SUPERVISOR: ahora lo corta el permiso. Los accesos "Nueva tarea", "Nuevo control" y
"Nueva inspección" del menú se muestran sólo a quien tiene ALTA (antes los veía también Gerencia, que no podía guardar).

## Obligado a turno (T-802 parte 2)

Un usuario con **algún rol con `ObligadoATurno`** (tilde "Obligado a declarar turno" en Configuración → Roles y permisos;
en la matriz migrada, sólo OPERARIO) trabaja siempre dentro de un turno de producción:

1. **Después del login no puede hacer nada hasta abrir o tomar (relevo) un turno.** La Web le muestra sólo
   *Producción → Inicio de turno* (sin menú, sin barra y **sin "seguir sin tomar"**; sólo "Cerrar sesión"). El turno es el
   **en curso por hora**: lo declara él al tomarlo (ya no hay turno habitual) y sólo puede elegir **sus líneas habilitadas**.
2. **En la API** (no sólo en la Web), mientras no sea el operador vigente de un turno ABIERTO, toda acción de negocio responde
   **409** (`Title` "Turno requerido", `Detail` "Abrí o tomá un turno para empezar…", extensión `codigo` = `TURNO_REQUERIDO`).
   Quedan permitidas (`[SinTurnoObligatorio]`): `api/auth/*`, `GET api/permisos/mios`, `api/turnos-produccion/propuesta`,
   `abrir`, `{id}/relevar`, `actual` y `mio`, y las listas que usa esa pantalla (`api/catalogos/lineas`, `turnos`,
   `turnos/actual`, `maquinistas/mis-asignaciones`). Sin permiso sigue siendo 403 "Sin permiso" (la autorización va antes).
3. **Con el turno abierto, todo se ajusta a ese turno** (filtro `TurnoObligatorioFilter`, `Api/Autorizacion/TurnoObligatorio.cs`):
   - lecturas (GET): `lineaId`, `turnoId`, `turnoProduccionId` y los rangos `fechaDesde`/`fechaHasta` (`desde`/`hasta` de tipo
     fecha) —sueltos o dentro del objeto de filtro— se fijan a la línea, el turno y la fecha de producción del turno: listado
     de detenciones, dashboard/acumulado, control de proceso, inspecciones, calidad, tareas, cámaras…;
   - escrituras: una `lineaId` o `turnoProduccionId` distinta de la del turno → **403 "Fuera de tu turno"**;
   - alta de detención: además la hora (o ahora, sin horas) tiene que caer en su turno (línea, turno y fecha fijos);
   - recursos por id (`[DelTurno]`): detención / análisis / declaración de otro turno, y cerrar / cambiar producto / indicadores
     de otro turno de producción → 403;
   - *Mis pendientes* (y su contador) muestra sólo las detenciones de su turno; `api/catalogos/lineas` y `turnos` devuelven
     sólo la línea y el turno del turno (los combos de la Web quedan fijos).
   - **T-1143 (2a)** · Además, *Mis pendientes* le trae aparte (`paraDeclararOtrosTurnos`, **sólo ver**) sus pendientes de
     declarar de otros turnos o días (era el operador a la hora de la parada) y las de sus líneas asignadas que quedaron
     **sin operador**. No las declara (`[DelTurno]` sigue en 403); el contador sigue siendo el de su turno.
   - **T-1143 (2c)** · Solapa *Declaraciones de la línea de otros turnos* (sólo lectura):
     `GET api/analisis/declaradas-linea?fechaInicio=&fechaFin=` (por defecto los últimos 30 días; hasta 366; tope 500 filas)
     con las detenciones **declaradas** (estado distinto de PENDIENTE_JUSTIFICACION) de sus líneas asignadas, de turnos
     que no son el actual. Lleva `[SinAjusteAlTurno]` (el filtro no le fija fechas, línea ni turno: la acción hace su propio
     alcance) y `[PermitidoEnTolerancia(SoloLectura = true)]`.
   - **T-1143 (2d)** · *Tablero gerencial* para el operario: si su rol tiene VER de `PRODUCCION.TABLERO_GERENCIAL`
     (**configuración**: Configuración → Roles y permisos; la matriz migrada y los scripts NO se lo dan), con su turno
     abierto usa fecha, línea y turno: `GET api/tablero/turnos` lista SÓLO sus líneas asignadas y
     `GET api/tablero/turno?turnoProduccionId=` le abre cualquier turno de esas líneas en **sólo lectura** con
     `PuedeDeclarar = false` (otra línea: 403 "Línea no asignada"). Su propio turno, como siempre (editable). Las dos
     acciones llevan `[SinAjusteAlTurno]`. Sin el permiso: como antes (su turno). El hub de SignalR también le deja seguir
     esos turnos. Alcance por línea del tablero ajeno con UNA regla (`TableroIndicadoresReglas.AlcanzaLineaAjena`) para la
     lista y para abrir: el obligado y el que es sólo operario, sus líneas (**sin líneas asignadas, ninguna**: antes la
     lista mostraba todas y al abrir daba 403); supervisor y gerencia sin líneas, todas (sin cambios).
   - **T-1143 (2d rehecho) · UN solo tablero para el operador** (reemplaza lo de arriba en lo que contradiga). Ver turnos
     anteriores de SUS líneas lo da **VER de `PRODUCCION.TABLERO`** (o del gerencial): ya no hace falta darle el gerencial
     al OPERARIO, y en producción se le **destilda** (paso de configuración de `deploy/T-1143-2d_INSTALAR.md`).
     `GET api/tablero/turnos` y `GET api/tablero/turno` piden `PRODUCCION.TABLERO` **o** `PRODUCCION.TABLERO_GERENCIAL`,
     llevan `[SinAjusteAlTurno]` y además **`[PermitidoEnTolerancia(SoloLectura = true)]`** (decisión: en la tolerancia
     también ve en sólo lectura sus líneas; sin pedir otro turno, el que terminó). Sin turno ni tolerancia: 409, sin cambios.
     Alcance: el obligado a turno, sus líneas asignadas (sin líneas, ninguna; otra línea 403 "Línea no asignada"); quien
     **no** es obligado y tiene **sólo** el tablero del turno (sin el gerencial; p. ej. un supervisor al que se le saca el
     gerencial), **también sus líneas asignadas** (decisión: sin el gerencial no hay vista "de planta"); con el gerencial,
     la regla de T-802 sin cambios. El hub deja seguir al obligado los turnos de sus líneas con el permiso del tablero.
     **Web**: en `/produccion/tablero`, botón *Ver otro turno* (fecha, sus líneas —las que devuelve la API— y turno); otro
     turno en sólo lectura con el cartel "Estás viendo T2 del 21/12/2026 · TANGO 2 · sólo lectura" y *Volver a mi turno*;
     sin Declarar ni aviso de pendientes; un turno cerrado no se refresca. **El obligado no ve "Tablero de producción
     (gerencial)" en el menú aunque su rol tenga el permiso** (`PermisosUsuario.MenuDe`; defensa) y si entra por la
     dirección va a `/produccion/tablero`. El gerencial es otra página (`TableroGerencial.razor`, usa `TableroOperador`
     con `Gerencial = true`): arregla que al ir del tablero al gerencial por el menú quedara en el modo anterior.
   - **T-1143** · `GET api/detenciones/{id}` (sólo esa lectura, `[DelTurno(..., LecturaEnSusLineas = true)]`): puede VER
     una detención de otro turno si es de una de sus líneas asignadas (el modal de sólo lectura de "otros turnos", de las
     declaraciones de la línea y del tablero gerencial). El análisis, las notas y toda escritura siguen atados a su turno.
4. **Al terminar su turno** ("Terminar mi turno") o si lo relevan, vuelve a quedar bloqueado: la Web vuelve a *Inicio de
   turno* (al terminar desde la barra, o con el 409 de la siguiente llamada).
5. **Turno automático (script 44): el turno es de la MÁQUINA**; lo abre y lo cierra el sistema a sus horas (ver
   `docs/diseno/T-798_modelo_produccion.md`, "Turno de máquina vs. sesión del operario"). Para el obligado:
   - "abrir/tomar" = **entrar** al turno ya abierto de la línea (o abrirlo si no existe, p. ej. línea no programada), con
     **producto obligatorio**: confirma el sugerido (heredado del turno anterior) o elige otro; sin producto, **400** con
     extensión `codigo` = `PRODUCTO_REQUERIDO`. Excepción: línea sin productos con objetivo → entra igual con la alerta
     "avisale al supervisor". Si ya está en un turno sin producto (o con el heredado sin confirmar), la Web lo devuelve a
     *Inicio de turno* hasta que lo confirme o elija.
   - **Tolerancia** (`ABM_Turnos.ToleranciaCierreOperadorMinutos`, 30 por defecto, editable en Configuración → Turnos): cuando
     el turno de máquina cierra (a la hora de fin, o porque entró el del turno siguiente: "lo pisa"), el operario sigue con
     su sesión hasta el fin + la tolerancia. Mientras tanto, sin turno abierto, **sólo** puede usar las acciones marcadas
     `[PermitidoEnTolerancia]`, ajustadas a ESE turno (como con turno abierto): ver y declarar sus detenciones
     (`GET api/detenciones/{id}`, `PUT api/detenciones/{id}`, `POST api/detenciones/{id}/notas`,
     `GET api/detenciones/{id}/declaracion`, `POST api/detenciones/{id}/declarar`), *Mis pendientes* y su contador
     (`api/analisis/pendientes`, `pendientes/conteo`), las lecturas de `api/catalogos/*` y `POST api/turnos-produccion/{id}/terminar`.
     Lo de otro turno → 403 "Fuera de tu turno"; lo demás → 409 TURNO_REQUERIDO. La Web le deja sólo *Inicio de turno*,
     *Mis pendientes*, declarar y el detalle de la detención, con un aviso arriba ("hasta las HH:mm podés declarar…").
     Vencida la tolerancia, el job le cierra el tramo: queda bloqueado como cualquier obligado sin turno. Si entra a otro
     turno, su sesión en tolerancia termina en ese momento (decisión: un solo turno por operario).
   - **T-1143 (2b, opción B) · Cierre de sesión con el turno.** La ventana para declarar y el login terminan juntos, con el
     mismo valor (`ToleranciaCierreOperadorMinutos`; en producción se baja a 15 por Configuración → Turnos, ver el
     instructivo del paquete). Qué se compara: el **inicio de la sesión** (hora del login con clave: claim `inicio_sesion`
     del token, que el refresh conserva; sin él, `iat`; sin ninguno, token viejo = anterior) contra el **límite** = fin del
     último tramo de operador del usuario (su `Hasta`: el FinReal del turno al vencer la tolerancia, o la hora en que
     terminó su turno o lo relevaron; si no tiene, el FinReal del turno cerrado) + la tolerancia de ese turno
     (`CierreSesionTurnoReglas`). Si el obligado **no es operador vigente de un turno abierto**, ya pasó el límite y la
     sesión empezó antes → **401** `codigo` = `TURNO_TERMINADO` en toda la API (también en lo exento: inicio de turno,
     abrir, relevar; así el que llega no entra con el login del anterior), salvo `POST api/auth/logout` y
     `GET api/turnos-produccion/mio/cierre-sesion` (`[PermitidoConTurnoTerminado]`). `POST api/auth/refresh` tampoco la
     revive: revoca el refresh token y responde el mismo 401. Con turno abierto nunca corta; en la tolerancia, tampoco.
     El que vuelve a entrar con su clave después del límite sigue como siempre (409 → Inicio de turno). Supervisores,
     administradores y demás roles no obligados: sin cambios. **Web**: `Shared/CierreSesionTurno.razor` (en la barra
     superior del layout, porque en la tolerancia no hay barra de turno) consulta `mio/cierre-sesion` al entrar y cada
     60 s, avisa 60 s antes, al llegar a 0 vuelve a preguntar y, vencida, hace `POST api/auth/logout` (revoca el refresh),
     logout local y lleva a `/login?turno=terminado` ("Terminó tu turno"). Cualquier 401 `TURNO_TERMINADO` (pestaña vieja,
     tablet) hace lo mismo (`SesionVencidaHandler`). "Cerrar sesión" ahora también llama a `api/auth/logout`.
   - El operario **no cierra el turno de máquina**: `POST api/turnos-produccion/{id}/cerrar` responde 400 antes de la hora de
     fin (sólo sirve si pasó la hora y el job no corrió). El cierre anticipado por supervisor no está (duda abierta).

Reglas de turno (para todos, no sólo obligados; en `TurnoProduccionService`):

- **Un solo operador vigente por turno**: el relevo cierra el tramo del anterior a la misma hora en que empieza el nuevo
  (sin superposición) y el índice único filtrado `UX_PRD_TurnosProduccionOperadores_Vigente` (script 40) lo garantiza en la
  base aunque dos relevos lleguen a la vez.
- **Un operario no tiene dos turnos abiertos**: si es el operador vigente del turno abierto de la línea A, no puede abrir ni
  tomar (ni el supervisor dejarlo vigente en) el de la línea B hasta cerrar A o ser relevado (409 "Ya tenés abierto…").
  Abrir el turno en curso de la **misma** línea sí puede: cierra el anterior de esa línea.

Configuración:

- Un rol obligado a turno necesita *Operar el turno* con VER, ALTA y MODIFICACIÓN (el configurador lo exige al guardar).
- **Alta de usuario en un solo circuito** (Configuración → Usuarios): roles + **líneas habilitadas**. Si algún rol elegido es
  obligado a turno, hace falta al menos una línea (la API lo valida; `GET api/usuarios/roles-obligados-turno` le dice a la
  pantalla cuáles son). La habilitación (`ABM_OperadoresLinea`, sin turno desde el script 40) también restringe al que es
  sólo operario a cargar detenciones en sus líneas.
- *Configuración → Maquinistas* queda **sólo como consulta** (quién está habilitado en qué línea): se sacaron el alta, la
  edición y la baja (API y pantalla) porque permitían cargar cosas imposibles (un operario con turno fijo distinto por línea,
  o líneas que no salen del usuario). Se dejó en el menú porque es la única vista "por línea" de las habilitaciones.
- Si a un usuario logueado le cambian los permisos, la Web vuelve a pedir `api/permisos/mios` al recibir un 403 y cada 5
  minutos: el menú se alinea sin volver a entrar.

## Matriz migrada

V = Ver, A = Alta, M = Modificación, B = Baja; — = nada. "(sin menú)" = función sin pantalla propia.

| Opción | Código | Ruta | ADMINISTRADOR | MANTENIMIENTO | SUPERVISOR | OPERARIO | GERENCIA |
|---|---|---|---|---|---|---|---|
| **General (sin menú)** | `GENERAL` | | | | | | |
| Consultas comunes (listas de líneas, equipos, fallas, turnos, productos y operadores) <br><sub>aplica: VER</sub> | `GENERAL.CATALOGOS` | (sin menú) | V | V | V | V | V |
| **Dashboard** (T-803: sólo los tableros) | `DASHBOARD` | | | | | | |
| Dashboard Admin (ex Reportes) <br><sub>aplica: VER · T-803: sin el operario</sub> | `DASHBOARD.REPORTES` | `/dashboard/reportes` | V | V | V | — | V |
| Presupuesto vs. real <br><sub>aplica: VER · T-803: de Producción a Dashboard</sub> | `PRODUCCION.PRESUPUESTO_REAL` | `/dashboard/produccion` | V | V | V | V | V |
| Tablero del turno <br><sub>aplica: VER · T-770, script 41 · T-803: a Dashboard</sub> | `PRODUCCION.TABLERO` | `/produccion/tablero` | — | — | V | V | — |
| Tablero de producción (gerencial) <br><sub>aplica: VER · T-770 iteración 2, script 42 · T-803: a Dashboard, con ruta</sub> | `PRODUCCION.TABLERO_GERENCIAL` | `/produccion/tablero/gerencial` | V | — | V | — | V |
| Horas programadas (en Maestros desde el script 45) <br><sub>aplica: VER,ALTA,BAJA</sub> | `DASHBOARD.HORAS_PROGRAMADAS` | `/maestros/horas-programadas` | V A B | — | V A B | — | — |
| Inicio (sin menú: lecturas del dashboard) <br><sub>aplica: VER · T-803: sin ruta</sub> | `DASHBOARD.INICIO` | (sin menú) | V | V | V | V | V |
| **Maestros** | `MAESTROS` | | | | | | |
| Líneas <br><sub>aplica: VER,ALTA,MOD</sub> | `MAESTROS.LINEAS` | `/maestros/lineas` | V A M | — | — | — | — |
| Equipos <br><sub>aplica: VER,ALTA,MOD</sub> | `MAESTROS.EQUIPOS` | `/maestros/equipos` | V A M | — | — | — | — |
| Tipos de falla <br><sub>aplica: VER,ALTA,MOD</sub> | `MAESTROS.TIPOS_FALLA` | `/maestros/tipos-falla` | V A M | — | — | — | — |
| Fallas <br><sub>aplica: VER,ALTA,MOD</sub> | `MAESTROS.FALLAS` | `/maestros/fallas` | V A M | — | — | — | — |
| Reglas de análisis <br><sub>aplica: VER,ALTA,MOD</sub> | `MAESTROS.REGLAS_ANALISIS` | `/maestros/reglas-analisis` | V A M | — | — | — | — |
| Puntos de control de proceso <br><sub>aplica: VER,ALTA,MOD</sub> | `MAESTROS.CONTROL_PROCESO` | `/maestros/control-proceso` | V A M | — | — | — | — |
| Planes de inspección <br><sub>aplica: VER,ALTA,MOD</sub> | `MAESTROS.INSPECCIONES` | `/maestros/inspecciones` | V A M | — | — | — | — |
| Productos <br><sub>aplica: VER,ALTA,MOD</sub> | `MAESTROS.PRODUCTOS` | `/maestros/productos` | V A M | — | — | — | — |
| Parámetros línea + producto <br><sub>aplica: VER,ALTA,MOD</sub> | `MAESTROS.PARAMETROS` | `/maestros/parametros-linea-producto` | V A M | — | — | — | — |
| Cámaras <br><sub>aplica: VER,ALTA,MOD,BAJA</sub> | `MAESTROS.CAMARAS` | `/maestros/camaras` | V A M B | — | — | — | — |
| Calidad (puntos y defectos) <br><sub>aplica: VER,ALTA,MOD</sub> | `MAESTROS.CALIDAD` | `/maestros/calidad` | V A M | — | — | — | — |
| **Detenciones** | `DETENCIONES` | | | | | | |
| Ver detenciones <br><sub>aplica: VER,ALTA,MOD,BAJA</sub> | `DETENCIONES.LISTADO` | `/detenciones` | V A M B | V A M | V A M | V A M | V |
| Mis pendientes (análisis de falla) <br><sub>aplica: VER,MOD</sub> | `DETENCIONES.PENDIENTES` | `/detenciones/pendientes` | V M | V M | V M | V M | V M |
| Base de soluciones <br><sub>aplica: VER</sub> | `DETENCIONES.SOLUCIONES` | `/detenciones/soluciones` | V | V | V | V | V |
| Declarar detención manual <br><sub>aplica: VER</sub> | `DETENCIONES.DECLARAR_MANUAL` | `/detenciones/declarar-manual` | V | V | V | — | — |
| Seguimiento y cierre de detenciones <br><sub>aplica: MOD</sub> | `DETENCIONES.SEGUIMIENTO` | (sin menú) | M | M | — | — | — |
| Notas en detenciones <br><sub>aplica: ALTA</sub> | `DETENCIONES.NOTAS` | (sin menú) | A | A | A | A | A |
| Corregir análisis cerrado <br><sub>aplica: MOD</sub> | `DETENCIONES.ANALISIS_CERRADO` | (sin menú) | M | — | M | — | — |
| **Producción** | `PRODUCCION` | | | | | | |
| Inicio de turno <br><sub>aplica: VER</sub> | `PRODUCCION.INICIO_TURNO` | `/produccion/inicio-turno` | — | — | — | V | — |
| Operar el turno (tomar, cambiar producto, relevar, cerrar) <br><sub>aplica: VER,ALTA,MOD</sub> | `PRODUCCION.OPERACION_TURNO` | (sin menú) | V A M | V A M | V A M | V A M | V |
| Turnos de producción (corregir turno cerrado y producción) <br><sub>aplica: VER,MOD</sub> | `PRODUCCION.TURNOS` | `/produccion/turnos` | V M | V M | V M | — | — |
| **Tareas de mantenimiento** | `TAREAS` | | | | | | |
| Pendientes y programadas <br><sub>aplica: VER,ALTA,MOD</sub> | `TAREAS.PENDIENTES` | `/tareas-mantenimiento` | V A M | V M | V A M | V A | V |
| Historial <br><sub>aplica: VER</sub> | `TAREAS.HISTORIAL` | `/tareas-mantenimiento/historial` | V | V | V | V | V |
| **Control de Proceso** | `CONTROL_PROCESO` | | | | | | |
| Controles de proceso <br><sub>aplica: VER,ALTA,MOD</sub> | `CONTROL_PROCESO.REGISTROS` | `/control-proceso` | V A M | V A M | V A | V A | V |
| **Inspecciones** | `INSPECCIONES` | | | | | | |
| Inspecciones <br><sub>aplica: VER,ALTA,MOD</sub> | `INSPECCIONES.EJECUCIONES` | `/inspecciones` | V A M | V A M | V A M | V A M | V |
| Panel NO OK <br><sub>aplica: VER,MOD</sub> | `INSPECCIONES.NO_OK` | `/inspecciones/hallazgos` | V M | V M | V | V | V |
| **Calidad** | `CALIDAD` | | | | | | |
| Registro de defectos <br><sub>aplica: VER,ALTA,MOD</sub> | `CALIDAD.REGISTRO` | `/calidad` | V A M | V M | V A M | V | V |
| Paradas y producción (cámara) <br><sub>aplica: VER</sub> | `CALIDAD.PARADAS_CAMARA` | `/paradas-camara` | V | V | V | V | V |
| **Configuración** | `CONFIG` | | | | | | |
| Turnos <br><sub>aplica: VER,ALTA,MOD</sub> | `CONFIG.TURNOS` | `/configuracion/turnos` | V A M | — | — | — | — |
| Maquinistas (consulta) <br><sub>aplica: VER</sub> | `CONFIG.MAQUINISTAS` | `/configuracion/maquinistas` | V | — | — | — | — |
| Usuarios <br><sub>aplica: VER,ALTA,MOD,BAJA</sub> | `CONFIG.USUARIOS` | `/configuracion/usuarios` | V A M B | — | — | — | — |
| Roles y permisos <br><sub>aplica: VER,MOD</sub> | `CONFIG.ROLES` | `/configuracion/roles` | V M | — | — | — | — |

## Mapa endpoint → (opción, acción)

Todas las acciones de los controllers (161 con permiso; 10 sin opción a propósito). Lo verifica
`PermisosCatalogoTests` (ninguna acción sin `[Permiso]` salvo esas, y los roles que habilita la matriz migrada son los de
antes, con los cambios deliberados de arriba).

| Verbo | Ruta | Opción · acción |
|---|---|---|
| GET | `api/analisis/{id:long}` | `DETENCIONES.LISTADO` o `DETENCIONES.PENDIENTES` · VER |
| PUT | `api/analisis/{id:long}` | `DETENCIONES.PENDIENTES` · MODIFICACION |
| POST | `api/analisis/{id:long}/cerrar` | `DETENCIONES.PENDIENTES` · MODIFICACION |
| PUT | `api/analisis/{id:long}/cerrado` | `DETENCIONES.ANALISIS_CERRADO` · MODIFICACION |
| POST | `api/analisis/{id:long}/adjuntos` | `DETENCIONES.PENDIENTES` · MODIFICACION |
| GET | `api/analisis/{id:long}/adjuntos/{adjuntoId:long}` | `DETENCIONES.LISTADO` o `DETENCIONES.PENDIENTES` · VER |
| GET | `api/analisis/pendientes` | `DETENCIONES.PENDIENTES` · VER |
| GET | `api/analisis/pendientes/conteo` | `DETENCIONES.PENDIENTES` · VER |
| GET | `api/analisis/soluciones` | `DETENCIONES.SOLUCIONES` · VER |
| POST | `api/auth/login` | sin opción (anónimo, con clave o login) |
| POST | `api/auth/refresh` | sin opción (anónimo, con clave o login) |
| POST | `api/auth/logout` | sin opción (sesión propia / menú) |
| POST | `api/auth/change-password` | sin opción (sesión propia / menú) |
| GET | `api/auth/me` | sin opción (sesión propia / menú) |
| POST | `api/auth/seed-passwords` | sin opción (anónimo, con clave o login) |
| GET | `api/calendario-lineas/lineas` | `DASHBOARD.HORAS_PROGRAMADAS` · VER |
| GET | `api/calendario-lineas/{lineaId:int}` | `DASHBOARD.HORAS_PROGRAMADAS` · VER |
| POST | `api/calendario-lineas/{lineaId:int}` | `DASHBOARD.HORAS_PROGRAMADAS` · ALTA |
| POST | `api/calendario-lineas/versiones/{id:int}/desactivar` | `DASHBOARD.HORAS_PROGRAMADAS` · BAJA |
| GET | `api/calidad/registros` | `CALIDAD.REGISTRO` · VER |
| GET | `api/calidad/registros/{id:long}` | `CALIDAD.REGISTRO` · VER |
| GET | `api/calidad/registros/{id:long}/imagen` | `CALIDAD.REGISTRO` · VER |
| POST | `api/calidad/registros` | `CALIDAD.REGISTRO` · ALTA |
| POST | `api/calidad/registros/{id:long}/revision` | `CALIDAD.REGISTRO` · MODIFICACION |
| POST | `api/calidad/registros/{id:long}/detencion` | `CALIDAD.REGISTRO` · MODIFICACION |
| GET | `api/calidad/puntos-control` | `CALIDAD.REGISTRO` o `MAESTROS.CALIDAD` · VER |
| POST | `api/calidad/puntos-control` | `MAESTROS.CALIDAD` · ALTA |
| PUT | `api/calidad/puntos-control/{id:int}` | `MAESTROS.CALIDAD` · MODIFICACION |
| GET | `api/calidad/tipos-defecto` | `CALIDAD.REGISTRO` o `MAESTROS.CALIDAD` · VER |
| POST | `api/calidad/tipos-defecto` | `MAESTROS.CALIDAD` · ALTA |
| PUT | `api/calidad/tipos-defecto/{id:int}` | `MAESTROS.CALIDAD` · MODIFICACION |
| POST | `api/calidad/ingesta` | sin opción (anónimo, con clave o login) |
| GET | `api/camaras` | `MAESTROS.CAMARAS` o `CALIDAD.PARADAS_CAMARA` o `MAESTROS.CALIDAD` · VER |
| GET | `api/camaras/{id:int}` | `MAESTROS.CAMARAS` o `CALIDAD.PARADAS_CAMARA` o `MAESTROS.CALIDAD` · VER |
| POST | `api/camaras` | `MAESTROS.CAMARAS` · ALTA |
| PUT | `api/camaras/{id:int}` | `MAESTROS.CAMARAS` · MODIFICACION |
| POST | `api/camaras/{id:int}/desactivar` | `MAESTROS.CAMARAS` · BAJA |
| GET | `api/camaras/configuracion` | sin opción (anónimo, con clave o login) |
| GET | `api/catalogos/lineas` | `GENERAL.CATALOGOS` · VER |
| GET | `api/catalogos/lineas/{id:int}` | `GENERAL.CATALOGOS` · VER |
| POST | `api/catalogos/lineas` | `MAESTROS.LINEAS` · ALTA |
| PUT | `api/catalogos/lineas/{id:int}` | `MAESTROS.LINEAS` · MODIFICACION |
| GET | `api/catalogos/equipos` | `GENERAL.CATALOGOS` · VER |
| GET | `api/catalogos/equipos/{id:int}` | `GENERAL.CATALOGOS` · VER |
| POST | `api/catalogos/equipos` | `MAESTROS.EQUIPOS` · ALTA |
| PUT | `api/catalogos/equipos/{id:int}` | `MAESTROS.EQUIPOS` · MODIFICACION |
| GET | `api/catalogos/tipos-falla` | `GENERAL.CATALOGOS` · VER |
| GET | `api/catalogos/tipos-falla/{id:int}` | `GENERAL.CATALOGOS` · VER |
| POST | `api/catalogos/tipos-falla` | `MAESTROS.TIPOS_FALLA` · ALTA |
| PUT | `api/catalogos/tipos-falla/{id:int}` | `MAESTROS.TIPOS_FALLA` · MODIFICACION |
| GET | `api/catalogos/detalles-falla` | `GENERAL.CATALOGOS` · VER |
| GET | `api/catalogos/detalles-falla/{id:int}` | `GENERAL.CATALOGOS` · VER |
| POST | `api/catalogos/detalles-falla` | `MAESTROS.FALLAS` · ALTA |
| PUT | `api/catalogos/detalles-falla/{id:int}` | `MAESTROS.FALLAS` · MODIFICACION |
| GET | `api/catalogos/turnos` | `GENERAL.CATALOGOS` · VER |
| GET | `api/catalogos/turnos/{id:int}` | `GENERAL.CATALOGOS` · VER |
| GET | `api/catalogos/turnos/actual` | `GENERAL.CATALOGOS` · VER |
| POST | `api/catalogos/turnos` | `CONFIG.TURNOS` · ALTA |
| PUT | `api/catalogos/turnos/{id:int}` | `CONFIG.TURNOS` · MODIFICACION |
| GET | `api/catalogos/reglas-analisis` | `MAESTROS.REGLAS_ANALISIS` · VER |
| GET | `api/catalogos/reglas-analisis/{id:int}` | `MAESTROS.REGLAS_ANALISIS` · VER |
| POST | `api/catalogos/reglas-analisis` | `MAESTROS.REGLAS_ANALISIS` · ALTA |
| PUT | `api/catalogos/reglas-analisis/{id:int}` | `MAESTROS.REGLAS_ANALISIS` · MODIFICACION |
| GET | `api/catalogos/tiempos-programados` | `DASHBOARD.HORAS_PROGRAMADAS` · VER |
| POST | `api/catalogos/tiempos-programados` | `DASHBOARD.HORAS_PROGRAMADAS` · ALTA |
| POST | `api/catalogos/tiempos-programados/{id:int}/desactivar` | `DASHBOARD.HORAS_PROGRAMADAS` · BAJA |
| GET | `api/catalogos/maquinistas` | `GENERAL.CATALOGOS` · VER |
| GET | `api/catalogos/maquinistas/{id:int}` | `GENERAL.CATALOGOS` · VER |
| GET | `api/catalogos/maquinistas/por-usuario/{usuarioId}` | `GENERAL.CATALOGOS` · VER |
| GET | `api/catalogos/maquinistas/mis-asignaciones` | `GENERAL.CATALOGOS` · VER |
| GET | `api/catalogos/productos` | `GENERAL.CATALOGOS` · VER |
| GET | `api/catalogos/productos/{id:int}` | `GENERAL.CATALOGOS` · VER |
| GET | `api/conteo-camara/paradas` | `CALIDAD.PARADAS_CAMARA` o `PRODUCCION.TURNOS` o `PRODUCCION.PRESUPUESTO_REAL` o `DETENCIONES.LISTADO` · VER |
| GET | `api/conteo-camara/produccion` | `CALIDAD.PARADAS_CAMARA` o `PRODUCCION.TURNOS` o `PRODUCCION.PRESUPUESTO_REAL` o `DETENCIONES.LISTADO` · VER |
| GET | `api/conteo-camara/alertas` | `CALIDAD.PARADAS_CAMARA` o `PRODUCCION.TURNOS` o `PRODUCCION.PRESUPUESTO_REAL` o `DETENCIONES.LISTADO` · VER |
| POST | `api/conteo-camara/ingesta` | sin opción (anónimo, con clave o login) |
| GET | `api/control-proceso/plantilla/{lineaId:int}` | `MAESTROS.CONTROL_PROCESO` · VER |
| POST | `api/control-proceso/grupos` | `MAESTROS.CONTROL_PROCESO` · ALTA |
| PUT | `api/control-proceso/grupos/{id:int}` | `MAESTROS.CONTROL_PROCESO` · MODIFICACION |
| POST | `api/control-proceso/puntos` | `MAESTROS.CONTROL_PROCESO` · ALTA |
| PUT | `api/control-proceso/puntos/{id:int}` | `MAESTROS.CONTROL_PROCESO` · MODIFICACION |
| GET | `api/dashboard` | `DASHBOARD.INICIO` o `DASHBOARD.REPORTES` · VER |
| GET | `api/dashboard/resumen` | `DASHBOARD.INICIO` o `DASHBOARD.REPORTES` · VER |
| GET | `api/dashboard/detenciones-por-linea` | `DASHBOARD.INICIO` o `DASHBOARD.REPORTES` · VER |
| GET | `api/dashboard/detenciones-por-tipo-falla` | `DASHBOARD.INICIO` o `DASHBOARD.REPORTES` · VER |
| GET | `api/dashboard/top-detalles-falla` | `DASHBOARD.INICIO` o `DASHBOARD.REPORTES` · VER |
| GET | `api/dashboard/tendencia` | `DASHBOARD.INICIO` o `DASHBOARD.REPORTES` · VER |
| GET | `api/dashboard/indisponibilidad` | `DASHBOARD.INICIO` o `DASHBOARD.REPORTES` · VER |
| GET | `api/dashboard/fallos-mayores` | `DASHBOARD.INICIO` o `DASHBOARD.REPORTES` · VER |
| GET | `api/dashboard/pareto` | `DASHBOARD.INICIO` o `DASHBOARD.REPORTES` · VER |
| GET | `api/dashboard/tiempo-programado` | `DASHBOARD.INICIO` o `DASHBOARD.REPORTES` · VER |
| GET | `api/detenciones/{id:long}/declaracion` | `DETENCIONES.LISTADO` · VER |
| POST | `api/detenciones/{id:long}/declarar` | `DETENCIONES.LISTADO` · ALTA |
| GET | `api/detenciones/aviso-fin-turno` | `DETENCIONES.LISTADO` · VER |
| GET | `api/detenciones` | `DETENCIONES.LISTADO` · VER |
| GET | `api/detenciones/{id:long}` | `DETENCIONES.LISTADO` · VER |
| POST | `api/detenciones` | `DETENCIONES.LISTADO` · ALTA |
| POST | `api/detenciones/{id:long}/cerrar` | `DETENCIONES.SEGUIMIENTO` · MODIFICACION |
| POST | `api/detenciones/{id:long}/notas` | `DETENCIONES.NOTAS` · ALTA |
| GET | `api/detenciones/abiertas` | `DETENCIONES.LISTADO` · VER |
| PUT | `api/detenciones/{id:long}` | `DETENCIONES.LISTADO` · MODIFICACION |
| POST | `api/detenciones/{id:long}/iniciar-seguimiento` | `DETENCIONES.SEGUIMIENTO` · MODIFICACION |
| GET | `api/detenciones/resumen-turno` | `DETENCIONES.LISTADO` · VER |
| GET | `api/detenciones/export/xlsx` | `DETENCIONES.LISTADO` · VER |
| POST | `api/detenciones/previsualizar-analisis` | `DETENCIONES.LISTADO` · ALTA |
| POST | `api/detenciones/{id:long}/eliminar` | `DETENCIONES.LISTADO` · BAJA |
| POST | `api/detenciones/{id:long}/restaurar` | `DETENCIONES.LISTADO` · BAJA |
| GET | `api/detenciones/export/csv` | `DETENCIONES.LISTADO` · VER |
| GET | `api/detenciones/superpuestas` | `DETENCIONES.LISTADO` · ALTA |
| GET | `api/indicadores/turno/{turnoProduccionId:long}` | `PRODUCCION.PRESUPUESTO_REAL` o `PRODUCCION.TURNOS` o `PRODUCCION.OPERACION_TURNO` · VER |
| GET | `api/indicadores/produccion` | `PRODUCCION.PRESUPUESTO_REAL` · VER |
| GET | `api/inspecciones/maestro/plantilla/{lineaId:int}` | `MAESTROS.INSPECCIONES` · VER |
| POST | `api/inspecciones/maestro/planes` | `MAESTROS.INSPECCIONES` · ALTA |
| PUT | `api/inspecciones/maestro/planes/{id:int}` | `MAESTROS.INSPECCIONES` · MODIFICACION |
| POST | `api/inspecciones/maestro/puntos` | `MAESTROS.INSPECCIONES` · ALTA |
| PUT | `api/inspecciones/maestro/puntos/{id:int}` | `MAESTROS.INSPECCIONES` · MODIFICACION |
| GET | `api/inspecciones/planes-linea/{lineaId:int}` | `INSPECCIONES.EJECUCIONES` · VER |
| POST | `api/inspecciones/ejecuciones/{id:long}/cerrar` | `INSPECCIONES.EJECUCIONES` · MODIFICACION |
| GET | `api/inspecciones/planes` | `INSPECCIONES.EJECUCIONES` · VER |
| GET | `api/inspecciones/pendientes` | `INSPECCIONES.EJECUCIONES` · VER |
| GET | `api/inspecciones/planes/{planId:int}` | `INSPECCIONES.EJECUCIONES` · VER |
| POST | `api/inspecciones/ejecuciones` | `INSPECCIONES.EJECUCIONES` · ALTA |
| GET | `api/inspecciones/ejecuciones/{id:long}` | `INSPECCIONES.EJECUCIONES` · VER |
| POST | `api/inspecciones/ejecuciones/guardar` | `INSPECCIONES.EJECUCIONES` · ALTA |
| GET | `api/inspecciones/ejecuciones` | `INSPECCIONES.EJECUCIONES` · VER |
| GET | `api/inspecciones/no-ok` | `INSPECCIONES.NO_OK` · VER |
| GET | `api/inspecciones/no-ok/paginado` | `INSPECCIONES.NO_OK` · VER |
| POST | `api/inspecciones/no-ok/{id:long}/resolver` | `INSPECCIONES.NO_OK` · MODIFICACION |
| GET | `api/productos-maestro` | `GENERAL.CATALOGOS` · VER |
| GET | `api/productos-maestro/{id:int}` | `GENERAL.CATALOGOS` · VER |
| POST | `api/productos-maestro` | `MAESTROS.PRODUCTOS` · ALTA |
| PUT | `api/productos-maestro/{id:int}` | `MAESTROS.PRODUCTOS` · MODIFICACION |
| POST | `api/productos-maestro/skus` | `MAESTROS.PRODUCTOS` · ALTA |
| PUT | `api/productos-maestro/skus/{skuId:int}` | `MAESTROS.PRODUCTOS` · MODIFICACION |
| GET | `api/parametros-linea-producto` | `MAESTROS.PARAMETROS` · VER |
| POST | `api/parametros-linea-producto` | `MAESTROS.PARAMETROS` · ALTA |
| PUT | `api/parametros-linea-producto/{id:int}` | `MAESTROS.PARAMETROS` · MODIFICACION |
| GET | `api/permisos/mios` | sin opción (sesión propia / menú) |
| GET | `api/permisos/roles` | `CONFIG.ROLES` · VER |
| PUT | `api/permisos/roles/{roleId}` | `CONFIG.ROLES` · MODIFICACION |
| POST | `api/registrosproceso/iniciar` | `CONTROL_PROCESO.REGISTROS` · ALTA |
| GET | `api/registrosproceso/{id:long}` | `CONTROL_PROCESO.REGISTROS` · VER |
| POST | `api/registrosproceso/guardar-valores` | `CONTROL_PROCESO.REGISTROS` · ALTA |
| POST | `api/registrosproceso/{id:long}/cerrar` | `CONTROL_PROCESO.REGISTROS` · MODIFICACION |
| GET | `api/registrosproceso` | `CONTROL_PROCESO.REGISTROS` · VER |
| GET | `api/registrosproceso/grupos/{lineaId:int}/{productoId:int}` | `CONTROL_PROCESO.REGISTROS` · VER |
| GET | `api/tablero/turno` | `PRODUCCION.TABLERO` o `PRODUCCION.TABLERO_GERENCIAL` · VER (obligado a turno: su turno, u otro de sus líneas por `turnoProduccionId` en sólo lectura; resto: `lineaId`, sólo lectura; `turnoProduccionId` con el gerencial, regla de T-802; con sólo el tablero, sus líneas) |
| GET | `api/tablero/turnos` | `PRODUCCION.TABLERO` o `PRODUCCION.TABLERO_GERENCIAL` · VER (líneas al alcance y sus turnos de la fecha; obligado o sin el gerencial: sus líneas) |
| GET | `api/tareas-mantenimiento` | `TAREAS.PENDIENTES` · VER |
| GET | `api/tareas-mantenimiento/historial` | `TAREAS.HISTORIAL` · VER |
| POST | `api/tareas-mantenimiento` | `TAREAS.PENDIENTES` · ALTA |
| POST | `api/tareas-mantenimiento/programar` | `TAREAS.PENDIENTES` · MODIFICACION |
| POST | `api/tareas-mantenimiento/{id:long}/cerrar` | `TAREAS.PENDIENTES` · MODIFICACION |
| GET | `api/turnos-produccion/propuesta` | `PRODUCCION.OPERACION_TURNO` · VER |
| POST | `api/turnos-produccion/abrir` | `PRODUCCION.OPERACION_TURNO` · ALTA |
| POST | `api/turnos-produccion/{id:long}/cambiar-producto` | `PRODUCCION.OPERACION_TURNO` · MODIFICACION |
| POST | `api/turnos-produccion/{id:long}/relevar` | `PRODUCCION.OPERACION_TURNO` · MODIFICACION |
| POST | `api/turnos-produccion/{id:long}/cerrar` | `PRODUCCION.OPERACION_TURNO` · MODIFICACION (turno automático: sólo pasada la hora de fin) |
| POST | `api/turnos-produccion/{id:long}/terminar` | `PRODUCCION.OPERACION_TURNO` · MODIFICACION ("Terminar mi turno"; permitido en la tolerancia) |
| GET | `api/turnos-produccion/mio/tolerancia` | `PRODUCCION.OPERACION_TURNO` · VER (sin turno obligatorio) |
| GET | `api/turnos-produccion/actual` | `PRODUCCION.OPERACION_TURNO` · VER |
| GET | `api/turnos-produccion/mio` | `PRODUCCION.OPERACION_TURNO` · VER |
| GET | `api/turnos-produccion` | `PRODUCCION.TURNOS` · VER |
| POST | `api/turnos-produccion/{id:long}/corregir-operador` | `PRODUCCION.TURNOS` · MODIFICACION |
| POST | `api/turnos-produccion/{id:long}/corregir-producto` | `PRODUCCION.TURNOS` · MODIFICACION |
| POST | `api/turnos-produccion/{id:long}/produccion` | `PRODUCCION.TURNOS` · MODIFICACION |
| GET | `api/usuarios` | `CONFIG.USUARIOS` o `CONFIG.MAQUINISTAS` o `MAESTROS.REGLAS_ANALISIS` · VER |
| GET | `api/usuarios/{id}` | `CONFIG.USUARIOS` · VER |
| POST | `api/usuarios` | `CONFIG.USUARIOS` · ALTA |
| PUT | `api/usuarios/{id}` | `CONFIG.USUARIOS` · MODIFICACION |
| GET | `api/usuarios/roles` | `CONFIG.USUARIOS` · VER |
| GET | `api/usuarios/roles-obligados-turno` | `CONFIG.USUARIOS` · VER |
| DELETE | `api/usuarios/{id}` | `CONFIG.USUARIOS` · BAJA |
| POST | `api/usuarios/{id}/reset-password` | `CONFIG.USUARIOS` · MODIFICACION |

## Menú de dashboards (T-803, script 43)

Pedido de Emiliano (testeo 23/11): "pocos dashboards claros". La sección **Dashboard** del menú tiene SÓLO:

| Orden | Entrada | Ruta | Opción | Quién la ve (matriz) |
|---|---|---|---|---|
| 1 | Dashboard Admin (ex *Reportes*; título de la página también) | `/dashboard/reportes` | `DASHBOARD.REPORTES` | ADMINISTRADOR, MANTENIMIENTO, SUPERVISOR, GERENCIA |
| 2 | Presupuesto vs. real | `/dashboard/produccion` | `PRODUCCION.PRESUPUESTO_REAL` | todos |
| 3 | Tablero del turno | `/produccion/tablero` | `PRODUCCION.TABLERO` | SUPERVISOR, OPERARIO |
| 4 | Tablero de producción (gerencial) | `/produccion/tablero/gerencial` | `PRODUCCION.TABLERO_GERENCIAL` | ADMINISTRADOR, SUPERVISOR, GERENCIA |
| 5 | Horas programadas (queda donde estaba) | `/configuracion/horas-programadas` | `DASHBOARD.HORAS_PROGRAMADAS` | ADMINISTRADOR, SUPERVISOR |

> **Script 45 (pedido de Emiliano, 24/11): *Horas programadas* pasó a la sección *Maestros*** (orden 10, después de
> *Parámetros línea + producto*; *Cámaras* y *Calidad* corren un lugar), con ruta `/maestros/horas-programadas`
> (`/configuracion/horas-programadas` sigue como alias de la página). El **código** queda `DASHBOARD.HORAS_PROGRAMADAS` por
> compatibilidad: los `[Permiso]` de la API y las filas de `CFG_PermisosRol` no cambian (ADMINISTRADOR y SUPERVISOR la
> siguen viendo; lo editado desde el configurador se conserva). Si se vuelve a correr el 43, correr otra vez el 45.

- Las tres de producción **conservan el código** (`PRODUCCION.*`: lo usan los `[Permiso]` de la API y las filas de
  `CFG_PermisosRol`); sólo cambian de padre. Por eso el test de consistencia del catálogo admite que esas tres no empiecen
  con el código de su sección. En *Producción* quedan *Inicio de turno* y *Turnos de producción* (sin duplicados).
- **"Dashboard de Control" (`/` y `/dashboard`) salió del menú y se quitó la página** (`Pages/Dashboard.razor` y su tarjeta
  `Shared/PresupuestoRealTurnos.razor`: no las usaba nada más; sus datos están en Dashboard Admin y en Presupuesto vs. real).
  `/` y `/dashboard` son ahora `Pages/Inicio.razor`, que **redirige según los permisos** (`Shared/RutasInicio`):
  obligado a turno (operario) → `/produccion/tablero` (sin turno abierto, el layout lo lleva antes a *Inicio de turno*,
  como siempre); con Dashboard Admin (administrador, mantenimiento, supervisor, gerencia) → `/dashboard/reportes`; si no,
  tablero del turno, presupuesto vs. real, gerencial, la primera pantalla de su menú o `/detenciones`. La raíz no exige
  permiso (sólo redirige). El destino por defecto del login no cambió (`/detenciones`, o el tablero para el operario).
- `DASHBOARD.INICIO` queda **sin ruta** (no sale en el menú) y con sus permisos: sigue habilitando las lecturas de
  `api/dashboard/*` (junto con Dashboard Admin), así la API no cambia de comportamiento.
- **Permiso**: Dashboard Admin deja de ser del OPERARIO. `CatalogoPermisos.Quitados` lo declara; el script 43 y la semilla
  de la API lo sacan **sólo si la fila no se editó desde el configurador** (`ModificadoPorUsuarioId` = `SCRIPT-39-T802` o
  `SYSTEM-SEED`) y la marcan `SCRIPT-43-T803` (la fila queda en 0, no se borra; el rollback busca esa marca).
- Script **43** (`43_t803_menu_dashboards.sql` + rollback): actualiza sólo nombre, padre, ruta y orden de las 6 opciones
  que cambian (no `AccionesAplicables` ni `Activo`). Si se vuelve a correr el 39, 41 o 42 (que reescriben esas opciones),
  correr otra vez el 43; la API de T-803 igual lo corrige al arrancar con su semilla.
- Textos e íconos del menú: `Shared/MenuUi.cs` (antes dentro de `NavMenu.razor`).

## Tablero del operador (T-770)

- `PRODUCCION.TABLERO` (script **41**, también en `CatalogoPermisos.cs` y la semilla): VER para OPERARIO y SUPERVISOR.
  Administrador, mantenimiento y gerencia no lo tienen en la matriz: se les puede dar desde Roles y permisos.
- `GET api/tablero/turno`: el obligado a turno ve **su** turno (el filtro de turno obligatorio fija la línea; sin turno, 409);
  el resto pasa `lineaId` y lo ve en **sólo lectura** (el que es sólo operario, únicamente en sus líneas).
- Hub SignalR `/hubs/tablero` (sin opción en el mapa de controllers): exige sesión; `Seguir(turnoProduccionId)` exige VER del
  tablero (o del gerencial) y, al obligado a turno, que sea su turno. Sólo avisa "cambió el turno N"; los datos se piden a la API.

### Tablero gerencial (T-770 iteración 2)

- `PRODUCCION.TABLERO_GERENCIAL` (script **42**, también en `CatalogoPermisos.cs` y la semilla): VER para ADMINISTRADOR,
  SUPERVISOR y GERENCIA. El 42 la cargó sin ruta de menú; desde T-803 (script 43) está en *Dashboard* como
  "Tablero de producción (gerencial)" con ruta `/produccion/tablero/gerencial` (la página exige esa opción); el supervisor
  además tiene el acceso "Otros turnos (gerencial)" desde su tablero. Mismos 4 indicadores que el operador, en sólo lectura, para cualquier línea y turno (en curso o cerrado):
  fecha de producción + línea + turno (`GET api/tablero/turnos?fecha=` y `GET api/tablero/turno?turnoProduccionId=`).
- **Alcance por línea** (en la API, para `lineaId` y `turnoProduccionId`): la regla de T-802 de la corrección de turnos
  (`TableroIndicadoresReglas.AlcanzaLinea`): ADMINISTRADOR y MANTENIMIENTO todas; el resto sus líneas (sin líneas asignadas,
  todas); el que es sólo operario, únicamente sus líneas. Fuera de alcance: 403.
- ~~El obligado a turno no puede ver otro turno~~ (T-1143 2d): ve otros turnos de sus líneas en sólo lectura desde su propio
  tablero ("Ver otro turno"); el gerencial queda para supervisión y gerencia (el obligado no lo ve en el menú).
- Los turnos en curso se siguen actualizando en línea en el modo gerencial (el hub acepta el permiso gerencial).

## Tests

- `PermisosCatalogoTests`: todas las acciones mapeadas, códigos y acciones válidos, catálogo consistente y, para cada
  una de las 159 acciones que tenían autorización, los roles de la matriz migrada = los de antes.
- `PermisosApiTests` (API entera con WebApplicationFactory, SQLite y SQL Server): 2xx con permiso, 403 sin VER en GET,
  sin ALTA en POST, sin MODIFICACIÓN en PUT/corregir y sin BAJA en eliminar/desactivar (detenciones, turnos de producción,
  maestros, cámaras, configuración); el cambio desde el configurador vale en la siguiente request; el ADMINISTRADOR no puede
  quitarse "Roles y permisos"; la semilla es la matriz migrada y no pisa lo editado.
- `Script39PermisosTests` (SQL Server): el script carga exactamente el catálogo y la matriz, es idempotente, no pisa lo
  editado, y el rollback se puede correr dos veces y volver a aplicar.
- `PermisosWebTests`: los códigos de la Web son los del catálogo, cada ruta exige su opción, menú y botones por permiso.
- T-803: `MenuDashboardsTests` (API entera, SQLite y SQL Server: `api/permisos/mios` por rol trae en Dashboard exactamente
  los tableros esperados, sin "Dashboard de Control" ni duplicados en Producción; la semilla saca Dashboard Admin al operario
  sólo si la fila no se editó), `Script43MenuDashboardsTests` (SQL Server: menú = catálogo, idempotente, no pisa lo editado,
  rollback dos veces y volver a aplicar) y `MenuDashboardsWebTests` (Web: menú por rol con sus textos, el `NavMenu`
  dibujado sin "Dashboard de Control", y a dónde va `/` por rol).
