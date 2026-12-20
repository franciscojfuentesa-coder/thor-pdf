/*
 * THOR PDF: sustituto mínimo de libarchive para Tesseract (OCR).
 *
 * Tesseract solo usa libarchive para leer datos de idioma empaquetados en un archivo comprimido; THOR entrega los
 * .traineddata normales. Con este sustituto, archive_read_new() devuelve NULL y Tesseract (TessdataManager::
 * LoadArchiveFile) pasa directamente a leer el archivo normal. Así no se distribuyen libarchive ni sus 7 bibliotecas
 * de compresión. Sin dependencias: no importa ninguna DLL.
 */
typedef unsigned long long size_t;
#define ARCHIVE_FATAL (-30)
void *archive_read_new(void) { return 0; }
int archive_read_support_filter_all(void *a) { (void)a; return ARCHIVE_FATAL; }
int archive_read_support_format_all(void *a) { (void)a; return ARCHIVE_FATAL; }
int archive_read_open_filename(void *a, const char *f, size_t b) { (void)a; (void)f; (void)b; return ARCHIVE_FATAL; }
int archive_read_next_header(void *a, void **e) { (void)a; if (e) *e = 0; return ARCHIVE_FATAL; }
long long archive_read_data(void *a, void *b, size_t n) { (void)a; (void)b; (void)n; return ARCHIVE_FATAL; }
int archive_read_free(void *a) { (void)a; return 0; }
const char *archive_entry_pathname(void *e) { (void)e; return 0; }
long long archive_entry_size(void *e) { (void)e; return 0; }
int __stdcall DllEntry(void *h, unsigned long r, void *p) { (void)h; (void)r; (void)p; return 1; }
