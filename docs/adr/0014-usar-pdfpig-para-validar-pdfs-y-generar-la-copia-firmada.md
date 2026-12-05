# 0014. Usar PdfPig para validar los PDFs y generar la copia firmada

- Fecha: 2026-12-05
- Requisitos: "1. Recepción de documentos" y "2. Firma"

## Contexto

La API responde apenas recibe un documento, y el PDF se revisa después, en el worker ([ADR 0005](0005-usar-redis-streams-para-la-cola-de-trabajos.md)). La [ADR 0011](0011-usar-minimal-apis-con-validacion-en-tres-niveles.md) deja en el worker la revisión de que el PDF sea legible, pero no define qué significa "legible" ni qué revisa la API antes de responder. En hora punta llegan cientos de documentos en pocos minutos, así que la API no debería leer cada PDF completo.

Al completarse un documento, el worker genera la copia firmada: el original con una hoja de firmas al final ([ADR 0013](0013-guardar-los-pdfs-en-un-volumen-local.md)). La biblioteca tiene que leer PDFs que envían los clientes, que no son de confianza, y escribir esa copia con nombres en español, con tildes y eñes.

Debe correr en .NET 10 sobre Linux ([ADR 0001](0001-usar-dotnet-10-lts.md)) y tener una licencia que permita usarla en un servicio sin publicar su código. La AGPL no lo permite: obliga a ofrecer el código fuente a quienes usan el servicio por la red. Además, como el worker interpreta archivos que no controla, la biblioteca debería seguir recibiendo correcciones.

## Opciones consideradas

1. **Revisar solo los primeros bytes** (`%PDF-`), sin biblioteca.
   - A favor: instantáneo y sin dependencias.
   - En contra: un archivo truncado o corrupto pasa la revisión, y no sirve para escribir la copia firmada.
2. **PDFsharp**, que modifica un PDF existente.
   - A favor: la copia conserva todo el original.
   - En contra: desde la versión 6.5.0 (2026-10-13) se publica [bajo AGPL o licencia comercial](https://docs.pdfsharp.net/General/History.html). La [6.2.4](https://www.nuget.org/packages/PDFsharp/6.2.4) es la última con licencia MIT, así que fijarla deja al worker leyendo archivos de clientes con una versión que ya no recibirá correcciones bajo MIT. Además, depende de una versión de `System.Security.Cryptography.Pkcs` con dos vulnerabilidades conocidas. [ResPdfSharp](https://github.com/respellion/respdfsharp), un fork con licencia MIT, se creó el 2026-11-23 y aún no tiene historial.
3. **[PdfPig](https://github.com/UglyToad/PdfPig)** (Apache 2.0), que lee PDFs y arma documentos nuevos copiando páginas.
   - A favor: licencia permisiva; activa desde 2017, con 74 colaboradores y una versión cada pocos meses (la 0.1.16 es del 2026-08-22); sin dependencias nativas ni vulnerables.
   - En contra: la copia es un documento nuevo, así que pierde lo que vive fuera de las páginas, como los marcadores. Además, sigue en versión 0.1.
4. **Otras bibliotecas.** iText usa AGPL o licencia comercial. QuestPDF es gratis solo para empresas con ingresos anuales bajo USD 1 millón. miPDFlib y Aspose.PDF.FOSS tienen licencias permisivas, pero son recientes o están en alfa.

## Decisión

Usar PdfPig (opción 3), fijada en `Directory.Packages.props`. De las opciones con licencia permisiva, es la única mantenida y con historial que lee los PDFs y escribe la copia firmada.

**Revisión en dos lugares.** Esta tabla precisa el tercer nivel de la [ADR 0011](0011-usar-minimal-apis-con-validacion-en-tres-niveles.md):

| Dónde | Qué revisa | Resultado |
|---|---|---|
| API, antes de responder | El archivo no está vacío, no supera los 10 MB ([ADR 0013](0013-guardar-los-pdfs-en-un-volumen-local.md)) y empieza con `%PDF-`. No se confía en el `Content-Type` ni en el nombre del archivo. | 400 |
| Worker, al preparar el documento | El PDF es legible: PdfPig lo abre sin error, no está cifrado, tiene al menos una página y puede leer cada una. | `FAILED`, con el motivo `PDF_UNREADABLE`, que no se reintenta |

- La copia firmada lee cada página del original. Por eso, un PDF que pasa la revisión se puede copiar cuando el documento se completa.
- Se rechaza cualquier PDF cifrado, incluso uno que se lee sin contraseña y solo restringe los cambios: copiarlo a un documento nuevo quitaría esas restricciones.
- Cualquier error al interpretar el archivo es `PDF_UNREADABLE`. Una falla de la plataforma, como no encontrar el archivo en el volumen, no lo es: se reintenta y, si persiste, el motivo es `PROCESSING_ERROR`, que soporte puede reintentar ([estados](../estados.md)).

**Copia firmada.** PdfPig copia las páginas del original a un documento nuevo y agrega al final la hoja de firmas. El texto usa la fuente Liberation Sans (licencia SIL OFL 1.1), incluida en el proyecto, porque con las fuentes estándar del PDF PdfPig no escribe bien las tildes ni la eñe: "Pérez" sale como "PØrez".

## Consecuencias

- Un PDF corrupto se recibe con 202, y el cliente ve después el documento en `FAILED`, con su motivo. Es el costo de responder sin leer el PDF.
- La API nunca interpreta un PDF: un archivo malicioso o muy pesado de procesar afecta al worker, no a la recepción.
- La copia firmada pierde los marcadores del original, y podría perder otras partes que viven fuera de las páginas. El original queda intacto.
- La fuente, de unos 400 KB, va en el repositorio junto con su licencia.
- PdfPig sigue en 0.x, así que una versión nueva puede cambiar su API. Se actualiza a propósito, no de forma automática.
- Con un PDF de 9,8 MB, la revisión tardó milisegundos y la copia firmada unos 100 ms, en una prueba previa a esta decisión.

## Cómo se verifica

- Pruebas de la revisión del worker: un PDF válido es legible; uno truncado, uno con contenido basura, uno cifrado con contraseña, uno que solo restringe los cambios y uno sin páginas no lo son.
- Prueba de la copia firmada: tiene una página más que el original, sus páginas conservan el texto del original y la hoja muestra nombres con tildes y eñes.
- Un archivo vacío, sin `%PDF-` o de más de 10 MB responde 400.
- End-to-end: un PDF corrupto responde 202 y se consulta hasta verlo en `FAILED` con `PDF_UNREADABLE`.

## Cuándo revisarla

- Si la copia firmada debe conservar todo el original, como marcadores o formularios: una biblioteca que modifique el PDF en vez de copiar sus páginas, por ejemplo PDFsharp con licencia comercial.
- Si la firma debe ser una firma digital con certificado (PAdES): una biblioteca que la soporte.
- Si PdfPig deja de mantenerse: un fork de PDFsharp con licencia MIT que haya madurado, o una licencia comercial.
