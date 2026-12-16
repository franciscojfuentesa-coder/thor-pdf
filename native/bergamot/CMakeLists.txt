# Se copia dentro de mozilla/translations/inference/thor y se agrega con add_subdirectory(thor), para heredar las
# mismas opciones de compilación que bergamot-translator (en MSVC, /MT y las instrucciones SIMD).
add_library(thorbergamot SHARED thor_bergamot.cpp)
# Mapa de símbolos para ubicar fallos (solo diagnóstico; no se distribuye).
target_link_options(thorbergamot PRIVATE /MAP)
target_link_libraries(thorbergamot PRIVATE bergamot-translator-source)

add_executable(thorbergamot-smoke smoke_test.cpp)
target_link_libraries(thorbergamot-smoke PRIVATE thorbergamot)
if(DEFINED SMOKE_STACK)
  target_link_options(thorbergamot-smoke PRIVATE /STACK:${SMOKE_STACK})
endif()
