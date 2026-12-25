using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using LocalServer.Models;

namespace LocalServer.Services;

public sealed class PortService
{
    private const int AF_INET = 2;
    private const int AF_INET6 = 23;
    private const int TCP_TABLE_OWNER_PID_LISTENER = 3;

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(
        IntPtr pTcpTable,
        ref int dwOutBufLen,
        bool sort,
        int ipVersion,
        int tblClass,
        uint reserved = 0);

    [StructLayout(LayoutKind.Sequential)]
    private struct MIB_TCPROW_OWNER_PID
    {
        public uint state;
        public uint localAddr;
        public byte localPort1;
        public byte localPort2;
        public byte localPort3;
        public byte localPort4;
        public uint remoteAddr;
        public byte remotePort1;
        public byte remotePort2;
        public byte remotePort3;
        public byte remotePort4;
        public int owningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MIB_TCP6ROW_OWNER_PID
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] localAddr;
        public uint localScopeId;
        public byte localPort1;
        public byte localPort2;
        public byte localPort3;
        public byte localPort4;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] remoteAddr;
        public uint remoteScopeId;
        public byte remotePort1;
        public byte remotePort2;
        public byte remotePort3;
        public byte remotePort4;
        public uint state;
        public int owningPid;
    }

    public Dictionary<int, List<int>> GetListeningTcpPortOwners()
    {
        var map = new Dictionary<int, List<int>>();
        CollectTcpTable(map, AF_INET, isIpv6: false);
        CollectTcpTable(map, AF_INET6, isIpv6: true);
        return map;
    }

    private static void CollectTcpTable(Dictionary<int, List<int>> map, int addressFamily, bool isIpv6)
    {
        int bufferSize = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref bufferSize, true, addressFamily, TCP_TABLE_OWNER_PID_LISTENER);
        if (bufferSize <= 0)
            return;

        IntPtr buffer = Marshal.AllocHGlobal(bufferSize);
        try
        {
            uint ret = GetExtendedTcpTable(buffer, ref bufferSize, true, addressFamily, TCP_TABLE_OWNER_PID_LISTENER);
            if (ret != 0)
                return;

            int rowCount = Marshal.ReadInt32(buffer);
            IntPtr rowPtr = IntPtr.Add(buffer, 4);
            int rowSize = isIpv6 ? Marshal.SizeOf<MIB_TCP6ROW_OWNER_PID>() : Marshal.SizeOf<MIB_TCPROW_OWNER_PID>();

            for (int i = 0; i < rowCount; i++)
            {
                int port;
                int pid;
                if (isIpv6)
                {
                    var row = Marshal.PtrToStructure<MIB_TCP6ROW_OWNER_PID>(rowPtr);
                    port = (row.localPort1 << 8) + row.localPort2;
                    pid = row.owningPid;
                }
                else
                {
                    var row = Marshal.PtrToStructure<MIB_TCPROW_OWNER_PID>(rowPtr);
                    port = (row.localPort1 << 8) + row.localPort2;
                    pid = row.owningPid;
                }

                if (!map.TryGetValue(port, out var pids))
                {
                    pids = new List<int>();
                    map[port] = pids;
                }
                if (!pids.Contains(pid))
                    pids.Add(pid);

                rowPtr = IntPtr.Add(rowPtr, rowSize);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public PortConflictInfo? CheckPortConflict(string serviceName, int port, string expectedExecutableDir, int[] fallbackCandidates)
    {
        var owners = GetListeningTcpPortOwners();
        if (!owners.TryGetValue(port, out var pids) || pids.Count == 0)
            return null;

        string normalizedExpected = Path.GetFullPath(expectedExecutableDir).TrimEnd('\\') + "\\";

        foreach (int pid in pids)
        {
            if (pid == 0 || pid == 4)
            {
                return new PortConflictInfo
                {
                    ServiceName = serviceName,
                    Port = port,
                    Pid = pid,
                    ProcessName = pid == 4 ? "System (HTTP.sys / IIS / WinRM)" : "System Idle",
                    ProcessPath = "NT Kernel & System",
                    SuggestedPort = FindFreePort(fallbackCandidates, owners),
                    Reason = $"Port {port} is reserved or held by Windows System (PID {pid}), typically IIS, Web Deployment Service, or SQL Server Reporting Services."
                };
            }

            try
            {
                using var proc = Process.GetProcessById(pid);
                string procName = proc.ProcessName;
                string procPath = string.Empty;
                try { procPath = proc.MainModule?.FileName ?? string.Empty; } catch { }

                if (!string.IsNullOrEmpty(procPath) &&
                    procPath.StartsWith(normalizedExpected, StringComparison.OrdinalIgnoreCase))
                {
                    continue; // Owned by our own bundled server binary.
                }

                return new PortConflictInfo
                {
                    ServiceName = serviceName,
                    Port = port,
                    Pid = pid,
                    ProcessName = procName,
                    ProcessPath = string.IsNullOrEmpty(procPath) ? "Protected / Elevated Process" : procPath,
                    SuggestedPort = FindFreePort(fallbackCandidates, owners),
                    Reason = $"Port {port} is already in use by '{procName}' (PID {pid})."
                };
            }
            catch
            {
                return new PortConflictInfo
                {
                    ServiceName = serviceName,
                    Port = port,
                    Pid = pid,
                    ProcessName = "Protected System/Service Process",
                    ProcessPath = string.Empty,
                    SuggestedPort = FindFreePort(fallbackCandidates, owners),
                    Reason = $"Port {port} is occupied by process PID {pid}."
                };
            }
        }

        return null;
    }

    public bool IsPortFree(int port)
    {
        var listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
        return listeners.All(ep => ep.Port != port);
    }

    public int FindFreePort(int[] candidates, Dictionary<int, List<int>>? existingMap = null)
    {
        existingMap ??= GetListeningTcpPortOwners();
        foreach (int c in candidates)
        {
            if (!existingMap.ContainsKey(c) && IsPortFree(c))
                return c;
        }
        for (int p = 8000; p < 9000; p++)
        {
            if (!existingMap.ContainsKey(p) && IsPortFree(p))
                return p;
        }
        return 8088;
    }
}
