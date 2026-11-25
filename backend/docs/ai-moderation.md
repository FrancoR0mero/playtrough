# Moderación asistida por IA

## Cliente de clasificación

El backend registra `ITextModerationProvider` con un cliente para `POST https://api.openai.com/v1/moderations`. El contrato envía únicamente `model` e `input`, con un solo texto por solicitud. Devuelve el modelo usado, el indicador global y, por categoría, el indicador y el puntaje validado entre 0 y 1. Los puntajes son señales del clasificador. La política de Playtrough decidirá qué acción corresponde. La fase inicial deja listo el cliente, sin conectarlo al guardado de reseñas o comentarios.

La integración tendrá como entradas el texto de reseñas y comentarios. El contrato con el proveedor y las opciones se ejecutan en el backend. [Referencia de OpenAI](https://developers.openai.com/api/reference/resources/moderations/methods/create)

## Configuración del servidor

| Opción | Valor inicial | Uso |
| --- | --- | --- |
| `TextModeration:Enabled` | `false` | Habilita el cliente. |
| `TextModeration:ApiKey` | Secreto del servidor | Se acepta desde `TextModeration__ApiKey` como variable de entorno o desde User Secrets en desarrollo. |
| `TextModeration:Model` | `omni-moderation-latest` | Modelo que se le pide al proveedor. |
| `TextModeration:MaxInputCharacters` | `2000` | Máximo de caracteres Unicode por texto. |
| `TextModeration:TimeoutSeconds` | `8` | Tiempo máximo para recibir y leer la respuesta. |
| `TextModeration:RequestsPerMinute` | `30` | Presupuesto compartido por los clientes de una misma instancia. |

El cliente usa el endpoint oficial fijo, deshabilita redirecciones y limita las respuestas exitosas a 32 KiB. La integración desactiva los logs HTTP del cliente. Los errores exponen una categoría y, para límites de cuota, un tiempo de espera si está disponible. Una respuesta incompleta, fuera de rango o ilegible queda como error. Los errores conservan la cancelación del llamador y dejan las decisiones de reintento al futuro procesador.

## Verificación local con respuestas simuladas

Desde la raíz del repositorio:

```powershell
dotnet test backend/tests/Playtrough.Tests/Playtrough.Tests.csproj --filter FullyQualifiedName~OpenAiModerationProviderTests
```

Las pruebas simulan el transporte del proveedor y verifican la solicitud, el contrato de respuesta, el origen permitido del secreto, el presupuesto local, la cuota remota, el límite de tamaño y el tiempo máximo.
