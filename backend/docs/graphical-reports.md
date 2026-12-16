# Reportes gráficos

## Estadísticas de la biblioteca

`GET /api/reports/me/library` requiere el JWT del titular. Devuelve el total de juegos, los desgloses por estado, año de lanzamiento, puntuación y género, y los conteos sin año, puntuación o género.

- `status` acepta `playing`, `backlog`, `beaten`, `completed` o `abandoned`.
- `fromYear` y `toYear` filtran el año de lanzamiento. Los límites son inclusivos, entre 1000 y 9999. Con un filtro de año se cuentan juegos con lanzamiento conocido dentro del rango.
- Se cuentan entradas actuales de la biblioteca. La puntuación sale de una reseña visible del titular para ese juego. El año y los géneros se toman de los metadatos locales vigentes.
- Un título multigénero contribuye una vez a cada género y una vez al total. Los nombres de géneros se agrupan sin distinguir mayúsculas. Los estados, los años con **Sin año** y las puntuaciones con **Sin puntuación** concilian por separado con el total.

### Prueba de punta a punta

1. Iniciá la API con `dotnet run --project backend/src/Playtrough.Api --launch-profile http` y Angular con `npm --prefix frontend start`.
2. Iniciá sesión con una cuenta que tenga juegos en varios estados y alguna reseña propia. Entrá a **Tu biblioteca → Estadísticas**.
3. Seleccioná **Estado**, **Lanzamiento**, **Puntuación** y **Género**. Abrí **Ver datos en tabla** y compará los conteos. Aplicá un filtro por estado y año y luego tocá **Limpiar**.
4. Con el JWT de esa cuenta, compará la pantalla con `GET /api/reports/me/library?status=backlog&fromYear=2020&toYear=2025`. Repetí con otra cuenta para comprobar que recibe cifras de su propia biblioteca.

El gráfico muestra hasta diez categorías para conservar etiquetas legibles. La tabla incluye el desglose completo. Las pruebas de integración usan SQLite y un esquema MySQL local descartable con prefijo `playtrought_library_report_test_`, configurado por `PLAYTROUGHT_LIBRARY_REPORT_TEST_MYSQL`.

## Actividad mensual y rachas

`GET /api/reports/me/activity` usa el titular del JWT. Acepta `from` y `to` en formato `YYYY-MM-DD`, ambos inclusivos. El informe abarca hasta 366 días, hasta la fecha UTC de hoy. Si se omite el inicio, muestra los 90 días que terminan en `to` o en hoy, limitados a partir de 1970.

- La biblioteca aporta altas y cambios de estado en la fecha efectiva informada al guardar. Las copias en la línea de tiempo quedan fuera del cálculo.
- Las reseñas aportan una publicación por creación, según su fecha UTC. Editar o borrar una reseña no genera actividad adicional. Una publicación conserva su registro si la reseña se borra más adelante.
- Un día con una o más acciones suma una vez a la racha. La racha al cierre termina en la última fecha seleccionada y vale cero si ese día no hubo actividad. La racha más larga se calcula dentro del período.

La migración incorpora una tabla con el identificador de la reseña, el titular y la fecha UTC de creación. Recupera el historial de las reseñas que existían al aplicar la migración. Las borradas antes de esa fecha no tienen datos recuperables.

En Angular, entrá a **Tu biblioteca → Estadísticas → Ver actividad y rachas**. Elegí un período que incluya un alta, un cambio de estado y una reseña publicada. Contrastá las dos series con **Ver datos en tabla** y probá un tramo sin actividad. Podés comparar los valores con `GET /api/reports/me/activity?from=2026-01-01&to=2026-02-01` usando el JWT de la misma cuenta.

## Usuarios y actividad de la plataforma

`GET /api/admin/reports/users` requiere un JWT con rol Admin. Usa las mismas reglas de fechas inclusivas y UTC que el informe personal. Muestra 90 días por defecto y admite hasta 366.

- Las altas se cuentan según la fecha UTC de creación de la cuenta.
- Una cuenta está activa si agregó un juego a su biblioteca, cambió el estado de una entrada o publicó una reseña. Para la actividad de plataforma se usa la fecha UTC de registro de la acción, aunque la biblioteca permita indicar una fecha efectiva distinta.
- Cada cuenta activa aporta una unidad al mes en que actuó. Si actuó en más de un mes, aporta una sola unidad al total del período. Los meses sin acciones se incluyen con cero.

La base calcula los agregados en una lectura consistente. Los índices de fecha cubren las cuentas y las publicaciones. El índice de biblioteca usa tipo de evento, fecha y usuario.

En Angular, iniciá sesión como Admin y entrá a **Roles de usuarios → Ver usuarios y actividad**. Elegí un período que abarque altas y actividad en más de un mes y compará el gráfico con **Ver datos en tabla**. Usá el JWT de Admin para contrastar los conteos con el endpoint. Probá la misma consulta con un JWT de Usuario o Moderador para confirmar que devuelve `403`.

## Métricas de moderación

`GET /api/admin/reports/moderation` requiere un JWT con rol Admin. Acepta `from` y `to` inclusivos en UTC, con los mismos límites de 90 días por defecto y 366 de máximo. Devuelve exclusivamente agregados y deshabilita el almacenamiento en caché.

- El período selecciona por fecha de creación. Se cuenta cada caso una vez por su ID y se muestra su estado actual. Decisiones y apelaciones posteriores al período pueden cambiar los resultados de esos mismos casos.
- El tiempo medio, en horas, mide desde la creación hasta el primer cierre como resuelto o descartado. Incluye el rechazo de una apelación cuando cierra por primera vez un caso ocultado automáticamente. Si se reabre o revierte un caso, se conserva el primer cierre. El promedio es `null` cuando ningún caso tiene cierre registrado.
- La intervención de IA cuenta casos creados por IA, con un análisis completado vinculado o con un ocultamiento automático. El denominador es el total de casos del período.
- La reversión cuenta ocultamientos automáticos restaurados o con apelación aceptada. El denominador abarca ocultamientos confirmados, restaurados o con apelación resuelta. Una apelación pendiente no suma al denominador. Cada ocultamiento suma una vez aunque tenga confirmación y apelación.

Las consultas de estado, IA y cierres usan los casos y su historial en una misma lectura consistente. La base agrupa los cierres por caso y devuelve únicamente el primer par de fechas para calcular la duración. La migración agrega un índice por fecha de creación y estado.

En Angular, entrá como Admin a **Mi perfil → Moderación → Ver métricas**. Seleccioná el período en que se creó un caso, abrí **Ver datos en tabla** y compará el total con la suma de estados. Confirmá o revertí un ocultamiento automático de prueba y volvé a consultar el informe. Revisá los denominadores y que el total conserve el mismo caso. Probá también un período vacío y consultá el endpoint con un JWT de Moderador para verificar el `403`.

## Métricas de suscripciones

`GET /api/admin/reports/subscriptions` requiere un JWT con rol Admin. Acepta `from` y `to` inclusivos en UTC, con 90 días por defecto y hasta 366. Las métricas cubren contratos Premium. El corte usa el final del último día o la hora actual cuando se incluye hoy.

- **Activas al corte.** Se reconstruye el acceso usando el último estado registrado hasta el corte y sus fechas de pago y gracia. Una cancelación con tiempo pagado sigue contando hasta que vence el acceso.
- **Altas iniciales.** Se cuenta la primera activación registrada de cada contrato en el período. Renovaciones y restablecimientos de un contrato existente conservan el alta original.
- **Bajas de acceso.** Se cuenta cada contrato que perdió el acceso al menos una vez dentro del período. La pérdida se registra en la fecha de vencimiento efectiva, en el fin de la gracia o al aplicar una reversión que interrumpe el acceso.
- **Ingresos estimados.** Por cada moneda, los cobros brutos se agrupan por fecha de aprobación y las devoluciones y contracargos por fecha de registro. Se resta la devolución aunque el cobro original pertenezca a otro período. El resultado es anterior a comisiones e impuestos. Un resultado negativo puede aparecer en un período con más devoluciones que cobros.

La migración recupera los reembolsos totales y contracargos históricos con el importe original. Para fechar esos movimientos usa la última fecha disponible del proveedor, después la de aprobación y finalmente la fecha de migración. Registra desde este cambio cada incremento de devolución, incluidos los parciales. Los importes parciales anteriores se incorporan si el proveedor vuelve a informar el acumulado. La gracia anterior se recupera cuando queda respaldada por el estado reciente. Los contratos previos sin historial se incorporan desde la migración.

En Angular, entrá como Admin a **Roles → Ver métricas de suscripciones**. Seleccioná dos períodos a ambos lados del vencimiento de una suscripción cancelada. Verificá que salga de las activas en el corte correspondiente y aparezca en bajas. Contrastá cobros, devoluciones y estimado de cada moneda con los datos del entorno de prueba y con el endpoint. Un JWT de Moderador debe recibir `403`.

## Exportación de reportes

Agregá `/export?format=csv` o `/export?format=pdf` a cada endpoint de reporte. La descarga conserva la validación de fechas, los filtros de biblioteca y los permisos de la consulta. La biblioteca y la actividad personal siempre usan la cuenta autenticada. Usuarios, moderación y suscripciones requieren rol Admin.

| Reporte | Endpoint de descarga |
| --- | --- |
| Biblioteca | `GET /api/reports/me/library/export` |
| Actividad y rachas | `GET /api/reports/me/activity/export` |
| Usuarios | `GET /api/admin/reports/users/export` |
| Moderación | `GET /api/admin/reports/moderation/export` |
| Suscripciones | `GET /api/admin/reports/subscriptions/export` |

El archivo se genera al solicitarlo y se entrega como adjunto con caché deshabilitada. El límite es de 2000 filas de datos, 256 caracteres por celda y 262.144 caracteres en total. Si se supera, la API devuelve `422` y se puede reducir el alcance.

- **CSV.** UTF-8 con BOM, separador coma, finales de línea CRLF y punto decimal. Las columnas son Sección, Detalle, Métrica, Valor y Unidad. Las celdas de texto con prefijos de fórmula se protegen con un apóstrofo al inicio, incluso si el prefijo está precedido de espacios. Los números negativos conservan su signo y las métricas sin datos se presentan vacías.
- **PDF.** Incluye título, alcance, período o filtros, fecha UTC de generación y unidades. Las tablas repiten encabezados en cada página y muestran «Sin datos» cuando falta una métrica. Las horas de resolución se muestran con hasta dos decimales. Los caracteres fuera de la cobertura de la fuente aparecen como códigos Unicode y se conservan en el CSV.

En Angular, aplicá los filtros del informe y elegí **Descargar CSV** o **Descargar PDF**. Compará los valores con la pantalla y la tabla del reporte. Para verificar un período vacío, descargá ambos formatos y revisá los ceros o valores sin datos. Desde la API, repetí una descarga administrativa con JWT de Moderador para verificar el `403`.

## Comparación de períodos Premium

`GET /api/reports/me/activity/comparison` requiere el beneficio vigente `activityComparison` y toma el titular del JWT. Usa las mismas fechas inclusivas y el mismo historial del informe básico. Selecciona automáticamente los días inmediatamente anteriores en igual cantidad. Si elegís del 1 al 3 de febrero de 2026, la comparación va del 29 al 31 de enero de 2026.

El período seleccionado admite hasta 366 días y, si se omiten ambas fechas, toma los últimos 90 días UTC. Ambos períodos deben empezar en 1970 o después. El informe compara altas y cambios de estado de biblioteca, reseñas publicadas, días activos y rachas. Las rachas se calculan dentro de cada período y la columna **Variación** resta el valor anterior al seleccionado.

El servidor devuelve `403` con código `activity_comparison_unavailable` si falta el beneficio o si el acceso vence. El vencimiento se verifica con cada solicitud, incluso con el mismo JWT. Al llegar al vencimiento anunciado o volver a la ventana, el panel solicita una nueva validación. El informe básico y sus descargas siguen disponibles en Free.

1. Iniciá backend y Angular según los comandos de la sección inicial de esta guía. Iniciá sesión con una cuenta Premium vigente y entrá a **Tu biblioteca → Estadísticas → Ver actividad y rachas**.
2. Aplicá un período que abarque acciones registradas y tocá **Comparar períodos**. Compará cada columna con los totales de **Actividad mensual** al aplicar por separado las dos fechas que muestra la comparación.
3. Repetí con una cuenta Free. Deberías ver **Ver planes** y seguir pudiendo consultar la actividad mensual. Desde la API, probá el endpoint con ambas cuentas. Para verificar el vencimiento con el mismo token, usá un contrato de prueba próximo a vencer y volvé a consultar sin cerrar sesión.
