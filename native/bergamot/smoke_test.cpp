// Prueba de humo: carga un modelo desde archivos y traduce unas frases. Uso: smoke modelo lex vocab "texto"
#include <cstdio>
#include <fstream>
#include <iterator>
#include <string>
#include <vector>

extern "C" {
void* thor_translator_create(const void*, size_t, const void*, size_t, const void*, size_t, char*, int);
char* thor_translator_translate(void*, const char*, char*, int);
void thor_translator_free(char*);
void thor_translator_destroy(void*);
}

static std::vector<char> Read(const char* path) {
  std::ifstream in(path, std::ios::binary);
  return std::vector<char>(std::istreambuf_iterator<char>(in), std::istreambuf_iterator<char>());
}

int main(int argc, char** argv) {
  if (argc < 5) return 2;
  std::setvbuf(stdout, nullptr, _IONBF, 0);
  auto model = Read(argv[1]), lex = Read(argv[2]), vocab = Read(argv[3]);
  std::printf("leidos: modelo %zu, lex %zu, vocab %zu bytes\n", model.size(), lex.size(), vocab.size());
  char error[512] = {0};
  void* engine = thor_translator_create(model.data(), model.size(), lex.data(), lex.size(), vocab.data(), vocab.size(), error, sizeof(error));
  if (!engine) { std::printf("ERROR create: %s\n", error); return 1; }
  std::printf("modelo cargado\n");
  for (int i = 4; i < argc; i++) {
    char* out = thor_translator_translate(engine, argv[i], error, sizeof(error));
    if (!out) { std::printf("ERROR translate: %s\n", error); return 1; }
    std::printf("IN : %s\nOUT: %s\n", argv[i], out);
    thor_translator_free(out);
  }
  thor_translator_destroy(engine);
  return 0;
}
