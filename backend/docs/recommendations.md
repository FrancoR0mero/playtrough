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
