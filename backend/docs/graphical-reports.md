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
