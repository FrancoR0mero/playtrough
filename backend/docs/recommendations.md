# Recomendaciones de juegos por IA

## Integración con Gemini

El backend usa `IRecommendationProvider` para solicitar una salida JSON. El proveedor de Gemini envía las instrucciones del sistema y el contexto JSON en campos distintos. La respuesta contiene cinco juegos si hay suficientes candidatos. Con menos candidatos, devuelve todos los disponibles. Cada juego incluye un ID local y un motivo de hasta 240 caracteres. El adaptador valida la estructura, la cantidad y los IDs duplicados. El servicio de generación comprueba que los IDs pertenezcan a los candidatos enviados. [Referencia de generateContent](https://aistudio.google.com/api-reference/generate-content) · [Salida estructurada](https://aistudio.google.com/docs/structured-output).

### Configuración del backend

| Ajuste | Predeterminado | Uso |
|---|---|---|
| `Recommendations__Enabled` | `false` | Habilita el proveedor. |
| `Recommendations__ApiKey` | Vacío | Se acepta desde variables de entorno o User Secrets con el nombre `Recommendations:ApiKey`. |
| `Recommendations__Model` | `gemini-3.1-flash-lite` | Modelo Gemini de texto compatible con salida estructurada. |
| `Recommendations__AdditionalInstructions` | Vacío | Instrucciones adicionales del servidor de hasta 1.000 caracteres. |
| `Recommendations__TimeoutSeconds` | `30` | Plazo de la solicitud y de la lectura de la respuesta. |
| `Recommendations__MaxContextBytes` | `16384` | Tamaño máximo en UTF-8 del contexto. |
| `Recommendations__MaxOutputTokens` | `1024` | Presupuesto de salida por solicitud. |
| `Recommendations__RequestsPerMinute` | `10` | Máximo de llamadas por minuto por proceso de backend. |
| `Recommendations__MaxFailedAttemptsPerDay` | `5` | Límite de intentos fallidos por cuenta y día de Buenos Aires. |

El proveedor pasa la clave a Google en el encabezado `x-goog-api-key`. El límite por proceso protege el acceso al proveedor. La cuota diaria del usuario se aplica desde la API. [Modelo por defecto](https://aistudio.google.com/docs/models/gemini-3.1-flash-lite) · [Claves de Gemini](https://aistudio.google.com/docs/api-key).

### Verificación de la fase 1

Desde la raíz del proyecto, ejecutá la prueba del cliente:

```powershell
dotnet test backend/tests/Playtrough.Tests --filter FullyQualifiedName~GeminiRecommendationProviderTests
```

La prueba usa un transporte HTTP simulado. Cubre el contrato REST, respuestas incompletas, tamaños máximos, tiempo de espera, cancelación, errores del proveedor y presupuesto local. Para verificar la app completa, seguí la prueba de punta a punta al final de esta guía.

## Contexto del jugador y candidatos

`RecommendationContextBuilder` construye el contexto con lecturas locales de una sola cuenta. Usa los juegos terminados, las puntuaciones visibles desde 4 de 5 y los géneros del backlog cuando faltan otras señales de género. Las reseñas solo aportan la puntuación y los datos de su juego. El contexto excluye el texto de las reseñas, los datos de la cuenta y las reseñas ocultas por moderación.

El contexto también usa hasta 60 valoraciones de las selecciones más recientes de la cuenta y toma el último voto explícito por juego dentro de esa muestra. **Me sirvió** aumenta el peso de los géneros de ese juego. **No me sirvió** relega únicamente el título votado y lo deja como alternativa si faltan otros candidatos para completar una selección. Gemini recibe los géneros preferidos y señales de afinidad de los candidatos. El historial de votos queda en Playtrough.

El contexto admite hasta 12 candidatos. El selector reserva espacio para los dos orígenes cuando ambos tienen opciones. Considera hasta 30 títulos recientes del backlog y una muestra de 300 títulos del catálogo local ordenada por cantidad de puntuaciones. Con señales de género, los títulos externos deben coincidir con al menos un género de interés. Se excluyen del grupo externo los juegos de la biblioteca y los que tienen una reseña visible de la cuenta. Los registros provisionales y los metadatos vencidos se omiten hasta que el catálogo los complete o actualice por su flujo habitual.

Si faltan señales de género, el contexto indica `limitedContext` y admite sugerencias generales del catálogo. Los géneros faltantes se representan como listas vacías. La versión del formato y el hash SHA-256 del JSON final permiten comparar contextos en las siguientes fases. El constructor aplica el límite de bytes del proveedor a ese mismo JSON.

### Verificación de la fase 2

```powershell
dotnet test backend/tests/Playtrough.Tests --filter FullyQualifiedName~RecommendationContextTests
```

Los tests cubren la selección de ambos orígenes, el aislamiento entre cuentas, la moderación, los cambios relevantes para el hash, la biblioteca vacía y el límite de contexto. El caso de MySQL usa un esquema local descartable con prefijo `playtrought_recommendation_test_`, configurado por `PLAYTROUGHT_RECOMMENDATION_TEST_MYSQL`.

## Generación, validación y persistencia

`RecommendationGenerationService` prepara el contexto de la cuenta y llama a Gemini fuera de una transacción. Exige que cada ID sea distinto y pertenezca a los candidatos originales. Los motivos son texto de hasta 240 caracteres y se rechazan respuestas con HTML o enlaces. Se descarta la respuesta si cambia el contexto mientras Gemini responde. Una respuesta vacía, inválida o fallida deja la generación sin guardar.

Cada generación nueva excluye los juegos de las tres selecciones más recientes de la cuenta. Un título vuelve a ser elegible después de que se guarden otras tres selecciones. El filtro se aplica antes de elegir candidatos del backlog y del catálogo, de modo que puedan entrar títulos que no estaban en la primera lista. Si quedan menos de cinco, se recomiendan los disponibles. Si no queda ninguno, el panel conserva la última selección y avisa que no hay otros juegos aptos. En ese caso se omite la llamada a Gemini y el cupo se conserva.

La migración agrega `RecommendationGenerations` y `RecommendationItems`. La generación guarda titular, identificador de operación, versión y hash de contexto, proveedor, modelo, huella de las instrucciones y vigencia de 24 horas. Los ítems guardan ID local, orden y motivo. La cabecera y los ítems se guardan en una transacción. El contexto completo y la respuesta original de Gemini quedan fuera de estas tablas.

La clave de operación es única por cuenta. Repetir una operación guardada devuelve su generación. Las solicitudes de la API toman una reserva antes de contactar al proveedor.

La lectura del resultado reciente usa siempre el titular de la consulta. Toma el nombre y la portada del catálogo local y construye la URL de detalle a partir del ID. Marca el resultado como desactualizado cuando vence o cambian el contexto, el modelo o las instrucciones. Si un título deja de ser elegible, se omite del resultado devuelto.

### Verificación de la fase 3

```powershell
dotnet test backend/tests/Playtrough.Tests --filter FullyQualifiedName~RecommendationGenerationTests
```

Las pruebas simulan el proveedor y cubren aislamiento, persistencia, reintentos, IDs inválidos, motivos con HTML o enlaces, cambio de biblioteca durante la generación y vencimiento. La prueba concurrente usa un esquema MySQL local descartable con prefijo `playtrought_recommendation_generation_test_`, configurado por `PLAYTROUGHT_RECOMMENDATION_GENERATION_TEST_MYSQL`.

## Cuota, caché y API

La cuenta se resuelve desde el JWT. Las respuestas usan `Cache-Control: no-store`. Con la integración habilitada, Free dispone de **5 generaciones diarias** y Premium permite **generaciones sin límite diario**. El cupo de Free se repone por completo a la medianoche de Buenos Aires. La generación se carga al día en que se reservó. Si la cuenta pasa de Premium a Free durante el día, el cupo de Free tiene en cuenta las generaciones exitosas que ya hizo.

| Método y ruta | Respuesta |
|---|---|
| `GET /api/recommendations/me` | Disponibilidad y última selección guardada. Incluye `isStale` cuando esa selección dejó de ser compatible o vigente. |
| `GET /api/recommendations/me/quota` | Plan, límite, consumo, cupo restante, hora de reinicio expresada en UTC y si hay una generación en curso. En Premium habilitado, `limit` y `remaining` son `null`. |
| `POST /api/recommendations/me/generations` | Acepta `operationId` (UUID) y `refresh` opcional. Devuelve `source: cache` o `source: generated` junto al resultado. |
| `PUT /api/recommendations/me/generations/{generationId}/items/{gameId}/feedback` | Guarda `isHelpful: true` o `false` para el juego en esa selección. El valor `null` retira la valoración. Devuelve `204` al guardar y `404` si el juego no pertenece a una selección de esa cuenta. |

El POST reutiliza el último resultado guardado si es compatible y vigente, salvo que se pida `refresh: true` con un nuevo UUID. Al reintentar una operación guardada, el mismo UUID recupera su resultado. La compatibilidad requiere la misma cuenta, versión y hash de contexto, modelo e instrucciones. Consultar o reutilizar un resultado no gasta cupo ni llama al proveedor.

MySQL conserva una fila de cuota por cuenta. La reserva permite una sola llamada en curso entre sesiones e instancias. Al vencer la reserva, se recupera el cupo y el intento abandonado se cuenta dentro del límite de fallos del día. El éxito guarda resultado y consumo en la misma transacción, con una nueva lectura del plan vigente. Los errores liberan el cupo. El límite de fallos es independiente de las generaciones exitosas.

La API devuelve `409` para generación en curso, contexto cambiado o reserva vencida, `422` si faltan candidatos o sugerencias, y `429` por cuota o intentos agotados. El campo `code` distingue cada caso. Para probar la API con una clave de Gemini en el backend, habilitá `Recommendations__Enabled`, iniciá sesión y consultá la cuota. Hacé un POST con un UUID nuevo y repetilo con el mismo UUID. La segunda respuesta debe venir de caché y conservar el consumo. Luego cambiá el backlog y consultá el resultado reciente para ver `isStale`.

El código `provider_timeout` (`504`) indica que se agotó el plazo de la solicitud a Gemini o que Gemini devolvió `408`. El backend registra ambos casos por separado. El intento libera la reserva del cupo de generaciones exitosas y cuenta para el límite de intentos fallidos.

## Panel de recomendaciones

El botón de estrella junto a la campana abre **Recomendaciones de juegos** sobre la página actual. Al abrirlo, Angular consulta el resultado reciente y el cupo. La generación empieza al tocar **Generar recomendaciones** o **Regenerar recomendaciones**. El panel muestra la fecha, los motivos, el cupo y su reinicio en la hora local del navegador. Podés abrir la ficha de un juego desde su nombre y volver al panel. Al regresar desde la ficha se consultan de nuevo el resultado y la cuota.

Debajo del motivo de cada juego, el panel ofrece **Me sirvió** y **No me sirvió**. Podés cambiar la opción o tocar la seleccionada para retirar tu valoración. La respuesta de la API incluye la valoración guardada en cada juego de esa selección. Guardarla no consume cupo ni llama a Gemini. Cuando la valoración cambia el contexto, la selección guardada aparece como desactualizada al volver a consultarla y la próxima generación usa el contexto actualizado.

### Prueba de punta a punta

1. Configurá `Recommendations:ApiKey` en User Secrets o `Recommendations__ApiKey` como variable de entorno del backend. En PowerShell, iniciá el backend con la integración activada.

   ```powershell
   $env:Recommendations__Enabled = 'true'
   dotnet run --project backend/src/Playtrough.Api --launch-profile http
   ```

2. Iniciá Angular con `npm --prefix frontend start` e ingresá con una cuenta de prueba. Abrí el botón junto a la campana desde cualquier página autenticada. Comprobá que la página y la URL se mantengan.
3. Pedí una selección. Verificá que aparezcan hasta cinco juegos con motivos y que el cupo baje en una generación. Cerrá y reabrí el panel para recuperar el resultado. Abrí una ficha para comprobar que se puede volver al panel.
4. Usá **Regenerar recomendaciones** y verificá que los juegos de la selección anterior queden fuera. Agregá un juego al backlog o cambiá una señal relevante. Volvé a abrir el panel y verificá el estado desactualizado si la selección dejó de ser compatible.
5. Con la misma sesión, compará el panel con `GET /api/recommendations/me` y `GET /api/recommendations/me/quota`. La suite del backend simula Gemini. La prueba del panel simula las respuestas de Playtrough.
