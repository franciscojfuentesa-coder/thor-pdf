/*
 * THOR PDF: sustituto mínimo de libcurl para Tesseract (OCR).
 *
 * Tesseract solo usa libcurl cuando se le pide leer una imagen desde una URL (http://…); THOR nunca lo hace y el
 * motor de OCR no tiene red. Con este sustituto, curl_easy_init() devuelve NULL y Tesseract informa el error sin
 * conectarse. Así no se distribuye código de red (libcurl, libssh2, libidn2, libpsl, brotli…) dentro del OCR.
 * Sin dependencias: no importa ninguna DLL.
 */
#define CURLE_FAILED_INIT 2
void *curl_easy_init(void) { return 0; }
int curl_easy_setopt(void *c, int o, ...) { (void)c; (void)o; return CURLE_FAILED_INIT; }
int curl_easy_perform(void *c) { (void)c; return CURLE_FAILED_INIT; }
void curl_easy_cleanup(void *c) { (void)c; }
const char *curl_easy_strerror(int code) { (void)code; return "THOR PDF: sin red en el OCR"; }
int __stdcall DllEntry(void *h, unsigned long r, void *p) { (void)h; (void)r; (void)p; return 1; }
