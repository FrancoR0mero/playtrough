# Recomendaciones de juegos por IA

## Integración con Gemini

El backend usa `IRecommendationProvider` para solicitar una salida JSON. El proveedor de Gemini envía las instrucciones del sistema y el contexto JSON en campos distintos. La respuesta contiene hasta tres juegos, cada uno con un ID local y un motivo de hasta 240 caracteres. Una lista vacía es válida. El adaptador valida la estructura, los límites y los IDs duplicados. La comprobación de elegibilidad contra el catálogo corresponde al servicio de generación. [Referencia de generateContent](https://aistudio.google.com/api-reference/generate-content) · [Salida estructurada](https://aistudio.google.com/docs/structured-output).

### Configuración del backend

| Ajuste | Predeterminado | Uso |
|---|---|---|
| `Recommendations__Enabled` | `false` | Habilita el proveedor. |
| `Recommendations__ApiKey` | Vacío | Se acepta desde variables de entorno o User Secrets con el nombre `Recommendations:ApiKey`. |
| `Recommendations__Model` | `gemini-3.1-flash-lite` | Modelo Gemini de texto compatible con salida estructurada. |
| `Recommendations__AdditionalInstructions` | Vacío | Instrucciones adicionales del servidor de hasta 1.000 caracteres. |
| `Recommendations__TimeoutSeconds` | `15` | Plazo de la solicitud y de la lectura de la respuesta. |
| `Recommendations__MaxContextBytes` | `16384` | Tamaño máximo en UTF-8 del contexto. |
| `Recommendations__MaxOutputTokens` | `1024` | Presupuesto de salida por solicitud. |
| `Recommendations__RequestsPerMinute` | `10` | Máximo de llamadas por minuto por proceso de backend. |

El proveedor pasa la clave a Google en el encabezado `x-goog-api-key`. El límite por proceso protege el acceso al proveedor. La cuota diaria de cada usuario se aplicará desde el servicio de generación. [Modelo por defecto](https://aistudio.google.com/docs/models/gemini-3.1-flash-lite) · [Claves de Gemini](https://aistudio.google.com/docs/api-key).

### Verificación de la fase 1

Desde la raíz del proyecto, ejecutá la prueba del cliente:

```powershell
dotnet test backend/tests/Playtrough.Tests --filter FullyQualifiedName~GeminiRecommendationProviderTests
```

La prueba usa un transporte HTTP simulado. Cubre el contrato REST, respuestas incompletas, tamaños máximos, tiempo de espera, cancelación, errores del proveedor y presupuesto local. La verificación desde la app queda vinculada a las fases que agregan la API y el panel.

## Contexto del jugador y candidatos

`RecommendationContextBuilder` construye el contexto con lecturas locales de una sola cuenta. Usa los juegos terminados, las puntuaciones visibles desde 4 de 5 y los géneros del backlog cuando faltan otras señales de género. Las reseñas solo aportan la puntuación y los datos de su juego. El contexto excluye el texto de las reseñas, los datos de la cuenta y las reseñas ocultas por moderación.

El contexto admite hasta 12 candidatos. El selector reserva espacio para los dos orígenes cuando ambos tienen opciones. Considera hasta 30 títulos recientes del backlog y una muestra de 300 títulos del catálogo local ordenada por cantidad de puntuaciones. Con señales de género, los títulos externos deben coincidir con al menos un género de interés. Se excluyen del grupo externo los juegos de la biblioteca y los que tienen una reseña visible de la cuenta. Los registros provisionales y los metadatos vencidos se omiten hasta que el catálogo los complete o actualice por su flujo habitual.

Si faltan señales de género, el contexto indica `limitedContext` y admite sugerencias generales del catálogo. Los géneros faltantes se representan como listas vacías. La versión del formato y el hash SHA-256 del JSON final permiten comparar contextos en las siguientes fases. El constructor aplica el límite de bytes del proveedor a ese mismo JSON.

### Verificación de la fase 2

```powershell
dotnet test backend/tests/Playtrough.Tests --filter FullyQualifiedName~RecommendationContextTests
```

Los tests cubren la selección de ambos orígenes, el aislamiento entre cuentas, la moderación, los cambios relevantes para el hash, la biblioteca vacía y el límite de contexto. El caso de MySQL usa un esquema local descartable con prefijo `playtrought_recommendation_test_`, configurado por `PLAYTROUGHT_RECOMMENDATION_TEST_MYSQL`.
