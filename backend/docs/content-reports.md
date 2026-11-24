# Reportar contenido

`POST /api/reports` requiere autenticación. El cuerpo contiene `contentType`, `targetId` y `reason`. Los tipos son `review`, `comment`, `message` y `profile`. `targetId` lleva el ID en texto o el nombre de usuario para perfiles. Los motivos son `harassment`, `hate`, `spam` y `other`.

El servidor responde `202` con un recibo. La misma cuenta obtiene el mismo recibo al reenviar un reporte de la misma versión del contenido. Un recurso inaccesible, inexistente, retirado o propio devuelve `404`. Un perfil requiere acceso a la ficha completa. El límite predeterminado es de diez solicitudes por minuto por cuenta y es configurable en `RateLimit:ReportsWrite`.

La evidencia se guarda protegida por ASP.NET Data Protection. Para una reseña se conserva texto y puntuación, para comentarios y mensajes su texto y para perfiles la biografía, el usuario y la referencia al avatar. La referencia al avatar identifica el archivo al reportar. Los bytes de la imagen se conservan en el almacenamiento de avatares según su propio ciclo de vida. El recibo solo devuelve el ID del reporte. La lectura de evidencia y su retención desde el cierre se incorporan con los casos y su auditoría.

El despliegue debe conservar las claves de Data Protection para recuperar evidencia anterior después de reemplazar una instancia.

Para probarlo, abrí dos cuentas. Desde la segunda, reportá una reseña, comentario o mensaje visible de la primera y elegí un motivo. Probá repetir el envío y consultá el recibo desde la API. Un mensaje de un grupo privado devuelve `404` a una cuenta que no sea miembro.
