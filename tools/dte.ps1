# Dot-source, then: $dte = Get-Dte 22040
Add-Type @'
using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
public static class RotHelper {
    [DllImport("ole32.dll")] static extern int GetRunningObjectTable(int reserved, out IRunningObjectTable rot);
    [DllImport("ole32.dll")] static extern int CreateBindCtx(int reserved, out IBindCtx ctx);

    // Finds the DTE object of one specific devenv process ("!VisualStudio.DTE.<ver>:<pid>").
    public static object GetDte(int processId) {
        IRunningObjectTable rot; IBindCtx ctx;
        GetRunningObjectTable(0, out rot);
        CreateBindCtx(0, out ctx);
        IEnumMoniker monikers; rot.EnumRunning(out monikers);
        var one = new IMoniker[1];
        string suffix = ":" + processId;
        while (monikers.Next(1, one, IntPtr.Zero) == 0) {
            string name; one[0].GetDisplayName(ctx, null, out name);
            if (name.StartsWith("!VisualStudio.DTE.") && name.EndsWith(suffix)) {
                object dte; rot.GetObject(one[0], out dte);
                return dte;
            }
        }
        return null;
    }
}
'@

function Get-Dte([int]$ProcessId) {
    $dte = [RotHelper]::GetDte($ProcessId)
    if (-not $dte) { throw "No DTE registered for process $ProcessId" }
    $dte
}
