# Reportar contenido

`POST /api/reports` requiere autenticación. El cuerpo contiene `contentType`, `targetId` y `reason`. Los tipos son `review`, `comment`, `message` y `profile`. `targetId` lleva el ID en texto o el nombre de usuario para perfiles. Los motivos son `harassment`, `hate`, `spam` y `other`.

El servidor responde `202` con un recibo. La misma cuenta obtiene el mismo recibo al reenviar un reporte de la misma versión del contenido. Un recurso inaccesible, inexistente, retirado o propio devuelve `404`. Un perfil requiere acceso a la ficha completa. El límite predeterminado es de diez solicitudes por minuto por cuenta y es configurable en `RateLimit:ReportsWrite`.

La evidencia se guarda protegida por ASP.NET Data Protection. Para una reseña se conserva texto y puntuación, para comentarios y mensajes su texto y para perfiles la biografía, el usuario y la referencia al avatar. La referencia al avatar identifica el archivo al reportar. Los bytes de la imagen se conservan en el almacenamiento de avatares según su propio ciclo de vida. El recibo solo devuelve el ID del reporte. El detalle del caso permite leer la evidencia durante el plazo de retención.

El despliegue debe conservar las claves de Data Protection para recuperar evidencia anterior después de reemplazar una instancia.

Para probarlo, abrí dos cuentas. Desde la segunda, reportá una reseña, comentario o mensaje visible de la primera y elegí un motivo. Probá repetir el envío y consultá el recibo desde la API. Un mensaje de un grupo privado devuelve `404` a una cuenta que no sea miembro.

## Visibilidad por moderación

Las reseñas ocultas desaparecen de las listas de juegos y grupos, del detalle, el feed y el historial asociado, incluso para su autor. El estado personal de la entrada se conserva y vuelve a aplicarse al restaurar. Una reseña oculta devuelve `404` al consultarla y `409 review_moderated` al enviarla de nuevo. Los comentarios ocultos se excluyen de las listas, reacciones y notificaciones existentes. El contenido moderado se excluye de nuevos reportes.

Los mensajes ocultos se omiten del historial y de la consulta de estado del chat. Los clientes eliminan las copias al reconciliar el historial. Restaurar un mensaje eliminado por su autor o por el dueño del grupo conserva ese retiro y su marcador. Un perfil conserva nombre de usuario, relaciones y reglas de privacidad. Los campos bio y avatar se ocultan y el archivo deja de servirse por su URL durante la moderación.

La transición de moderación conserva los datos y ajusta los acumulados en la misma transacción. Repetir el mismo estado deja los contadores intactos. El autor conserva la operación de borrado previa para reseñas y comentarios. El servicio de cambio de visibilidad es interno y participa en la transacción de resolución del caso.

La migración `UpdateReviewDeletionTriggerForModeration` actualiza el trigger que descuenta reseñas al borrar una cuenta. Con el registro binario habilitado, ejecutala con el usuario de migraciones autorizado a crear triggers.

## Cola de reportes

La identidad del caso se compone del tipo, ID y versión del contenido. La migración agrupa los reportes existentes y conserva cada denunciante, motivo y evidencia cifrada. Los motivos acoso y odio dan prioridad alta a un caso pendiente. El resto empieza con prioridad normal. Los reportes posteriores de la misma versión se agregan al mismo caso y conservan su estado.

- `GET /api/moderation/cases` lista abiertos y en revisión por defecto. Acepta `status` (`open`, `inReview`, `resolved`, `dismissed`), `priority` (`normal`, `high`) y `contentType`. Ordena primero por prioridad alta, luego por antigüedad e ID.
- `GET /api/moderation/cases/{id}` devuelve el caso, la evidencia capturada y una página de reportes. La evidencia puede ser nula por vencimiento o si las claves para descifrarla ya no están disponibles. El campo `evidenceExpired` distingue el vencimiento. La cola solo devuelve metadatos.
- `POST /api/moderation/cases/{id}/claim` recibe `{"concurrencyToken":"..."}`. Si el caso está abierto y el token coincide, lo asigna al actor del JWT, cambia su estado a `inReview` y devuelve un token nuevo. Si otro moderador ya lo reclamó o el token cambió, responde `409 moderation_case_conflict`.

Las dos consultas usan `page` desde 1 y `pageSize` de 1 a 50, con 20 por defecto, y devuelven `hasMore`. Todos los endpoints requieren `RequireModerator` (Moderator o Admin) y responden con `Cache-Control: no-store`. Los moderadores solo ven casos sobre contenido ajeno. El detalle puede incluir evidencia de un mensaje de un grupo privado, siempre limitada al mensaje reportado. La asignación y el token son independientes de los nuevos reportes que entren al caso.

## Resolver un caso

`POST /api/moderation/cases/{id}/resolve` requiere rol Moderator o Admin, la asignación a quien hace la solicitud y el token vigente. El cuerpo lleva `action`, `reason` y `concurrencyToken`. El motivo se guarda como texto plano y admite hasta 500 caracteres.

- `hide` oculta la versión reportada y ajusta los contadores cuando corresponde.
- `warn` registra la advertencia y notifica al autor. La visibilidad se conserva.
- `dismiss` cierra el caso y avisa a quienes habían reportado esa versión al momento del cierre.
- `restore` revierte una decisión de ocultación una sola vez. El caso permanece resuelto y se agrega una decisión de restauración.

Las acciones de ocultación y restauración rechazan una versión modificada o eliminada con `409`. El moderador puede advertir o descartar a partir de la evidencia guardada aunque el contenido original haya cambiado. Cada transición exitosa cambia el token y guarda la decisión, el estado, los contadores y el evento en una transacción. La entrega de la notificación ocurre después. Los avisos omiten identidad del moderador, motivación y evidencia.

La prueba concurrente de MySQL requiere `PLAYTROUGHT_MODERATION_TEST_MYSQL` con una conexión local a un esquema vacío con prefijo `playtrought_moderation_test_`. Ejecutá el filtro `FullyQualifiedName~MySqlCommitsOnlyOneConcurrentResolutionAndRestoresRatingTotals` en el proyecto de pruebas. El resto de la suite usa SQLite.

## Auditoría y retención

`GET /api/admin/moderation/decisions` requiere Admin. Acepta `action`, `actorId`, `caseId`, `source` (`human` o `ai`), `from` y `to` (días UTC inclusive), además de `page` y `pageSize`. Devuelve las decisiones de más reciente a más antigua con el ID estable del actor, nombre de usuario actual, motivo, versión y estados anterior y final. La API ofrece solo lectura del historial. La respuesta excluye evidencia, denunciantes y tokens de concurrencia. `canOpenCase` indica si ese administrador puede ir al detalle.

La evidencia cifrada de un caso cerrado vence 90 días después de su primera resolución. Restaurar contenido conserva el vencimiento original. El detalle deja de devolver evidencia en cuanto vence y la tarea de mantenimiento borra las copias del almacenamiento operativo, en lotes, al inicio del backend y cada hora. Los reportes nuevos de la misma versión vencida conservan sus metadatos y no reintroducen evidencia. Los casos pendientes conservan evidencia durante la revisión. Las decisiones y metadatos siguen disponibles después del vencimiento. Las copias de seguridad quedan sujetas a su propia política de retención.

En Angular, una cuenta Moderator o Admin entra a **Moderación** desde **Mi perfil**. Puede filtrar la cola, abrir un caso, reclamarlo y confirmar una decisión con un motivo. Si recibe un conflicto, la página vuelve a consultar la versión actual del caso. Una cuenta Admin accede al historial desde **Ver auditoría** en la cola.

## Sanciones de cuenta

- `GET /api/users/me/sanctions` devuelve la suspensión vigente y el historial paginado de la cuenta autenticada. Devuelve el motivo visible y las fechas, con UTC en el contrato.
- `GET /api/admin/moderation/sanctions` lista sanciones, con filtro por nombre de usuario y paginación.
- `POST /api/admin/moderation/sanctions` aplica `warning` o `suspension` con `username`, `kind` y `reason`. La suspensión requiere `hours` entre 1 y 720. El motivo de emisión se muestra a la cuenta. La administración no puede sancionar su propia cuenta ni otra cuenta Admin.
- `POST /api/admin/moderation/sanctions/{id}/review` registra `reason`, responsable y fecha. Una revisión detiene una suspensión vigente y se registra una sola vez. El motivo interno de revisión se guarda para administración.

Una advertencia desde un caso crea una entrada en el historial con un aviso general. El motivo interno de la decisión sigue en la auditoría. Una suspensión vigente devuelve `403 account_suspended` al usar un JWT válido para operaciones protegidas y al iniciar sesión con credenciales correctas. El estado propio y el cierre de sesión siguen disponibles mientras el JWT esté vigente. La suspensión tiene su propio reloj y conserva el rol y las reglas de bloqueo por intentos fallidos.

Al suspender, los refresh tokens activos se revocan en la misma transacción. El servidor cierra de inmediato las conexiones de chat y notificaciones de esa cuenta en la instancia que aplicó la suspensión. Otras instancias vuelven a consultar cada cinco segundos, y cada invocación del hub comprueba la suspensión. Los mensajes del chat y la emisión o rotación de tokens toman el mismo bloqueo de cuenta para ordenar sus escrituras con la suspensión. Al vencer o revisar, un access token anterior sirve solo si todavía es válido. Para renovar la sesión hace falta volver a iniciar sesión.

## Prueba manual de la épica

En una terminal desde la raíz del repositorio, con MySQL local iniciado y la configuración habitual de desarrollo:

```powershell
dotnet run --project backend/src/Playtrough.Api --launch-profile http
```

En otra terminal:

```powershell
cd frontend
npm start
```

1. Usá cuentas de prueba separadas para autor, denunciante, Moderator y Admin. Abrí Angular en `http://localhost:4200`. Con el denunciante reportá una reseña o comentario visible del autor y elegí un motivo. Repetí el envío y verificá el mismo recibo en Red. Un segundo denunciante genera otro reporte debajo del mismo caso.
2. Desde **Mi perfil → Moderación**, filtrá la cola, abrí el caso y reclamalo. En dos pestañas de la cuenta asignada, intentá resolverlo con el mismo token. Guardá la primera decisión y verificá que la otra pestaña avise del conflicto y recargue el estado.
3. Elegí **Ocultar** y comprobá que desaparezca el contenido de su lista y que se actualice el contador correspondiente. Usá **Restaurar** para comprobar que reaparece. Para casos separados, probá **Advertir** y **Descartar** y revisá la campana del autor o denunciantes. Un rechazo por versión modificada permite resolver con una advertencia o descarte.
4. Con Admin, entrá en **Ver auditoría** y filtrá por el número de caso. Comprobá actor, motivo, versión y cambios de estado. Una cuenta Moderator recibe `403` si consulta directamente `GET /api/admin/moderation/decisions`. Borrar el contenido desde la cuenta autora permite comprobar que el registro del caso sigue disponible.
5. Con la cuenta autora en dos pestañas, abrí un chat de grupo y dejá la campana conectada. Desde **Moderación → Sanciones**, aplicá una suspensión temporal a esa cuenta. Confirmá el cierre de conexiones y el bloqueo de una consulta protegida. **Estado de mi cuenta** muestra motivo y vencimiento. Probá iniciar sesión con las credenciales correctas para ver la misma información.
6. Como Admin, elegí **Revisar y levantar**, escribí el motivo y confirmá. Comprobá el estado revisado y el acceso recuperado al iniciar una sesión nueva. El historial propio conserva la suspensión y su motivo visible.

Para inspeccionar los contratos del backend en desarrollo, usá `http://localhost:5000/swagger` con el token de la cuenta que corresponde a cada operación.
