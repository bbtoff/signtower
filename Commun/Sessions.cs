using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace SignTower;

/// <summary>Session Windows ouverte sur ce PC. User est vide devant l'écran de connexion.</summary>
record WinSession(int Id, bool Active, string User);

/// <summary>Depuis un service Windows, ouvre un programme sur le bureau d'une session. Windows ne le fait pas de lui-même.</summary>
static class Sessions
{
    public static int Console => (int)WTSGetActiveConsoleSessionId();

    /// <summary>Sessions affichées en ce moment : celle du PC, et les bureaux à distance connectés.</summary>
    public static List<WinSession> All()
    {
        var list = new List<WinSession>();
        if (!WTSEnumerateSessions(0, 0, 1, out var p, out var n)) return list;
        try
        {
            for (var i = 0; i < n; i++)
            {
                var s = Marshal.PtrToStructure<WTS_SESSION_INFO>(p + i * Marshal.SizeOf<WTS_SESSION_INFO>());
                if (s.Id != 0 && s.State is 0 or 1) list.Add(new(s.Id, s.State == 0, UserOf(s.Id)));
            }
        }
        finally { WTSFreeMemory(p); }
        return list;
    }

    static string UserOf(int id)
    {
        if (!WTSQuerySessionInformation(0, id, 5, out var p, out _)) return "";
        try { return Marshal.PtrToStringUni(p) ?? ""; } finally { WTSFreeMemory(p); }
    }

    public static SecurityIdentifier? Sid(int session)
    {
        if (!WTSQueryUserToken(session, out var t)) return null;
        try { using var who = new WindowsIdentity(t); return who.User; } finally { CloseHandle(t); }
    }

    /// <summary>Sur le bureau de la personne connectée, avec ses droits à elle.</summary>
    public static int StartAsUser(int session, string exe, string args)
    {
        if (!WTSQueryUserToken(session, out var token)) throw new Win32Exception();
        try { return Start(token, "winsta0\\default", exe, args); } finally { CloseHandle(token); }
    }

    /// <summary>
    /// Devant l'écran de connexion. Windows n'y accepte que le compte système : le programme est donc lancé sans aucun de ses privilèges,
    /// et n'offre ni saisie, ni fichier à ouvrir, ni lien.
    /// </summary>
    public static int StartOnLogin(int session, string exe, string args)
    {
        if (!OpenProcessToken(GetCurrentProcess(), 0xF01FF, out var mine)) throw new Win32Exception();
        nint copy = 0, bare = 0;
        try
        {
            if (!DuplicateTokenEx(mine, 0xF01FF, 0, 2, 1, out copy)) throw new Win32Exception();
            if (!SetTokenInformation(copy, 12, ref session, 4)) throw new Win32Exception();
            if (!CreateRestrictedToken(copy, 1, 0, 0, 0, 0, 0, 0, out bare)) throw new Win32Exception();
            return Start(bare, "winsta0\\winlogon", exe, args);
        }
        finally { CloseHandle(mine); if (copy != 0) CloseHandle(copy); if (bare != 0) CloseHandle(bare); }
    }

    static int Start(nint token, string desktop, string exe, string args)
    {
        CreateEnvironmentBlock(out var env, token, false);
        try
        {
            var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>(), lpDesktop = desktop };
            if (!CreateProcessAsUser(token, exe, $"\"{exe}\" {args}", 0, 0, false, env != 0 ? 0x400u : 0u, env, Path.GetDirectoryName(exe), ref si, out var pi)) throw new Win32Exception();
            CloseHandle(pi.hThread); CloseHandle(pi.hProcess);
            return pi.dwProcessId;
        }
        finally { if (env != 0) DestroyEnvironmentBlock(env); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct WTS_SESSION_INFO { public int Id; public nint Name; public int State; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO { public int cb; public string? lpReserved, lpDesktop, lpTitle; public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags; public short wShowWindow, cbReserved2; public nint lpReserved2, hStdInput, hStdOutput, hStdError; }
    [StructLayout(LayoutKind.Sequential)] struct PROCESS_INFORMATION { public nint hProcess, hThread; public int dwProcessId, dwThreadId; }
    [DllImport("kernel32.dll")] static extern uint WTSGetActiveConsoleSessionId();
    [DllImport("kernel32.dll")] static extern nint GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint h);
    [DllImport("wtsapi32.dll", EntryPoint = "WTSEnumerateSessionsW", SetLastError = true)] static extern bool WTSEnumerateSessions(nint server, int reserved, int version, out nint info, out int count);
    [DllImport("wtsapi32.dll", EntryPoint = "WTSQuerySessionInformationW", SetLastError = true)] static extern bool WTSQuerySessionInformation(nint server, int session, int what, out nint buffer, out int bytes);
    [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(nint p);
    [DllImport("wtsapi32.dll", SetLastError = true)] static extern bool WTSQueryUserToken(int session, out nint token);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool DuplicateTokenEx(nint token, uint access, nint attributes, int level, int type, out nint copy);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool SetTokenInformation(nint token, int what, ref int value, int size);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool CreateRestrictedToken(nint token, uint flags, int a, nint b, int c, nint d, int e, nint f, out nint restricted);
    [DllImport("advapi32.dll", EntryPoint = "CreateProcessAsUserW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcessAsUser(nint token, string app, string command, nint pa, nint ta, bool inherit, uint flags, nint env, string? folder, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
    [DllImport("userenv.dll")] static extern bool CreateEnvironmentBlock(out nint env, nint token, bool inherit);
    [DllImport("userenv.dll")] static extern bool DestroyEnvironmentBlock(nint env);
}
