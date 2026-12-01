using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DeckMate.MetaTagUpdater;

/// <summary>Suspends/resumes the beet.exe child process for the Pause button — .NET has no managed API
/// for this, so it calls the same undocumented-but-stable ntdll entry points Task Manager and Process
/// Explorer use.</summary>
public static class ProcessSuspender
{
    [DllImport("ntdll.dll")]
    private static extern uint NtSuspendProcess(IntPtr processHandle);

    [DllImport("ntdll.dll")]
    private static extern uint NtResumeProcess(IntPtr processHandle);

    public static void Suspend(Process process)
    {
        try { if (!process.HasExited) NtSuspendProcess(process.Handle); }
        catch { /* best-effort — process may have exited between the check and the call */ }
    }

    public static void Resume(Process process)
    {
        try { if (!process.HasExited) NtResumeProcess(process.Handle); }
        catch { /* best-effort */ }
    }
}
