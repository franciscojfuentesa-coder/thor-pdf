using System.IO.Pipes;
using ThorPdf.Core.Ipc;
using ThorPdf.Worker;

// Uso: ThorPdf.Worker.exe --in <handle> --out <handle> [--probe <carpeta>]
// Los handles son extremos de tuberías anónimas heredados del broker.

// --no-self-mitigations solo lo usa el diagnóstico del panel Seguridad.
var (applied, failed) = args.Contains("--no-self-mitigations")
    ? (Array.Empty<string>(), new[] { "Automitigaciones omitidas (modo diagnóstico)" })
    : Mitigations.Apply();

string? inHandle = null, outHandle = null, probe = null;
for (int i = 0; i + 1 < args.Length; i++)
{
    switch (args[i])
    {
        case "--in": inHandle = args[++i]; break;
        case "--out": outHandle = args[++i]; break;
        case "--probe": probe = args[++i]; break;
    }
}
if (inHandle is null || outHandle is null)
{
    return 2;
}

using var input = new AnonymousPipeClientStream(PipeDirection.In, inHandle);
using var output = new AnonymousPipeClientStream(PipeDirection.Out, outHandle);
return await EngineLoop.RunAsync(input, output, new WorkerHello(MessageCodec.ProtocolVersion, applied, failed),
    () => new SelfTestResult(SandboxSelfTest.Run(probe)));
