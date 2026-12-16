// Prueba de humo: carga un modelo desde archivos y traduce frases fijas (UTF-8). Uso: smoke modelo lex vocab en|es
// Si hay un fallo de memoria, informa el módulo y la dirección relativa (RVA) para ubicarlo en el archivo .map.
#include <windows.h>
#include <cstdio>
#include <cstring>
#include <fstream>
#include <iterator>
#include <string>
#include <vector>

extern "C" {
void* thor_translator_create(const char*, const char*, const void*, size_t, const void*, size_t, const void*, size_t, char*, int);
char* thor_translator_translate(void*, const char*, char*, int);
void thor_translator_free(char*);
void thor_translator_destroy(void*);
}

static std::vector<char> Read(const char* path) {
  std::ifstream in(path, std::ios::binary);
  return std::vector<char>(std::istreambuf_iterator<char>(in), std::istreambuf_iterator<char>());
}

static LONG WINAPI OnCrash(EXCEPTION_POINTERS* info) {
  void* address = info->ExceptionRecord->ExceptionAddress;
  HMODULE module = nullptr;
  char name[MAX_PATH] = "?";
  if (GetModuleHandleExA(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                         static_cast<LPCSTR>(address), &module)) {
    GetModuleFileNameA(module, name, MAX_PATH);
  }
  std::printf("FALLO 0x%08lX en %s RVA 0x%llX\n", info->ExceptionRecord->ExceptionCode, name,
              static_cast<unsigned long long>(reinterpret_cast<char*>(address) - reinterpret_cast<char*>(module)));
  // Pila de llamadas: se desenrolla desde el contexto del fallo (x64) y se informa cada marco con su RVA.
  CONTEXT context = *info->ContextRecord;
  for (int frame = 0; frame < 40 && context.Rip != 0; frame++) {
    HMODULE frameModule = nullptr;
    char frameName[MAX_PATH] = "?";
    if (GetModuleHandleExA(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                           reinterpret_cast<LPCSTR>(context.Rip), &frameModule)) {
      GetModuleFileNameA(frameModule, frameName, MAX_PATH);
    }
    const char* shortName = std::strrchr(frameName, '\\') ? std::strrchr(frameName, '\\') + 1 : frameName;
    std::printf("  marco %02d %s RVA 0x%llX\n", frame, shortName,
                static_cast<unsigned long long>(context.Rip - reinterpret_cast<DWORD64>(frameModule)));
    DWORD64 imageBase = 0;
    PRUNTIME_FUNCTION function = RtlLookupFunctionEntry(context.Rip, &imageBase, nullptr);
    if (function == nullptr) {
      context.Rip = *reinterpret_cast<DWORD64*>(context.Rsp);  // función hoja
      context.Rsp += 8;
      continue;
    }
    void* handlerData = nullptr;
    DWORD64 establisher = 0;
    RtlVirtualUnwind(UNW_FLAG_NHANDLER, imageBase, context.Rip, function, &context, &handlerData, &establisher, nullptr);
  }
  if (info->ExceptionRecord->ExceptionCode == EXCEPTION_ACCESS_VIOLATION) {
    std::printf("  acceso %s a 0x%llX\n", info->ExceptionRecord->ExceptionInformation[0] ? "escritura" : "lectura",
                static_cast<unsigned long long>(info->ExceptionRecord->ExceptionInformation[1]));
  }
  return EXCEPTION_EXECUTE_HANDLER;
}

int main(int argc, char** argv) {
  std::setvbuf(stdout, nullptr, _IONBF, 0);
  SetUnhandledExceptionFilter(OnCrash);
  if (argc < 5) return 2;
  auto model = Read(argv[1]), lex = Read(argv[2]), vocab = Read(argv[3]);
  std::printf("leidos: modelo %zu, lex %zu, vocab %zu bytes\n", model.size(), lex.size(), vocab.size());
  std::vector<std::string> texts;
  if (std::string(argv[4]) == "en") {
    texts = {u8"Hello.", u8"Hello, how are you? This is a test of the offline translator.", u8"The quick brown fox jumps over the lazy dog."};
  } else {
    texts = {u8"Hola.", u8"Hola, ¿cómo estás? El señor Pérez compró un automóvil en 2019.", u8"La traducción se hace sin conexión."};
  }
  bool noLex = argc > 5 && std::string(argv[5]) == "nolex";
  char error[512] = {0};
  bool fromEnglish = std::string(argv[4]) == "en";
  void* engine = thor_translator_create(fromEnglish ? "en" : "es", fromEnglish ? "es" : "en", model.data(), model.size(), noLex ? nullptr : lex.data(), noLex ? 0 : lex.size(),
                                        vocab.data(), vocab.size(), error, sizeof(error));
  if (!engine) { std::printf("ERROR create: %s\n", error); return 1; }
  std::printf("modelo cargado%s\n", noLex ? " (sin lista corta)" : "");
  SetConsoleOutputCP(CP_UTF8);
  for (const auto& text : texts) {
    char* out = thor_translator_translate(engine, text.c_str(), error, sizeof(error));
    if (!out) { std::printf("ERROR translate: %s\n", error); return 1; }
    std::printf("IN : %s\nOUT: %s\n", text.c_str(), out);
    thor_translator_free(out);
  }
  thor_translator_destroy(engine);
  return 0;
}
