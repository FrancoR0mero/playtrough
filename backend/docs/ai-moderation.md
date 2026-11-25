# Moderación asistida por IA

## Cliente de clasificación

El backend registra `ITextModerationProvider` con un cliente para `POST https://api.openai.com/v1/moderations`. El contrato envía únicamente `model` e `input`, con un solo texto por solicitud. Devuelve el modelo usado, el indicador global y, por categoría, el indicador y el puntaje validado entre 0 y 1. Los puntajes son señales del clasificador. La política de Playtrough decidirá qué acción corresponde. El cliente recibe su trabajo del procesador de reseñas y comentarios cuando la integración está habilitada.

La integración tendrá como entradas el texto de reseñas y comentarios. El contrato con el proveedor y las opciones se ejecutan en el backend. [Referencia de OpenAI](https://developers.openai.com/api/reference/resources/moderations/methods/create)

## Configuración del servidor

| Opción | Valor inicial | Uso |
| --- | --- | --- |
| `TextModeration:Enabled` | `false` | Habilita el proveedor en el despliegue. La política vigente también debe permitir el análisis. |
| `TextModeration:ApiKey` | Secreto del servidor | Se acepta desde `TextModeration__ApiKey` como variable de entorno o desde User Secrets en desarrollo. |
| `TextModeration:Model` | `omni-moderation-latest` | Modelo que se le pide al proveedor. |
| `TextModeration:MaxInputCharacters` | `2000` | Máximo de caracteres Unicode por texto. |
| `TextModeration:TimeoutSeconds` | `8` | Tiempo máximo para recibir y leer la respuesta. |
| `TextModeration:RequestsPerMinute` | `30` | Presupuesto compartido por los clientes de una misma instancia. |

El cliente usa el endpoint oficial fijo, deshabilita redirecciones y limita las respuestas exitosas a 32 KiB. La integración desactiva los logs HTTP del cliente. Los errores exponen una categoría y, para límites de cuota, un tiempo de espera si está disponible. Una respuesta incompleta, fuera de rango o ilegible queda como error. Los errores conservan la cancelación del llamador. El procesador decide cuándo reintentar.

## Verificación local con respuestas simuladas

Desde la raíz del repositorio:

```powershell
dotnet test backend/tests/Playtrough.Tests/Playtrough.Tests.csproj --filter FullyQualifiedName~OpenAiModerationProviderTests
```

Las pruebas simulan el transporte del proveedor y verifican la solicitud, el contrato de respuesta, el origen permitido del secreto, el presupuesto local, la cuota remota, el límite de tamaño y el tiempo máximo.

## Análisis al guardar y tolerancia a fallas

Con la integración habilitada, crear o editar una reseña con texto o un comentario agrega un análisis en la misma transacción. Las reseñas sin texto y los guardados idénticos quedan fuera del análisis. Las revisiones nuevas se identifican con un GUID y conservan la huella compatible con los reportes humanos. La activación empieza con publicaciones y ediciones nuevas.

La publicación responde al terminar el guardado. El proceso de análisis consulta luego el texto vigente y llama al proveedor en segundo plano. Mientras el análisis está pendiente el contenido puede verse. Si se modifica, elimina u oculta durante el análisis, el trabajo pasa a `superseded`. Cada trabajo conserva el modelo solicitado y almacena las señales y el modelo efectivo al completarse. El trabajo guarda huellas y metadatos. El texto permanece en su recurso de origen. Al completar el análisis se aplica la política asociada a esa versión.

| Estado | Significado |
| --- | --- |
| `pending` | Guardado y pendiente de procesamiento. |
| `processing` | Reclamado por un proceso de trabajo durante un minuto. Al vencer, el trabajo queda disponible para otro intento y la respuesta de la reserva anterior se descarta. |
| `retryScheduled` | Fallo temporal con próximo intento programado. |
| `failed` | Fallo permanente o cinco intentos consumidos. |
| `completed` | Señales guardadas para la versión analizada. |
| `superseded` | Versión sustituida o contenido fuera de alcance. |

Cuota, fallas temporales y tiempos de espera se reintentan con demoras crecientes desde cinco segundos. Si el proveedor pide más tiempo, se respeta hasta un día. Errores de credenciales, formato o entrada agotan el trabajo de forma inmediata. Se conservan el último fallo, los intentos del ciclo y los intentos acumulados. Un intento se cuenta cuando un proceso reclama el trabajo. Los fallos quedan separados de los resultados completados.

En **Cola de moderación → Análisis de IA**, Admin puede filtrar por estado, consultar el último fallo y ver la fecha del próximo intento. También puede reencolar un análisis fallido de la revisión vigente. El reencolado inicia un ciclo nuevo de intentos y conserva el acumulado, la política original, la cuenta de Admin y la fecha del último reencolado.

`GET /api/admin/moderation/analyses` admite `status`, `page` y `pageSize`. Devuelve metadatos del trabajo, incluidos `policyVersion`, `recommendation` y `leaseUntil`, sin texto ni señales sin procesar. `POST /api/admin/moderation/analyses/{id}/requeue` devuelve `204`, `404` si el trabajo no existe, o `409` si cambió el estado o la versión del contenido. Ambas rutas requieren Admin.

Para probar el flujo con el proveedor simulado:

```powershell
dotnet test backend/tests/Playtrough.Tests/Playtrough.Tests.csproj --filter FullyQualifiedName~TextModerationPipelineTests
```

## Política y cola de casos

La política inicial v1 envía a revisión los resultados marcados y permite los demás. La ocultación automática empieza desactivada. Las políticas admiten umbrales inclusivos por categoría para enviar a revisión u ocultar. Una política debe habilitar expresamente la ocultación. Si varias señales coinciden, se usa la recomendación más restrictiva. Los valores de las pruebas simulan los límites y sus empates.

Cada análisis conserva la política vigente al momento de encolarlo. La restricción única usa tipo de contenido, ID, revisión y política. Una revisión que cambió o desapareció durante el análisis se descarta. El procesador comprueba de nuevo la versión bajo bloqueo antes de cambiar visibilidad. Un caso reclamado o resuelto conserva la decisión humana. El guardado del análisis, el cambio de visibilidad, la decisión automática, los contadores y el aviso comparten una transacción.

La cola admite `source=human|ai` para filtrar por el origen del caso. El primer origen se conserva. Un reporte humano y un análisis de la misma versión usan el mismo caso y conservan registros separados de sus señales y denuncias. La evidencia cifrada se reutiliza entre ambos orígenes y tiene el vencimiento del caso. En Angular, el detalle muestra el estado del análisis, el modelo, la política y los puntajes. Un caso ocultado automáticamente queda abierto para que la persona moderadora lo reclame y elija **Mantener oculto** o **Restaurar**.

Antes de habilitar ocultación automática, la calibración debe incluir ejemplos evaluados del dominio gamer en español. Conviene cubrir descripciones de combates de un juego, citas e ironía, insultos dirigidos y contexto neutral. Registrar las muestras revisadas por categoría, el tamaño del conjunto y las discrepancias humanas para decidir umbrales por modelo. Las pruebas de esta fase usan respuestas simuladas y el comportamiento productivo inicial envía las señales marcadas a revisión humana.

## Avisos y apelaciones

- El aviso esencial de ocultamiento, manual o automático, abre **Moderación de mi contenido**. El historial también está disponible desde **Estado de mi cuenta**.
- `GET /api/users/me/moderation?page=1&pageSize=20` lista los ocultamientos del titular con un motivo general, origen, estado y resultado de su solicitud. El historial funciona también durante una suspensión. Sus respuestas excluyen evidencia, identidad de quienes reportaron, señales del clasificador y notas internas.
- `POST /api/users/me/moderation/{decisionId}/appeal` recibe un motivo de hasta 500 caracteres y devuelve `201`. El índice único y el bloqueo del caso permiten una sola solicitud por decisión de ocultamiento. Una decisión inexistente o de otra cuenta devuelve `404`. Un ocultamiento ya restaurado o apelado devuelve `409`.
- La cola incluye los casos con apelaciones pendientes aunque estén cerrados. `GET /api/moderation/cases?appealsOnly=true` filtra ese trabajo. Si el caso ya está en revisión, su moderador asignado conserva el control.
- `POST /api/moderation/cases/{id}/appeal/review` requiere rol Moderator o superior, el token vigente, `accept` y un motivo interno. Aceptar usa la restauración existente y solo procede si la versión original sigue vigente. Rechazar cierra la solicitud y conserva la visibilidad. Una restauración efectuada por el flujo ordinario también acepta cualquier apelación pendiente de ese caso.
- La resolución, una eventual restauración con sus contadores y el aviso esencial al autor se guardan en una sola transacción. El registro de la apelación conserva responsable, motivo y fecha de resolución. El centro muestra un aviso genérico con enlace al historial personal.

### Prueba manual

1. Como autor, publicá una reseña. Desde otra cuenta reportala, y desde una cuenta Moderadora reclamá el caso y ocultala.
2. Volvé al autor y abrí **Moderación de mi contenido** desde la campana o **Estado de mi cuenta**. Comprobá el motivo general, enviá una solicitud y verificá que aparece **Solicitud en revisión**.
3. En la cola de moderación, aplicá el filtro **Solicitudes de revisión**, abrí el caso y elegí **Aceptar y restaurar**. Comprobá que la reseña vuelve al listado y que su calificación vuelve a sumar en el juego.
4. Volvé al autor y comprobá el aviso de resolución y **Solicitud aceptada** en el historial. Repetí con otro ocultamiento y elegí **Rechazar solicitud** para verificar que la visibilidad se conserva.

## Configuración administrativa de umbrales

- En **Cola de moderación → Política de IA**, Admin puede pausar o reanudar el análisis, enviar a revisión los resultados marcados y configurar umbrales de revisión y ocultamiento por categoría. Los valores van de 0 a 1, inclusive. El umbral de ocultamiento debe ser igual o mayor al de revisión. Al desactivar la ocultación, su umbral deriva a revisión.
- `GET /api/admin/moderation/policy` devuelve `deploymentEnabled` y la política vigente. `PUT` recibe `expectedVersionId`, `analysisEnabled`, `flaggedForReview`, `automaticHideEnabled` y `thresholds`. Cada regla contiene `category`, `reviewAt` y `hideAt`. Se admite un máximo de 32 reglas con categorías únicas, usando el identificador exacto que devuelve el clasificador. El guardado rechaza versiones desactualizadas con `409` y rangos o combinaciones inválidas con `400`.
- `GET /api/admin/moderation/policy/history?page=1&pageSize=20` devuelve las versiones anteriores junto con autor, fecha y parámetros. Si se publican dos cambios sobre la misma versión, solo uno gana. Las versiones anteriores a esta migración conservan autor y fecha vacíos porque esos datos no se registraban.
- Pausar impide encolar nuevas revisiones y detiene el despacho de pendientes, incluidos los reintentos. Una publicación en curso puede conservar la política que ya leyó y un trabajo que el procesador ya tomó puede terminar. Al reanudar, los pendientes retoman su versión de política original. Las publicaciones y ediciones hechas durante la pausa se guardan normalmente y quedan fuera del análisis retroactivo.
- El interruptor de despliegue `TextModeration:Enabled` y la clave del servidor siguen controlando la disponibilidad del proveedor. Admin puede preparar una versión mientras el proveedor está deshabilitado. La pantalla indica en ese caso que el análisis aún requiere habilitación en el servidor.

### Prueba manual de la política

1. Ingresá como Admin y abrí **Política de IA** desde la cola. Publicá un cambio y comprobá el número de versión, la fecha y la cuenta.
2. Abrí la pantalla en dos pestañas con la misma versión. Guardá en la primera y comprobá que la segunda pide cargar la versión vigente al intentar guardar. Con cuenta Moderator, la ruta queda restringida.
3. Con el proveedor habilitado en tu entorno de prueba, pausá el análisis y publicá una reseña o comentario. Comprobá que se guarda normalmente. Reanudá el análisis y comprobá que una edición nueva encola un trabajo. Consultá los pendientes mediante `GET /api/admin/moderation/analyses`.

## Prueba local de punta a punta

Desde la raíz, con MySQL de desarrollo disponible:

```powershell
dotnet ef database update --project backend/src/Playtrough.Api -- --environment Development
dotnet run --project backend/src/Playtrough.Api --launch-profile http
```

En otra terminal:

```powershell
npm --prefix frontend start
```

1. Abrí la app con cuentas Autor, Moderator y Admin en sesiones distintas. Con el proveedor habilitado y su credencial configurada en el servidor, verificá que la política vigente permita el análisis. Publicá una reseña o comentario desde Autor y buscá su análisis desde **Análisis de IA** con Admin.
2. Comprobá el estado y la recomendación. Si el resultado abre una revisión, abrí su caso como Moderator. Si un caso termina oculto, completá el [flujo manual de apelación](#prueba-manual) para verificar el aviso, el estado y la restauración.
3. Si hay un trabajo fallido del contenido vigente, filtrá por **Fallido** y elegí **Reencolar análisis**. Verificá que sale de ese filtro, vuelve a la cola y conserva el total de intentos.
4. Para reproducir cuota, timeout, vencimiento de reserva y recuperación en forma determinista, ejecutá las pruebas de `OpenAiModerationProviderTests` y `TextModerationPipelineTests`. La suite de MySQL verifica recuperar un trabajo abandonado, aplicar una sola ocultación y restaurar el comentario al aceptar la apelación.
