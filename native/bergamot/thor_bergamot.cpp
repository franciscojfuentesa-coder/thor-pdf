// Puente en C entre THOR PDF y bergamot-translator (el motor de traducción local de Firefox).
// Se compila como DLL y se carga dentro del motor aislado. Recibe los modelos ya leídos en memoria (THOR verifica
// su SHA-256 antes de pasarlos), así que la biblioteca no abre archivos ni usa la red.
#include <cstring>
#include <memory>
#include <string>
#include <vector>

#include "translator/definitions.h"
#include "translator/response.h"
#include "translator/response_options.h"
#include "translator/service.h"
#include "translator/translation_model.h"

namespace mb = marian::bergamot;

namespace {
struct Engine {
  std::unique_ptr<mb::BlockingService> service;
  std::shared_ptr<mb::TranslationModel> model;
};

mb::AlignedMemory Copy(const void* data, size_t size, size_t alignment) {
  mb::AlignedMemory memory(size, alignment);
  std::memcpy(memory.begin(), data, size);
  return memory;
}

void SetError(char* error, int capacity, const std::string& message) {
  if (error == nullptr || capacity <= 0) return;
  std::strncpy(error, message.c_str(), static_cast<size_t>(capacity) - 1);
  error[capacity - 1] = '\0';
}

// Opciones de Firefox para estos modelos (intgemm con factores alfa, búsqueda voraz).
const char* kConfig =
    "beam-size: 1\n"
    "normalize: 1.0\n"
    "word-penalty: 0\n"
    "max-length-break: 128\n"
    "mini-batch-words: 1024\n"
    "workspace: 128\n"
    "max-length-factor: 2.0\n"
    "skip-cost: true\n"
    "cpu-threads: 0\n"
    "quiet: true\n"
    "quiet-translation: true\n"
    "gemm-precision: int8shiftAlphaAll\n"
    "alignment: soft\n"
    // Marian consulta los nombres de los vocabularios al construir la capa de embeddings (solo para saber si es un
    // vocabulario factorizado, por la extensión .fsv). Los datos vienen en memoria; estos nombres no se abren.
    // Sin ellos lee fuera de una lista vacía (en WebAssembly no falla por casualidad; en Windows sí).
    "vocabs:\n"
    "  - vocab.spm\n"
    "  - vocab.spm\n";
}  // namespace

extern "C" {

__declspec(dllexport) void* thor_translator_create(const char* sourceLanguage, const char* targetLanguage,
                                                   const void* model, size_t modelSize, const void* lex, size_t lexSize,
                                                   const void* vocab, size_t vocabSize, char* error, int errorCapacity) {
  try {
    if (model == nullptr || modelSize == 0 || vocab == nullptr || vocabSize == 0) {
      SetError(error, errorCapacity, "Faltan el modelo o el vocabulario.");
      return nullptr;
    }
    mb::MemoryBundle bundle;
    bundle.models.emplace_back(Copy(model, modelSize, 256));
    if (lex != nullptr && lexSize > 0) bundle.shortlist = Copy(lex, lexSize, 64);
    auto shared = std::make_shared<mb::AlignedMemory>(Copy(vocab, vocabSize, 64));
    bundle.vocabs.push_back(shared);  // origen y destino comparten vocabulario
    bundle.vocabs.push_back(shared);

    auto engine = std::make_unique<Engine>();
    mb::BlockingService::Config serviceConfig;
    serviceConfig.cacheSize = 0;
    serviceConfig.logger.level = "off";
    engine->service = std::make_unique<mb::BlockingService>(serviceConfig);
    engine->model = std::make_shared<mb::TranslationModel>(std::string(kConfig), std::move(bundle));
    // Los idiomas solo se registran en la compilación web del motor; aquí se reciben por si una versión futura los usa.
    (void)sourceLanguage;
    (void)targetLanguage;
    return engine.release();
  } catch (const std::exception& ex) {
    SetError(error, errorCapacity, ex.what());
  } catch (...) {
    SetError(error, errorCapacity, "Error desconocido al cargar el modelo.");
  }
  return nullptr;
}

// Traduce texto UTF-8. Devuelve una cadena UTF-8 que hay que liberar con thor_translator_free, o nullptr si falla.
__declspec(dllexport) char* thor_translator_translate(void* handle, const char* text, char* error, int errorCapacity) {
  try {
    auto* engine = static_cast<Engine*>(handle);
    if (engine == nullptr || text == nullptr) {
      SetError(error, errorCapacity, "Parámetros inválidos.");
      return nullptr;
    }
    std::vector<std::string> sources{std::string(text)};
    std::vector<mb::ResponseOptions> options(1);
    auto responses = engine->service->translateMultiple(engine->model, std::move(sources), options);
    const std::string& out = responses.at(0).target.text;
    char* result = static_cast<char*>(std::malloc(out.size() + 1));
    if (result == nullptr) {
      SetError(error, errorCapacity, "Memoria insuficiente.");
      return nullptr;
    }
    std::memcpy(result, out.c_str(), out.size() + 1);
    return result;
  } catch (const std::exception& ex) {
    SetError(error, errorCapacity, ex.what());
  } catch (...) {
    SetError(error, errorCapacity, "Error desconocido al traducir.");
  }
  return nullptr;
}

__declspec(dllexport) void thor_translator_free(char* text) { std::free(text); }

__declspec(dllexport) void thor_translator_destroy(void* handle) { delete static_cast<Engine*>(handle); }

}  // extern "C"
