param([switch]$Once, [ValidateRange(100,2000)][int]$PollIntervalMs = 200)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
Add-Type -AssemblyName Accessibility
Add-Type -AssemblyName System.Windows.Forms
Add-Type -Path (Join-Path $PSScriptRoot 'audio-session.cs')
. (Join-Path $PSScriptRoot 'media-session.ps1')
Add-Type -ReferencedAssemblies Accessibility -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Accessibility;

public class SodaNode {
    public int parent, role;
    public string name, value;
}
public class SodaReader {
    delegate bool EnumProc(IntPtr hwnd, IntPtr param);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr param);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int length);
    [DllImport("oleacc.dll")] static extern int AccessibleObjectFromWindow(IntPtr hwnd, uint id, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object obj);

    static void Walk(IAccessible obj, int child, int parent, int depth, List<SodaNode> nodes) {
        if (depth > 45 || nodes.Count >= 4000) return;
        try {
            int role = Convert.ToInt32(obj.get_accRole(child));
            string name = obj.get_accName(child) ?? "";
            string value = "";
            if (role == 30) {
                string url = obj.get_accValue(child) ?? "";
                int hash = url.IndexOf('#');
                if (hash >= 0) value = url.Substring(hash);
            } else if (role == 51 || role == 42) {
                value = obj.get_accValue(child) ?? "";
            }
            int index = nodes.Count;
            nodes.Add(new SodaNode { parent=parent, role=role, name=name, value=value });
            if (child != 0) return;
            int count = Math.Min(obj.accChildCount, 1000);
            for (int i=1; i<=count; i++) {
                object childObject = null;
                try {
                    childObject = obj.get_accChild(i);
                    var next = childObject as IAccessible;
                    if (next != null) Walk(next, 0, index, depth+1, nodes);
                    else Walk(obj, i, index, depth+1, nodes);
                } catch (COMException) {} catch (InvalidCastException) {}
                finally {
                    if (childObject != null && Marshal.IsComObject(childObject)) Marshal.ReleaseComObject(childObject);
                }
            }
        } catch (COMException) {} catch (InvalidCastException) {}
    }
    public static List<SodaNode> Read() {
        var ids = new HashSet<uint>();
        foreach (var process in Process.GetProcessesByName("SodaMusic")) {
            using (process) ids.Add((uint)process.Id);
        }
        var result = new List<SodaNode>();
        EnumWindows(delegate(IntPtr hwnd, IntPtr param) {
            uint pid; GetWindowThreadProcessId(hwnd, out pid);
            if (!ids.Contains(pid)) return true;
            var title = new StringBuilder(512); GetWindowText(hwnd, title, 512);
            if (title.ToString() != "\u6c7d\u6c34\u97f3\u4e50") return true;
            Guid iid = new Guid("618736e0-3c3d-11cf-810c-00aa00389b71"); object obj;
            if (AccessibleObjectFromWindow(hwnd, 0xfffffffc, ref iid, out obj) == 0) {
                try {
                    var accessible = obj as IAccessible;
                    if (accessible != null) Walk(accessible, 0, -1, 0, result);
                } finally {
                    if (obj != null && Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj);
                }
            }
            return true;
        }, IntPtr.Zero);
        return result;
    }
}
'@
$nodes = @()
$audio = $null
$nextSlowSample = 0
do {
    $cycle = [Diagnostics.Stopwatch]::StartNew()
    try {
        $media = Get-SodaMediaSession
        $nowMs = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
        if ($nowMs -ge $nextSlowSample) {
            if (-not $media.available) { $nodes = @([SodaReader]::Read()) }
            $audio = [QishuiPresence.AudioSessions]::Read()
            $nextSlowSample = $nowMs + 2000
        }
        ConvertTo-Json -InputObject @{ nodes=$nodes; audio=$audio; media=$media; sampledAt=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() } -Depth 5 -Compress
    } catch {
        ConvertTo-Json -InputObject @{ nodes=@(); error=$_.Exception.Message } -Compress
    }
    if (-not $Once) {
        # Chromium delivers accessibility tree updates through the Windows
        # message queue. Keep pumping it while waiting between samples.
        while ($cycle.ElapsedMilliseconds -lt $PollIntervalMs) {
            [System.Windows.Forms.Application]::DoEvents()
            $remainingMs = $PollIntervalMs - $cycle.ElapsedMilliseconds
            if ($remainingMs -gt 0) { Start-Sleep -Milliseconds ([Math]::Min(20, $remainingMs)) }
        }
    }
} while (-not $Once)
