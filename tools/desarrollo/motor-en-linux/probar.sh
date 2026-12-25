#!/usr/bin/env bash
# Ejecuta las pruebas del motor en Linux, en segundos, antes de gastar una compilación en GitHub. Uso: tools/desarrollo/motor-en-linux/probar.sh [filtro]
# No reemplaza al CI: no prueba el aislamiento, la ventana, las imágenes de Windows (WIC) ni las fuentes de Windows. Fallo conocido por falta de
# arial.ttf: ReplaceTextBlock_UsesAStandardFont_WhenLettersAreMissing.
# Necesita: SDK de .NET 10, acceso a nuget.org y qpdf (apt install qpdf).
set -euo pipefail
root=$(cd "$(dirname "$0")/../../.." && pwd); work=${THOR_LINUX:-/tmp/thor-linux}
mkdir -p "$work"/{worker,pruebas,pdfium}
tag=$(python3 -I -c "import json,sys;print(json.load(open(sys.argv[1],encoding='utf-8-sig'))['tag'])" "$root/native/pdfium/pdfium.lock.json")
if [ ! -f "$work/pdfium/$(basename "$tag")" ]; then
  curl -fsSL "https://github.com/bblanchon/pdfium-binaries/releases/download/${tag/\//%2F}/pdfium-linux-x64.tgz" | tar -xz -C "$work/pdfium"
  touch "$work/pdfium/$(basename "$tag")"
fi
# qpdf del sistema en vez de la DLL, y sin los códecs de imagen de Windows.
python3 -I - "$root/src/ThorPdf.Worker/QpdfNative.cs" "$work/worker/QpdfNative.cs" <<'P'
import re, sys
text = open(sys.argv[1], encoding='utf-8-sig').read()
text, a = re.subn(r'internal static string\? FindLibrary\(\)\s*\{.*?\n    \}', 'internal static string? FindLibrary() => Directory.GetFiles("/usr/lib/x86_64-linux-gnu", "libqpdf.so.*").OrderBy(f => f.Length).First();', text, flags=re.S)
text, b = re.subn(r'LoadLibraryExW\(file,[^;]*?\);', 'NativeLibrary.Load(file);', text)
assert a == b == 1, 'QpdfNative.cs cambió: revise este reemplazo.'
open(sys.argv[2], 'w', encoding='utf-8').write(text)
P
# Tesseract del sistema, si está (apt install tesseract-ocr tesseract-ocr-spa): sirve para probar el OCR, aunque no es la misma versión.
python3 -I - "$root/src/ThorPdf.Worker/TesseractNative.cs" "$work/worker/TesseractNative.cs" <<'P'
import re, sys
text = open(sys.argv[1], encoding='utf-8-sig').read()
text, a = re.subn(r'public static string DataFolder => [^;]*;', 'public static string DataFolder => "/usr/share/tesseract-ocr/5/tessdata";', text)
text, b = re.subn(r'public static bool IsAvailable => [^;]*;', 'public static bool IsAvailable => File.Exists("/usr/lib/x86_64-linux-gnu/libtesseract.so.5");', text)
text, c = re.subn(r'LoadLibraryExW\(Path[^;]*?\);', 'NativeLibrary.Load("/usr/lib/x86_64-linux-gnu/libtesseract.so.5");', text)
assert a == b == c == 1, 'TesseractNative.cs cambió: revise este reemplazo.'
open(sys.argv[2], 'w', encoding='utf-8').write(text)
P
cat > "$work/worker/SinWindows.cs" <<'C'
using ThorPdf.Core.Ipc;
namespace ThorPdf.Worker;
internal sealed partial class PdfEngine
{
    private sealed record DecodedFrame(int Width, int Height, byte[] Bgrx, double DpiX, double DpiY);
    public static byte[] CreatePdfFromImages(ImagesToPdfRequest request) => throw new NotSupportedException();
    private static List<DecodedFrame> DecodeFrames(byte[] data, int number)
    {
        var pixels = new byte[64 * 48 * 4];
        new Random(data.Length).NextBytes(pixels);
        return [new DecodedFrame(64, 48, pixels, 96, 96)];
    }
}
C
common='<TargetFramework>net10.0</TargetFramework><AllowUnsafeBlocks>true</AllowUnsafeBlocks><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><LangVersion>latest</LangVersion><NoWarn>CA1416;CS8981</NoWarn>'
src="$root/src/ThorPdf.Worker"
cat > "$work/worker/ThorPdf.Worker.csproj" <<X
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>$common<RootNamespace>ThorPdf.Worker</RootNamespace></PropertyGroup>
<ItemGroup><Compile Include="$src/*.cs" Exclude="$src/Program.cs;$src/PdfEngine.Images.cs;$src/QpdfNative.cs;$src/TesseractNative.cs" />
<ProjectReference Include="$root/src/ThorPdf.Core/ThorPdf.Core.csproj" /><InternalsVisibleTo Include="ThorPdf.Engine.Tests" /></ItemGroup></Project>
X
version() { grep -oP "Include=\"$1\" Version=\"\K[^\"]+" "$root/Directory.Packages.props"; }
tests="$root/tests/ThorPdf.Engine.Tests"
cat > "$work/pruebas/ThorPdf.Engine.Tests.csproj" <<X
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>$common<IsTestProject>true</IsTestProject></PropertyGroup>
<ItemGroup><Compile Include="$tests/*.cs" /><None Include="$tests/Lectores/*.pdf" LinkBase="Lectores" CopyToOutputDirectory="PreserveNewest" />
<None Include="$work/pdfium/lib/libpdfium.so" Link="libpdfium.dll.so" CopyToOutputDirectory="PreserveNewest" />
<PackageReference Include="Microsoft.NET.Test.Sdk" Version="$(version Microsoft.NET.Test.Sdk)" /><PackageReference Include="xunit" Version="$(version xunit)" />
<PackageReference Include="xunit.runner.visualstudio" Version="$(version xunit.runner.visualstudio)" /><ProjectReference Include="../worker/ThorPdf.Worker.csproj" /></ItemGroup></Project>
X
cd "$work/pruebas"
# Dos motores con formulario abiertos a la vez hacen caer PDFium al cerrarlos (en THOR hay uno por proceso): el aviso va al final, porque el
# resumen de dotnet cuenta solo las que alcanzaron a correr.
errors=$(dotnet build -v q 2>&1 | grep -E "error [A-Z]+[0-9]+" | sort -u || true)
if [ -n "$errors" ]; then echo "$errors"; exit 1; fi
if [ -n "${1:-}" ]; then filters=("$1"); else
  # En cuatro procesos a la vez, repartidos por clase: tarda la cuarta parte y PDFium no comparte nada entre ellos.
  mapfile -t classes < <(grep -hoP '^public (sealed )?(partial )?class \K\w+' "$tests"/*Tests*.cs | sort -u)
  filters=("" "" "" "")
  for i in "${!classes[@]}"; do filters[i%4]+="${filters[i%4]:+|}FullyQualifiedName~ThorPdf.Engine.Tests.${classes[i]}."; done
fi
rm -f "$work"/salida.*
for i in "${!filters[@]}"; do dotnet test --no-build --filter "${filters[i]}" > "$work/salida.$i" 2>&1 & done
wait
cat "$work"/salida.* | grep -v ' warning '
if grep -q 'Test host process crashed' "$work"/salida.*; then echo "CAYÓ EL PROCESO DE PRUEBAS: el recuento de arriba está incompleto."; fi
! grep -qE '^Failed!|crashed|error MSB' "$work"/salida.*
