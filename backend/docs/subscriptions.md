# Suscripción premium

## Catálogo de planes

`GET /api/plans` es público. Devuelve los planes vigentes con código, versión, precio decimal, moneda, período y beneficios. Free tiene precio cero y período nulo. Premium v2 cuesta **8.500 ARS por mes**. La versión inicial de Premium conserva su precio nulo en el historial. La migración publica v2 en instalaciones con el catálogo inicial y respeta cualquier versión posterior que ya se haya configurado.

La versión inicial configura 3 recomendaciones diarias para Free y 15 para Premium. El catálogo marca este beneficio como disponible cuando el backend tiene activadas las recomendaciones y la cuota del plan es positiva.

`SubscriptionPlans` identifica cada versión por código y número. Sus beneficios pertenecen a esa versión mediante `PlanBenefits`. Para cambiar precio o cuota, se inserta la próxima versión junto con sus beneficios en una sola transacción de MySQL. La versión anterior conserva sus condiciones. Como máximo se publica una versión vigente por código. Si la versión más reciente está desactivada, ese plan desaparece del catálogo hasta publicar una versión activa posterior.

El catálogo no tiene relación con los roles de Identity. El estado de la suscripción informa el plan efectivo desde el servidor.

## Planes y suscripción en la cuenta

`/plans` es pública. Muestra el precio vigente y solo los beneficios disponibles. Desde **Mi perfil → Mi suscripción** se accede a `/subscription`, que requiere sesión.

`GET /api/subscriptions/me` determina el titular desde el JWT y devuelve `status`, `effectivePlan`, `plan`, `nextRenewalAt` y `accessEndsAt`. `plan` conserva la versión asociada a la suscripción, aunque se publique un precio distinto en el catálogo. Una cuenta sin suscripción recibe `none`, plan efectivo `free` y fechas nulas.

La lectura distingue `pending`, `active`, `pastDue`, `canceled` y `expired`. El acceso termina al alcanzar el plazo registrado. La gracia se aplica a cuentas con un período pagado previo. Una renovación cancelada conserva ese período y deja de mostrar próxima renovación. En Angular, las fechas se muestran en la hora local del navegador.

## Alta de prueba con Mercado Pago

`POST /api/subscriptions` requiere sesión, un correo confirmado y un cuerpo con `planVersion` e `idempotencyKey` (UUID). Por ejemplo, para Premium v2 se envía `{"planVersion":2,"idempotencyKey":"19b1d741-d7d3-4258-bf72-041337afd1ee"}`. El servidor lee el precio, la moneda y la periodicidad del catálogo. Responde `200` con el enlace del checkout alojado o `202` cuando la solicitud sigue pendiente. Un plan desactualizado devuelve `409`, el rechazo explícito del alta devuelve `422` y el checkout deshabilitado devuelve `503`.

Se guarda una intención por clave y cuenta y se reserva un solo checkout en curso por cuenta, incluso entre pestañas. El alta se confirma localmente antes de llamar a `POST /preapproval` con estado `pending`. Se conserva la referencia externa propia y la versión exacta del plan. Si el resultado se pierde, un nuevo intento consulta `/preapproval/search` por el correo original y verifica la referencia, moneda, importe y período. Una búsqueda vacía deja el alta pendiente y permite volver a consultar. El reintento conserva la referencia original y evita enviar otro alta mientras el resultado sea incierto. [Alta pendiente](https://www.mercadopago.com.ar/developers/es/docs/subscriptions/integration-configuration/subscription-no-associated-plan/pending-payments) y [búsqueda de suscripciones](https://www.mercadopago.com.ar/developers/es/reference/online-payments/subscriptions/search-preapproval/get).

El retorno va a `/subscription`. La página consulta el estado de la cuenta al backend. El plan efectivo permanece en Free mientras no haya un período pagado vigente. Los tests usan un proveedor y un transporte simulados.

### Configuración y prueba del checkout

El checkout empieza deshabilitado. Desde la raíz del repositorio, ejecutá `& .\backend\scripts\Enable-MercadoPagoSandbox.ps1`. Ingresá el Access Token de prueba con entrada oculta. Para un token `APP_USR-`, tanto el script como el backend comprueban que Mercado Pago identifique al titular como `test_user` en `GET /users/me`. Los tokens `TEST-` siguen funcionando. El script guarda el token, la URL de retorno local y la habilitación del checkout en User Secrets. En Development, la integración envía `X-scope: stage` con tokens `TEST-`. Con tokens `APP_USR-` usa la cuenta vendedora de prueba verificada y omite ese encabezado. Usá una cuenta Playtrough con el correo confirmado de un comprador de prueba. [Cuentas de prueba](https://www.mercadopago.com.ar/developers/es/docs/subscriptions/additional-content/your-integrations/test/accounts).

1. Abrí `/plans` con sesión. Elegí **Contratar en modo de prueba** y luego **Ir a Mercado Pago**.
2. Volvé a `/subscription` y verificá **Pendiente de confirmación** con plan efectivo **Free**.
3. Si se pierde la respuesta del alta, usá **Recuperar checkout** en la cuenta para buscar la intención existente. Las pruebas automatizadas cubren el caso en que el proveedor ya creó el alta y una primera búsqueda todavía no la devuelve.

## Confirmación y renovación

`POST /api/webhooks/mercadopago` valida `x-signature` con el secreto del webhook, `x-request-id` y `data.id` de la URL, con tolerancia de cinco minutos. La URL y el cuerpo deben referirse al mismo recurso. Los tópicos admitidos son `subscription_preapproval`, `subscription_authorized_payment` y `payment`. El servidor responde `200` tras confirmar en MySQL el recibo y el trabajo pendiente. La misma notificación se deduplica por tópico, ID de evento y recurso. [Webhooks de Suscripciones](https://www.mercadopago.com.ar/developers/es/docs/subscriptions/additional-content/your-integrations/notifications/webhooks).

El procesador consulta la suscripción y la factura canónicas y luego obtiene el pago por su ID. Vincula la suscripción por la referencia original del alta y verifica que el pagador, el importe, la moneda y la frecuencia mensual coincidan. La autorización de la suscripción y la existencia de una factura programada mantienen la cuenta en Free mientras no haya un cobro aprobado que cubra el período actual. [Obtener factura](https://www.mercadopago.com.ar/developers/es/reference/online-payments/subscriptions/get-authorized-payment/get) y [obtener pago](https://www.mercadopago.com.ar/developers/es/reference/online-payments/subscriptions/get-payment/get).

Cada período comienza en `debit_date` de la factura y termina al sumar un mes calendario. Una aprobación anticipada queda registrada y surte efecto desde el inicio del período. Las facturas recibidas fuera de orden conservan su fecha original. La transacción registra cada ID de pago una sola vez y admite varios intentos por factura. Una segunda aprobación para el mismo período conserva la fecha de fin. El aviso de primera activación enlaza a **Mi suscripción**.

Una tarea periódica revisa las suscripciones habilitadas aunque falte el webhook. Hace un barrido cada 30 segundos y programa la siguiente consulta de cada suscripción a cinco minutos. También busca altas cuyo resultado quedó incierto y vuelve a comprobar los cobros que sostienen el acceso.

### Prueba de confirmación

1. En el entorno de prueba de Mercado Pago, configurá un endpoint HTTPS que reenvíe a `http://localhost:5000/api/webhooks/mercadopago` y activá los tópicos indicados. Ejecutá `& .\backend\scripts\Enable-MercadoPagoSandbox.ps1 -WebhookOnly` para guardar la clave de firma en User Secrets.
2. Iniciá backend y Angular, abrí `/plans` y prepará el checkout. Antes del pago, consultá `/subscription` y verificá **Pendiente de confirmación** y plan **Free**.
3. Con un cobro de prueba confirmado, verificá el aviso de activación y que **Mi suscripción** muestre **Premium** y la fecha del período. Los tests con transporte simulado cubren firma inválida, repetición, cobros ajenos, facturas recibidas fuera de orden, aprobación anticipada y recuperación cuando falta un webhook.

## Cancelación, cobros rechazados y vencimiento

- `POST /api/subscriptions/me/cancel` toma la cuenta del JWT. Devuelve `200` con `confirmed` cuando Mercado Pago confirma la baja, `202` con `pending` si queda pendiente y `422` ante un rechazo definitivo. Si se pierde la respuesta, la tarea periódica vuelve a consultar el estado en Mercado Pago antes de repetir la solicitud. Se conserva el acceso del período pagado y se elimina la próxima renovación al confirmar. [Gestionar suscripciones](https://www.mercadopago.com.ar/developers/es/docs/subscriptions/subscription-management).
- Un primer cobro rechazado deja la cuenta en Free. Después de un período pagado, el acceso se conserva hasta su fecha de fin y durante la gracia configurada, si corresponde. `SubscriptionCheckout__GraceDays` acepta entre 0 y 30 días y vale 0 por defecto. Al vencer el plazo, la cuenta pasa a Free aunque la tarea periódica aún no haya enviado el aviso. Un cobro posterior aprobado restablece el acceso correspondiente.
- Un contracargo o reembolso total deja sin efecto el período financiado por ese pago. Un reembolso parcial conserva el acceso. Los avisos de rechazo y vencimiento enlazan a **Mi suscripción**. [Cancelaciones y devoluciones](https://www.mercadopago.com.ar/developers/en/docs/subscriptions/additional-content/cancellations-and-refunds).

### Prueba de cancelación y vencimiento

1. Con la integración de prueba habilitada y un período pagado, abrí **Mi suscripción**, elegí **Cancelar renovación** y confirmá. Si la operación demora, usá **Actualizar estado**. Cuando se confirme, verificá que figure **Renovación cancelada** y que **Fin del acceso** conserve la fecha pagada.
2. Con un cobro rechazado en el entorno de prueba, revisá el aviso de pago y el plan efectivo. Si existía un período pagado, verificá el corte al vencer el período o la gracia configurada. Podés reproducir el corte, el reintento y las devoluciones con los casos de `SubscriptionConfirmationTests`, que fijan el reloj y simulan las respuestas del proveedor.

## Historial de pagos

`GET /api/payments/me` usa el titular del JWT y devuelve los pagos registrados de todas sus suscripciones. Cada fila muestra el inicio del período en UTC, el estado actual, el importe decimal original, la moneda, el proveedor y la referencia del pago. La API devuelve únicamente esos campos por operación.

Los filtros opcionales son `status` (`approved`, `rejected`, `refunded` o `charged_back`), `from` y `to` (fechas UTC inclusivas del inicio del período). El límite predeterminado es 10 y admite de 1 a 50. El orden es del período más reciente al más antiguo, con desempate por ID descendente. Cuando hay otra página, reenviá `nextCursor` como `cursor` con los mismos filtros. El cursor está vinculado a la cuenta y los filtros.

En **Mi suscripción**, abrí **Historial de pagos** para cargar la primera página. Podés filtrar por estado y elegir **Cargar más pagos**. Un pago reembolsado conserva en el historial el importe original en su moneda.

## Beneficios vigentes

`GET /api/subscriptions/me` incluye `benefits` del plan efectivo en el nivel principal. `plan` sigue mostrando las condiciones de la suscripción asociada. `EntitlementService` lee la suscripción en cada consulta, aplica el inicio del período, el fin pagado y la gracia, y usa la versión vigente de Free si el acceso expiró. Una cancelación confirmada conserva el acceso hasta el fin pagado. Un cambio en los pagos se refleja con la misma sesión.

La API de recomendaciones aplica el beneficio del plan efectivo en el servidor. Angular vuelve a consultar el estado al regresar a la pestaña y muestra los beneficios disponibles que devuelve el servidor.

El beneficio `activityComparison` con valor positivo habilita la comparación de períodos en **Tu actividad y rachas** para un contrato Premium vigente. La migración incorpora el beneficio a las versiones Premium existentes.

### Prueba de historial y beneficios

1. Iniciá el backend y Angular según la guía de abajo. Entrá a `/subscription` con una cuenta que tenga cobros registrados, abrí **Historial de pagos** y probá el selector de estado.
2. Con el JWT de esa cuenta, consultá `GET /api/payments/me?limit=1`. Si hay más filas, enviá el cursor de la respuesta en otra consulta. Repetí la consulta con el JWT de otra cuenta y comprobá que cada cuenta reciba solo sus propios cobros.
3. Consultá `GET /api/subscriptions/me` antes y después del corte de un período de prueba usando el mismo JWT. Verificá `effectivePlan` y `benefits`. Los casos de `AccountSubscriptionsTests` prueban el vencimiento al instante exacto, la cancelación dentro del período pagado y el efecto de una reversión sobre el plan efectivo.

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
INSERT INTO PlanBenefits (`PlanId`, `Key`, `Value`)
SELECT `Id`, 'activityComparison', 1 FROM SubscriptionPlans WHERE `Code` = 'Premium' AND `Version` = 3;
COMMIT;
```

Hacé rollback ante cualquier error en la transacción. El importe del ejemplo es un dato de prueba. Después del cambio de prueba, la consulta pública muestra Premium v3 y Free v1.
