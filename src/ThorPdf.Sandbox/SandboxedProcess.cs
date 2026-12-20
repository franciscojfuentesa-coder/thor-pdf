using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using static ThorPdf.Sandbox.NativeMethods;

namespace ThorPdf.Sandbox;

public sealed class SandboxOptions
{
    /// <summary>Nombre del perfil AppContainer. Uno por tipo de motor.</summary>
    public string ContainerName { get; init; } = "ThorPdf.Worker.Render";

    /// <summary>Lanzar en AppContainer. Solo se desactiva con la variable de desarrollo THORPDF_UNSAFE_NO_APPCONTAINER=1.</summary>
    public bool UseAppContainer { get; init; } = true;

    /// <summary>Less Privileged AppContainer (LPAC). Experimental en la alfa: desactivado por defecto.</summary>
    public bool LessPrivileged { get; init; }

    /// <summary>Fijar mitigaciones al crear el proceso. Solo se desactiva en el diagnóstico del panel Seguridad.</summary>
    public bool CreationMitigations { get; init; } = true;

    /// <summary>Job Object con límites. Solo se desactiva en el diagnóstico.</summary>
    public bool UseJob { get; init; } = true;

    /// <summary>Prohibir procesos hijo. Solo se desactiva en el diagnóstico.</summary>
    public bool RestrictChildProcesses { get; init; } = true;

    public long MemoryLimitBytes { get; init; } = 2L * 1024 * 1024 * 1024;
}

/// <summary>
/// Proceso trabajador aislado: AppContainer sin capacidades (sin red), Job Object con
/// límites, sin procesos hijo, mitigaciones fijadas al crear el proceso y comunicación
/// solo por tuberías anónimas heredadas explícitamente (no hay nombre que otro proceso pueda abrir).
/// </summary>
public sealed class SandboxedProcess : IDisposable
{
    private readonly AnonymousPipeServerStream _toWorker;
    private readonly AnonymousPipeServerStream _fromWorker;
    private IntPtr _process;
    private IntPtr _job;
    private bool _disposed;

    public Stream ToWorker => _toWorker;
    public Stream FromWorker => _fromWorker;
    public int ProcessId { get; }
    public bool IsAppContainer { get; }
    public IReadOnlyList<string> Notes { get; }

    private SandboxedProcess(AnonymousPipeServerStream toWorker, AnonymousPipeServerStream fromWorker,
        PROCESS_INFORMATION pi, IntPtr job, bool appContainer, List<string> notes)
    {
        _toWorker = toWorker;
        _fromWorker = fromWorker;
        _process = pi.hProcess;
        _job = job;
        ProcessId = pi.dwProcessId;
        IsAppContainer = appContainer;
        Notes = notes;
    }

    public static SandboxedProcess Start(string workerExe, IReadOnlyList<string> extraArgs, SandboxOptions options)
    {
        ArgumentNullException.ThrowIfNull(workerExe);
        ArgumentNullException.ThrowIfNull(extraArgs);
        ArgumentNullException.ThrowIfNull(options);
        if (!Path.IsPathFullyQualified(workerExe) || !File.Exists(workerExe))
        {
            throw new FileNotFoundException("No se encontró el motor de render.", workerExe);
        }

        var notes = new List<string>();
        string appDir = Path.GetDirectoryName(workerExe)!;
        IntPtr sid = IntPtr.Zero;
        var toWorker = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
        var fromWorker = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
        IntPtr job = IntPtr.Zero;

        try
        {
            if (options.UseAppContainer)
            {
                sid = GetOrCreateAppContainerSid(options.ContainerName);
                EnsureDirectoryAccess(appDir, sid, notes);
                notes.Add($"AppContainer \"{options.ContainerName}\" sin capacidades (sin acceso a red).");
                if (options.LessPrivileged) notes.Add("Less Privileged AppContainer (LPAC) activado.");
            }
            else
            {
                notes.Add("ADVERTENCIA: AppContainer desactivado por variable de desarrollo. El motor NO está aislado del sistema de archivos ni de la red.");
            }

            var cmd = new StringBuilder();
            cmd.Append(Quote(workerExe))
               .Append(" --in ").Append(toWorker.GetClientHandleAsString())
               .Append(" --out ").Append(fromWorker.GetClientHandleAsString());
            foreach (var a in extraArgs) cmd.Append(' ').Append(Quote(a));

            IntPtr[] inherit = [toWorker.ClientSafePipeHandle.DangerousGetHandle(), fromWorker.ClientSafePipeHandle.DangerousGetHandle()];

            PROCESS_INFORMATION pi;
            if (!TryCreate(workerExe, cmd, appDir, inherit, sid, options, withMitigations: options.CreationMitigations, out pi, out int error))
            {
                if (options.CreationMitigations && error is 50 or 87) // ERROR_NOT_SUPPORTED / ERROR_INVALID_PARAMETER: alguna mitigación no admitida.
                {
                    notes.Add($"Mitigaciones de creación rechazadas por el sistema (error {error}); se aplican solo las del propio trabajador.");
                    if (!TryCreate(workerExe, cmd, appDir, inherit, sid, options, withMitigations: false, out pi, out error))
                    {
                        throw new Win32Exception(error, "No se pudo iniciar el motor aislado.");
                    }
                }
                else
                {
                    throw new Win32Exception(error, "No se pudo iniciar el motor aislado.");
                }
            }
            else if (options.CreationMitigations)
            {
                notes.Add("Mitigaciones fijadas al crear el proceso: ASLR alta entropía, terminación ante corrupción de heap, sin puntos de extensión, sin fuentes no del sistema ni imágenes remotas.");
            }
            if (options.RestrictChildProcesses) notes.Add("Creación de procesos hijo prohibida.");

            try
            {
                if (options.UseJob)
                {
                    job = CreateLimitedJob(options.MemoryLimitBytes);
                    if (!AssignProcessToJobObject(job, pi.hProcess))
                    {
                        throw new Win32Exception(Marshal.GetLastPInvokeError(), "No se pudo asignar el motor al Job Object.");
                    }
                    notes.Add($"Job Object: 1 proceso, memoria máxima {options.MemoryLimitBytes / (1024 * 1024)} MiB, sin acceso a escritorio ni portapapeles, se termina al cerrar THOR PDF.");
                }
                else
                {
                    notes.Add("ADVERTENCIA: sin Job Object (solo diagnóstico).");
                }
                if (ResumeThread(pi.hThread) == uint.MaxValue)
                {
                    throw new Win32Exception(Marshal.GetLastPInvokeError(), "No se pudo reanudar el motor.");
                }
            }
            catch
            {
                TerminateProcess(pi.hProcess, 1);
                CloseHandle(pi.hProcess);
                throw;
            }
            finally
            {
                CloseHandle(pi.hThread);
            }

            toWorker.DisposeLocalCopyOfClientHandle();
            fromWorker.DisposeLocalCopyOfClientHandle();
            return new SandboxedProcess(toWorker, fromWorker, pi, job, options.UseAppContainer, notes);
        }
        catch
        {
            if (job != IntPtr.Zero) CloseHandle(job);
            toWorker.Dispose();
            fromWorker.Dispose();
            throw;
        }
        finally
        {
            if (sid != IntPtr.Zero) FreeSid(sid);
        }
    }

    /// <summary>
    /// Entrega al motor un identificador de SOLO LECTURA de un archivo que la ventana ya abrió, para que lo lea del
    /// disco por partes. El motor no gana acceso a ningún otro archivo ni puede abrir rutas: solo recibe este
    /// identificador, válido en su proceso. Devuelve su valor en el proceso del motor.
    /// </summary>
    public long ShareReadOnly(Microsoft.Win32.SafeHandles.SafeFileHandle file)
    {
        ArgumentNullException.ThrowIfNull(file);
        ObjectDisposedException.ThrowIf(_disposed || _process == IntPtr.Zero, this);
        if (!DuplicateHandle(GetCurrentProcess(), file, _process, out IntPtr target, GENERIC_READ, false, 0))
        {
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "No se pudo entregar el archivo al motor.");
        }
        return target.ToInt64();
    }

    /// <summary>
    /// Espera a que el proceso termine (hasta el tiempo indicado) y devuelve su código de salida,
    /// o null si sigue en ejecución. Sirve para diagnosticar un motor que se cerró al iniciar.
    /// </summary>
    public uint? TryGetExitCode(int waitMilliseconds)
    {
        if (_process == IntPtr.Zero) return null;
        WaitForSingleObject(_process, (uint)Math.Max(0, waitMilliseconds));
        return GetExitCodeProcess(_process, out uint code) && code != STILL_ACTIVE ? code : null;
    }

    /// <summary>Traduce los códigos de salida más habituales a una explicación.</summary>
    public static string DescribeExitCode(uint code) => code switch
    {
        0 => "0 (salida normal)",
        2 => "2 (argumentos inválidos)",
        3 => "3 (protocolo inválido)",
        0xC0000022 => "0xC0000022 (acceso denegado: el contenedor no puede leer los archivos de la aplicación)",
        0xC0000135 => "0xC0000135 (no se encontró una DLL)",
        0xC0000142 => "0xC0000142 (falló la inicialización de una DLL)",
        0xC0000005 => "0xC0000005 (violación de acceso)",
        0xC0000409 => "0xC0000409 (terminación rápida por comprobación de seguridad)",
        0xC0000602 => "0xC0000602 (terminación rápida)",
        0xC0000008 => "0xC0000008 (handle inválido)",
        0xC0000374 => "0xC0000374 (corrupción del heap)",
        0xC0000417 => "0xC0000417 (parámetro inválido en el runtime de C)",
        0xE0434352 => "0xE0434352 (excepción .NET no controlada)",
        0x80131506 => "0x80131506 (error interno del runtime .NET)",
        _ => $"0x{code:X8}",
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _toWorker.Dispose(); } catch (IOException) { }
        try { _fromWorker.Dispose(); } catch (IOException) { }
        if (_job != IntPtr.Zero)
        {
            TerminateJobObject(_job, 0);
            CloseHandle(_job);
            _job = IntPtr.Zero;
        }
        if (_process != IntPtr.Zero)
        {
            CloseHandle(_process);
            _process = IntPtr.Zero;
        }
    }

    private static bool TryCreate(string exe, StringBuilder cmd, string cwd, IntPtr[] inherit, IntPtr sid,
        SandboxOptions options, bool withMitigations, out PROCESS_INFORMATION pi, out int error)
    {
        var allocations = new List<IntPtr>();
        IntPtr Alloc(int size)
        {
            IntPtr p = Marshal.AllocHGlobal(size);
            allocations.Add(p);
            return p;
        }

        int count = 1 + (options.RestrictChildProcesses ? 1 : 0) + (withMitigations ? 1 : 0) + (sid != IntPtr.Zero ? 1 : 0) + (sid != IntPtr.Zero && options.LessPrivileged ? 1 : 0);
        IntPtr size = IntPtr.Zero;
        InitializeProcThreadAttributeList(IntPtr.Zero, count, 0, ref size);
        IntPtr list = Alloc((int)size);
        bool listInitialized = false;
        try
        {
            if (!InitializeProcThreadAttributeList(list, count, 0, ref size)) return Fail(out pi, out error);
            listInitialized = true;

            // 1. Solo estos dos handles se heredan.
            IntPtr handles = Alloc(IntPtr.Size * inherit.Length);
            Marshal.Copy(inherit, 0, handles, inherit.Length);
            if (!UpdateProcThreadAttribute(list, 0, PROC_THREAD_ATTRIBUTE_HANDLE_LIST, handles, IntPtr.Size * inherit.Length, IntPtr.Zero, IntPtr.Zero))
                return Fail(out pi, out error);

            // 2. Sin procesos hijo.
            if (options.RestrictChildProcesses)
            {
                IntPtr child = Alloc(sizeof(uint));
                Marshal.WriteInt32(child, (int)PROCESS_CREATION_CHILD_PROCESS_RESTRICTED);
                if (!UpdateProcThreadAttribute(list, 0, PROC_THREAD_ATTRIBUTE_CHILD_PROCESS_POLICY, child, sizeof(uint), IntPtr.Zero, IntPtr.Zero))
                    return Fail(out pi, out error);
            }

            // 3. Mitigaciones fijadas antes de que corra la primera instrucción.
            if (withMitigations)
            {
                ulong policy = MITIGATION_HEAP_TERMINATE_ALWAYS_ON | MITIGATION_BOTTOM_UP_ASLR_ALWAYS_ON |
                               MITIGATION_HIGH_ENTROPY_ASLR_ALWAYS_ON |
                               MITIGATION_EXTENSION_POINT_DISABLE_ALWAYS_ON | MITIGATION_FONT_DISABLE_ALWAYS_ON |
                               MITIGATION_IMAGE_LOAD_NO_REMOTE_ALWAYS_ON | MITIGATION_IMAGE_LOAD_NO_LOW_LABEL_ALWAYS_ON;
                IntPtr mit = Alloc(sizeof(ulong));
                Marshal.WriteInt64(mit, unchecked((long)policy));
                if (!UpdateProcThreadAttribute(list, 0, PROC_THREAD_ATTRIBUTE_MITIGATION_POLICY, mit, sizeof(ulong), IntPtr.Zero, IntPtr.Zero))
                    return Fail(out pi, out error);
            }

            // 4. AppContainer sin capacidades.
            if (sid != IntPtr.Zero)
            {
                var caps = new SECURITY_CAPABILITIES { AppContainerSid = sid, Capabilities = IntPtr.Zero, CapabilityCount = 0 };
                IntPtr capsPtr = Alloc(Marshal.SizeOf<SECURITY_CAPABILITIES>());
                Marshal.StructureToPtr(caps, capsPtr, false);
                if (!UpdateProcThreadAttribute(list, 0, PROC_THREAD_ATTRIBUTE_SECURITY_CAPABILITIES, capsPtr, Marshal.SizeOf<SECURITY_CAPABILITIES>(), IntPtr.Zero, IntPtr.Zero))
                    return Fail(out pi, out error);

                if (options.LessPrivileged)
                {
                    IntPtr lpac = Alloc(sizeof(uint));
                    Marshal.WriteInt32(lpac, (int)PROCESS_CREATION_ALL_APPLICATION_PACKAGES_OPT_OUT);
                    if (!UpdateProcThreadAttribute(list, 0, PROC_THREAD_ATTRIBUTE_ALL_APPLICATION_PACKAGES_POLICY, lpac, sizeof(uint), IntPtr.Zero, IntPtr.Zero))
                        return Fail(out pi, out error);
                }
            }

            var si = new STARTUPINFOEX { lpAttributeList = list };
            si.StartupInfo.cb = Marshal.SizeOf<STARTUPINFOEX>();
            uint flags = EXTENDED_STARTUPINFO_PRESENT | DETACHED_PROCESS | CREATE_SUSPENDED;
            if (!CreateProcess(exe, cmd, IntPtr.Zero, IntPtr.Zero, true, flags, IntPtr.Zero, cwd, ref si, out pi))
            {
                error = Marshal.GetLastPInvokeError();
                return false;
            }
            error = 0;
            return true;
        }
        finally
        {
            if (listInitialized) DeleteProcThreadAttributeList(list);
            foreach (var p in allocations) Marshal.FreeHGlobal(p);
        }
    }

    private static bool Fail(out PROCESS_INFORMATION pi, out int error)
    {
        error = Marshal.GetLastPInvokeError();
        pi = default;
        return false;
    }

    private static readonly object s_profileLock = new();
    private static readonly HashSet<string> s_profileReady = new(StringComparer.Ordinal);

    /// <summary>
    /// SID del AppContainer (lo libera quien llama, con FreeSid). El perfil se crea una sola vez: al abrir varios
    /// documentos a la vez, varias llamadas simultáneas a CreateAppContainerProfile pueden tardar mucho o fallar con
    /// E_UNEXPECTED. Por eso las llamadas se serializan, y si el perfil ya existe de una ejecución anterior solo se
    /// deriva el SID (rápido) sin volver a crearlo.
    /// </summary>
    private static IntPtr GetOrCreateAppContainerSid(string name)
    {
        lock (s_profileLock)
        {
            int hr = DeriveAppContainerSidFromAppContainerName(name, out IntPtr sid);
            if (hr >= 0 && (s_profileReady.Contains(name) || ProfileExists(sid)))
            {
                s_profileReady.Add(name);
                return sid;
            }
            if (sid != IntPtr.Zero) { FreeSid(sid); sid = IntPtr.Zero; }

            for (int attempt = 0; ; attempt++)
            {
                hr = CreateAppContainerProfile(name, "THOR PDF - motor aislado",
                    "Perfil de aislamiento de los motores documentales de THOR PDF", IntPtr.Zero, 0, out sid);
                if (hr == HRESULT_ALREADY_EXISTS) hr = DeriveAppContainerSidFromAppContainerName(name, out sid);
                if (hr >= 0 || attempt == 2) break;
                Thread.Sleep(300 * (attempt + 1)); // fallo transitorio del servicio de perfiles: se reintenta
            }
            Marshal.ThrowExceptionForHR(hr);
            s_profileReady.Add(name);
            return sid;
        }
    }

    private static bool ProfileExists(IntPtr sid)
    {
        if (sid == IntPtr.Zero) return false;
        string text;
        try { text = new SecurityIdentifier(sid).Value; }
        catch (ArgumentException) { return false; }
        if (GetAppContainerFolderPath(text, out IntPtr path) < 0) return false;
        if (path != IntPtr.Zero) Marshal.FreeCoTaskMem(path);
        return true;
    }

    /// <summary>
    /// Concede lectura y ejecución sobre la carpeta de la aplicación al SID del contenedor,
    /// que de otro modo no podría cargar sus propias DLL. No concede escritura.
    /// En instalaciones bajo Program Files ya existe el permiso para ALL APPLICATION PACKAGES.
    /// </summary>
    private static void EnsureDirectoryAccess(string directory, IntPtr sid, List<string> notes)
    {
        var container = new SecurityIdentifier(sid);
        var dir = new DirectoryInfo(directory);

        int changed = 0;
        try
        {
            // Comprobación rápida: si el propio motor ya es legible por el contenedor, no hay nada que hacer.
            // Dentro de un paquete MSIX (WindowsApps) puede no permitirse ni leer los permisos: se cae al catch.
            string probe = Path.Combine(directory, "ThorPdf.Worker.exe");
            if (File.Exists(probe) && HasReadExecute(new FileInfo(probe).GetAccessControl(AccessControlSections.Access), container))
            {
                return;
            }

            var dirAcl = dir.GetAccessControl(AccessControlSections.Access);
            if (!HasReadExecute(dirAcl, container))
            {
                dirAcl.AddAccessRule(new FileSystemAccessRule(container, FileSystemRights.ReadAndExecute,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                dir.SetAccessControl(dirAcl);
                changed++;
            }

            // La regla heredable no siempre llega a los archivos ya existentes: se aplica a cada uno.
            foreach (var file in dir.EnumerateFiles("*", SearchOption.AllDirectories))
            {
                var acl = file.GetAccessControl(AccessControlSections.Access);
                if (HasReadExecute(acl, container)) continue;
                acl.AddAccessRule(new FileSystemAccessRule(container, FileSystemRights.ReadAndExecute, AccessControlType.Allow));
                file.SetAccessControl(acl);
                changed++;
            }
            notes.Add($"Permiso de solo lectura concedido al contenedor en la carpeta de la aplicación ({changed} elementos).");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException or PrivilegeNotHeldException or IOException)
        {
            // Carpeta protegida (Program Files, paquete MSIX): Windows ya concede lectura a ALL APPLICATION PACKAGES.
            notes.Add("Carpeta de la aplicación protegida (instalada): se usa el permiso de lectura de ALL APPLICATION PACKAGES.");
        }
    }

    private static bool HasReadExecute(FileSystemSecurity acl, SecurityIdentifier sid)
    {
        foreach (FileSystemAccessRule rule in acl.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (rule.AccessControlType == AccessControlType.Allow && rule.IdentityReference.Equals(sid) &&
                (rule.FileSystemRights & FileSystemRights.ReadAndExecute) == FileSystemRights.ReadAndExecute)
            {
                return true;
            }
        }
        return false;
    }

    private static IntPtr CreateLimitedJob(long memoryLimit)
    {
        IntPtr job = CreateJobObject(IntPtr.Zero, null);
        if (job == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastPInvokeError(), "No se pudo crear el Job Object.");

        try
        {
            var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_ACTIVE_PROCESS | JOB_OBJECT_LIMIT_PROCESS_MEMORY |
                                                   JOB_OBJECT_LIMIT_DIE_ON_UNHANDLED_EXCEPTION | JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
            info.BasicLimitInformation.ActiveProcessLimit = 1;
            info.ProcessMemoryLimit = (UIntPtr)(ulong)memoryLimit;
            SetJobInfo(job, JobObjectExtendedLimitInformation, info);
            SetJobInfo(job, JobObjectBasicUIRestrictions, new JOBOBJECT_BASIC_UI_RESTRICTIONS { UIRestrictionsClass = JOB_OBJECT_UILIMIT_ALL });
            return job;
        }
        catch
        {
            CloseHandle(job);
            throw;
        }
    }

    private static void SetJobInfo<T>(IntPtr job, int infoClass, T value) where T : struct
    {
        int size = Marshal.SizeOf<T>();
        IntPtr p = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(value, p, false);
            if (!SetInformationJobObject(job, infoClass, p, (uint)size))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "No se pudieron fijar los límites del Job Object.");
            }
        }
        finally
        {
            Marshal.FreeHGlobal(p);
        }
    }

    private static string Quote(string arg) =>
        arg.Length > 0 && arg.IndexOfAny([' ', '\t', '"']) < 0 ? arg : "\"" + arg.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
