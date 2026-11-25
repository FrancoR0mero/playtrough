# Suscripción premium

## Catálogo de planes

`GET /api/plans` es público. Devuelve los planes vigentes con código, versión, precio decimal, moneda, período y beneficios. Free tiene precio cero y período nulo. Premium v2 cuesta **8.500 ARS por mes**. La versión inicial de Premium conserva su precio nulo en el historial. La migración publica v2 en instalaciones con el catálogo inicial y respeta cualquier versión posterior que ya se haya configurado.

La versión inicial reserva 3 recomendaciones diarias para Free y 15 para Premium. Son valores iniciales configurables por versión. El catálogo expone estas cuotas con `isAvailable: false` hasta integrar la función. Las pantallas deberán mostrar como disponibles los beneficios que indique el servidor.

`SubscriptionPlans` identifica cada versión por código y número. Sus beneficios pertenecen a esa versión mediante `PlanBenefits`. Para cambiar precio o cuota, se inserta la próxima versión junto con sus beneficios en una sola transacción de MySQL. La versión anterior conserva sus condiciones. Como máximo se publica una versión vigente por código. Si la versión más reciente está desactivada, ese plan desaparece del catálogo hasta publicar una versión activa posterior.

El catálogo no tiene relación con los roles de Identity. El estado de la suscripción informa el plan efectivo desde el servidor.

## Planes y suscripción en la cuenta

`/plans` es pública. Muestra el precio vigente y solo los beneficios disponibles. Desde **Mi perfil → Mi suscripción** se accede a `/subscription`, que requiere sesión.

`GET /api/subscriptions/me` determina el titular desde el JWT y devuelve `status`, `effectivePlan`, `plan`, `nextRenewalAt` y `accessEndsAt`. `plan` conserva la versión asociada a la suscripción, aunque se publique un precio distinto en el catálogo. Una cuenta sin suscripción recibe `none`, plan efectivo `free` y fechas nulas.

La lectura distingue `pending`, `active`, `pastDue`, `canceled` y `expired`. El acceso termina al alcanzar el plazo registrado. La gracia se aplica a cuentas con un período pagado previo. Una renovación cancelada conserva ese período y deja de mostrar próxima renovación. En Angular, las fechas se muestran en la hora local del navegador.

## Alta de prueba con Mercado Pago

`POST /api/subscriptions` requiere sesión, un correo confirmado y un cuerpo con `planVersion` e `idempotencyKey` (UUID). Por ejemplo, para Premium v2 se envía `{"planVersion":2,"idempotencyKey":"19b1d741-d7d3-4258-bf72-041337afd1ee"}`. El servidor lee el precio, la moneda y la periodicidad del catálogo. Responde `200` con el enlace del checkout alojado o `202` cuando la solicitud sigue pendiente. Un plan desactualizado devuelve `409`, el rechazo explícito del alta devuelve `422` y el checkout deshabilitado devuelve `503`.

Se guarda una intención por clave y cuenta y se reserva un solo checkout en curso por cuenta, incluso entre pestañas. El alta se confirma localmente antes de llamar a `POST /preapproval` con estado `pending`. Se conserva la referencia externa propia y la versión exacta del plan. Si el resultado se pierde, un nuevo intento consulta `/preapproval/search` por el correo original y verifica la referencia, moneda, importe y período. Una búsqueda vacía deja el alta pendiente y permite volver a consultar. El reintento conserva la referencia original y evita enviar otro alta mientras el resultado sea incierto. [Alta pendiente](https://www.mercadopago.com.ar/developers/es/docs/subscriptions/integration-configuration/subscription-no-associated-plan/pending-payments) y [búsqueda de suscripciones](https://www.mercadopago.com.ar/developers/es/reference/online-payments/subscriptions/search-preapproval/get).

El retorno va a `/subscription`. La página consulta el estado de la cuenta al backend. Esta fase deja el plan efectivo en Free hasta incorporar la confirmación de pagos en la fase 4. Los tests usan un proveedor y un transporte simulados.

### Configuración y prueba del checkout

El checkout empieza deshabilitado. En Development se puede habilitar `SubscriptionCheckout__Enabled=true`, configurar `SubscriptionCheckout__ReturnUrl=http://localhost:4200/subscription` y cargar un token de prueba con prefijo `TEST-` mediante `SubscriptionCheckout__AccessToken` o User Secrets. La integración envía `X-scope: stage` y solo admite el modo de prueba en esta fase. Usá una cuenta Playtrough con el correo confirmado de un comprador de prueba. [Cuentas de prueba](https://www.mercadopago.com.ar/developers/es/docs/subscriptions/additional-content/your-integrations/test/accounts).

1. Abrí `/plans` con sesión. Elegí **Contratar en modo de prueba** y luego **Ir a Mercado Pago**.
2. Volvé a `/subscription` y verificá **Pendiente de confirmación** con plan efectivo **Free**.
3. Si se pierde la respuesta del alta, usá **Recuperar checkout** en la cuenta para buscar la intención existente. Las pruebas automatizadas cubren el caso en que el proveedor ya creó el alta y una primera búsqueda todavía no la devuelve.

## Verificación local

Con MySQL de desarrollo disponible, ejecutá desde la raíz:

```powershell
dotnet ef database update --project backend/src/Playtrough.Api -- --environment Development
dotnet run --project backend/src/Playtrough.Api --launch-profile http
```

En otra terminal, consultá el endpoint público:

```powershell
Invoke-RestMethod 'http://localhost:5000/api/plans' | ConvertTo-Json -Depth 5
```

Para revisar las pantallas, iniciá Angular con `npm --prefix frontend start`. Abrí `/plans` sin sesión y verificá los **8.500 ARS por mes**. Entrá a **Mi suscripción** con una cuenta de prueba y comprobá que figure **Free · Sin suscripción**. Las pruebas de API y Angular usan suscripciones simuladas para verificar los demás estados y sus fechas.

Para verificar otro cambio de precio en una base de prueba donde Premium v2 es la versión vigente, publicá una tercera versión con un precio de ejemplo:

```sql
START TRANSACTION;
INSERT INTO SubscriptionPlans (`Code`, `Version`, `Price`, `Currency`, `Interval`, `IsActive`)
VALUES ('Premium', 3, 9000.00, 'ARS', 'Month', TRUE);
INSERT INTO PlanBenefits (`PlanId`, `Key`, `Value`)
SELECT `Id`, 'recommendationsPerDay', 15 FROM SubscriptionPlans WHERE `Code` = 'Premium' AND `Version` = 3;
COMMIT;
```

Hacé rollback ante cualquier error en la transacción. El importe del ejemplo es un dato de prueba. Después del cambio de prueba, la consulta pública muestra Premium v3 y Free v1.
