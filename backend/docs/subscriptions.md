# Suscripción premium

## Catálogo de planes

`GET /api/plans` es público. Devuelve los planes vigentes con código, versión, precio decimal, moneda, período y beneficios. Free tiene precio cero y período nulo. Premium se inicializa como mensual en ARS, con precio nulo hasta publicar un importe. El catálogo se obtiene del servidor.

La versión inicial reserva 3 recomendaciones diarias para Free y 15 para Premium. Son valores iniciales configurables por versión. El catálogo expone estas cuotas con `isAvailable: false` hasta integrar la función. Las pantallas deberán mostrar como disponibles los beneficios que indique el servidor.

`SubscriptionPlans` identifica cada versión por código y número. Sus beneficios pertenecen a esa versión mediante `PlanBenefits`. Para cambiar precio o cuota, se inserta la próxima versión junto con sus beneficios en una sola transacción de MySQL. La versión anterior conserva sus condiciones. Como máximo se publica una versión vigente por código. Si la versión más reciente está desactivada, ese plan desaparece del catálogo hasta publicar una versión activa posterior.

El catálogo no tiene relación con los roles de Identity. La futura asignación de acceso comercial se resolverá desde el estado de la suscripción.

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

Para verificar un cambio de precio en una base de prueba con solo las versiones iniciales, publicá una nueva versión con un precio de ejemplo:

```sql
START TRANSACTION;
INSERT INTO SubscriptionPlans (`Code`, `Version`, `Price`, `Currency`, `Interval`, `IsActive`)
VALUES ('Premium', 2, 1200.50, 'ARS', 'Month', TRUE);
INSERT INTO PlanBenefits (`PlanId`, `Key`, `Value`)
SELECT `Id`, 'recommendationsPerDay', 15 FROM SubscriptionPlans WHERE `Code` = 'Premium' AND `Version` = 2;
COMMIT;
```

Hacé rollback ante cualquier error en la transacción. El importe del ejemplo es un dato de prueba. La consulta pública muestra Premium v2 con ese importe y Free v1. Las pantallas y el estado de la suscripción se incorporan en la siguiente fase.
