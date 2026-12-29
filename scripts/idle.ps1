# Shared by the UI and measurement scripts: launches a synthetic demo only while nobody is using
# the PC, because a new window takes keyboard focus.
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class Idle {
    [StructLayout(LayoutKind.Sequential)] struct Info { public uint Size, Time; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref Info i);
    [DllImport("kernel32.dll")] static extern uint GetTickCount();
    public static uint Milliseconds() { var i = new Info { Size = 8 }; GetLastInputInfo(ref i); return GetTickCount() - i.Time; }
}
"@
function Wait-Idle([int]$Seconds = 15, [int]$GiveUpAfterMinutes = 60) {
    $limit = (Get-Date).AddMinutes($GiveUpAfterMinutes)
    while ([Idle]::Milliseconds() -lt $Seconds * 1000) {
        if ((Get-Date) -gt $limit) { throw 'The PC stayed in use; try again later.' }
        Start-Sleep -Milliseconds 500
    }
}
