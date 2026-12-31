using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace XboxGamingBarHelper.Devices.Egpu
{
    /// <summary>
    /// Finds an external graphics card (USB4, Thunderbolt, OCuLink) and ejects or reconnects it
    /// through the Windows configuration manager. No state and no dependencies on the rest of
    /// the helper. Ejecting and connecting need administrator rights and can take several seconds.
    /// </summary>
    internal static class EgpuDevice
    {
        internal sealed class Info
        {
            public string InstanceId;
            public string Name;
            /// <summary>AMD's driver features (AFMF, Anti-Lag...) don't reach games on other makers' cards.</summary>
            public bool IsAmd;
            /// <summary>True while the driver runs. False once ejected, although still plugged in.</summary>
            public bool Running;
            /// <summary>Device Manager problem code: 47 after an eject, 22 when disabled.</summary>
            public uint Problem;
        }

        /// <summary>
        /// The external graphics card that is physically connected now, or null. A running one
        /// wins if there are several.
        /// </summary>
        public static Info Find()
        {
            Info best = null;
            foreach (string id in GetPresentDisplayAdapters())
            {
                // Virtual display adapters and the like aren't PCI devices.
                if (!id.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase)) continue;
                if (CM_Locate_DevNodeW(out uint node, id, 0) != CR_SUCCESS) continue;
                if (!IsRemovable(node)) continue;
                if (CM_Get_DevNode_Status(out uint status, out uint problem, node, 0) != CR_SUCCESS) continue;

                var info = new Info
                {
                    InstanceId = id,
                    Name = GetString(node, CM_DRP_FRIENDLYNAME) ?? GetString(node, CM_DRP_DEVICEDESC) ?? "eGPU",
                    IsAmd = id.IndexOf("VEN_1002", StringComparison.OrdinalIgnoreCase) >= 0,
                    Running = (status & DN_STARTED) != 0 && (status & DN_HAS_PROBLEM) == 0,
                    Problem = (status & DN_HAS_PROBLEM) != 0 ? problem : 0,
                };
                if (best == null || (info.Running && !best.Running)) best = info;
            }
            return best;
        }

        /// <summary>The external graphics card that is running now, or null.</summary>
        public static string FindRunningId()
        {
            var card = Find();
            return card?.Running == true ? card.InstanceId : null;
        }

        /// <summary>
        /// Same as "Safely Remove Hardware": Windows also ejects the card's audio device, and
        /// refuses if a program or driver won't let go.
        /// </summary>
        public static bool Eject(string instanceId, out string detail)
        {
            int result = CM_Locate_DevNodeW(out uint node, instanceId, 0);
            if (result != CR_SUCCESS) { detail = $"not found (CR {result})"; return false; }

            var vetoName = new StringBuilder(MAX_PATH);
            result = CM_Request_Device_EjectW(node, out int vetoType, vetoName, vetoName.Capacity, 0);
            if (result != CR_SUCCESS)
            {
                detail = $"refused (CR {result}, veto {vetoType} '{vetoName}')";
                return false;
            }

            bool stopped = WaitFor(instanceId, running: false, timeoutMs: 10000);
            detail = stopped ? "ejected" : "accepted, but the card is still running";
            return stopped;
        }

        /// <summary>
        /// Starts a card that was ejected or disabled but is still plugged in.
        /// </summary>
        public static bool Connect(string instanceId, out string detail)
        {
            int result = CM_Locate_DevNodeW(out uint node, instanceId, 0);
            if (result != CR_SUCCESS) { detail = $"not found (CR {result})"; return false; }

            if (CM_Get_DevNode_Status(out uint status, out uint problem, node, 0) == CR_SUCCESS
                && (status & DN_HAS_PROBLEM) != 0 && problem == CM_PROB_DISABLED)
            {
                detail = $"enable: CR {CM_Enable_DevNode(node, 0)}";
            }
            else
            {
                // An ejected card can't be started directly: enabling it or setting it up again
                // changes nothing (tried with an RTX 5070 Ti over USB4).
                detail = "restart port: " + RestartPort(instanceId);
            }

            bool running = WaitFor(instanceId, running: true, timeoutMs: 20000);
            detail += running ? " -> running" : " -> not running";
            return running;
        }

        /// <summary>
        /// Restarts the PCIe port that the card is plugged into, so Windows finds the card anew.
        /// Refuses if anything other than the card itself is behind that port.
        /// </summary>
        private static string RestartPort(string instanceId)
        {
            if (!TryGetOwnPort(instanceId, out uint port)) return "not a port of its own";
            // Not persistent: a restart of Windows undoes the disable if we never get to enable.
            int disable = CM_Disable_DevNode(port, CM_DISABLE_UI_NOT_OK);
            Thread.Sleep(500);
            int enable = CM_Enable_DevNode(port, 0);
            for (int i = 0; enable != CR_SUCCESS && i < 3; i++)
            {
                Thread.Sleep(1000);
                enable = CM_Enable_DevNode(port, 0);
            }
            return $"CR {disable}/{enable}";
        }

        /// <summary>
        /// The PCIe port right above the card, if only the card's own functions (graphics,
        /// audio, USB-C) are behind it. They share one PCI device number.
        /// </summary>
        internal static bool TryGetOwnPort(string instanceId, out uint port)
        {
            port = 0;
            if (CM_Locate_DevNodeW(out uint node, instanceId, 0) != CR_SUCCESS) return false;
            if (CM_Get_Parent(out uint parent, node, 0) != CR_SUCCESS) return false;
            if (GetId(parent)?.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase) != true) return false;
            if (!TryGetPciDeviceNumber(node, out uint own)) return false;

            for (int r = CM_Get_Child(out uint child, parent, 0); r == CR_SUCCESS; r = CM_Get_Sibling(out child, child, 0))
            {
                if (!TryGetPciDeviceNumber(child, out uint other) || other != own) return false;
            }
            port = parent;
            return true;
        }

        private static bool WaitFor(string instanceId, bool running, int timeoutMs)
        {
            for (int waited = 0; ; waited += 250)
            {
                bool isRunning = CM_Locate_DevNodeW(out uint node, instanceId, 0) == CR_SUCCESS
                    && CM_Get_DevNode_Status(out uint status, out _, node, 0) == CR_SUCCESS
                    && (status & DN_STARTED) != 0 && (status & DN_HAS_PROBLEM) == 0;
                if (isRunning == running) return true;
                if (waited >= timeoutMs) return false;
                Thread.Sleep(250);
            }
        }

        /// <summary>
        /// True for a card behind a hot-plug port. Windows marks it as removable, or expects it
        /// to be removed. Built-in graphics have neither.
        /// </summary>
        private static bool IsRemovable(uint node)
        {
            if (TryGetUInt(node, CM_DRP_CAPABILITIES, out uint caps) && (caps & CM_DEVCAP_REMOVABLE) != 0) return true;
            return TryGetUInt(node, CM_DRP_REMOVAL_POLICY, out uint policy)
                && (policy == CM_REMOVAL_POLICY_EXPECT_ORDERLY_REMOVAL || policy == CM_REMOVAL_POLICY_EXPECT_SURPRISE_REMOVAL);
        }

        private static bool TryGetPciDeviceNumber(uint node, out uint device)
        {
            bool ok = TryGetUInt(node, CM_DRP_ADDRESS, out uint address);
            device = address >> 16; // PCI addresses are device << 16 | function
            return ok;
        }

        private static IEnumerable<string> GetPresentDisplayAdapters()
        {
            const uint flags = CM_GETIDLIST_FILTER_CLASS | CM_GETIDLIST_FILTER_PRESENT;
            if (CM_Get_Device_ID_List_SizeW(out uint length, DisplayClass, flags) != CR_SUCCESS || length < 2) return new string[0];
            var buffer = new char[length];
            if (CM_Get_Device_ID_ListW(DisplayClass, buffer, length, flags) != CR_SUCCESS) return new string[0];
            return new string(buffer).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
        }

        private static string GetId(uint node)
        {
            var id = new StringBuilder(MAX_PATH);
            return CM_Get_Device_IDW(node, id, id.Capacity, 0) == CR_SUCCESS ? id.ToString() : null;
        }

        private static string GetString(uint node, uint property)
        {
            var buffer = new byte[1024];
            uint size = (uint)buffer.Length;
            if (CM_Get_DevNode_Registry_PropertyW(node, property, out _, buffer, ref size, 0) != CR_SUCCESS) return null;
            string text = Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0').Trim();
            return text.Length > 0 ? text : null;
        }

        private static bool TryGetUInt(uint node, uint property, out uint value)
        {
            var buffer = new byte[4];
            uint size = 4;
            bool ok = CM_Get_DevNode_Registry_PropertyW(node, property, out _, buffer, ref size, 0) == CR_SUCCESS && size == 4;
            value = ok ? BitConverter.ToUInt32(buffer, 0) : 0;
            return ok;
        }

        private const string DisplayClass = "{4d36e968-e325-11ce-bfc1-08002be10318}";
        private const int MAX_PATH = 260;
        private const int CR_SUCCESS = 0;
        private const uint DN_STARTED = 0x8;
        private const uint DN_HAS_PROBLEM = 0x400;
        private const uint CM_DRP_DEVICEDESC = 0x01;
        private const uint CM_DRP_FRIENDLYNAME = 0x0D;
        private const uint CM_DRP_CAPABILITIES = 0x10;
        private const uint CM_DRP_ADDRESS = 0x1D;
        private const uint CM_DRP_REMOVAL_POLICY = 0x20;
        private const uint CM_DEVCAP_REMOVABLE = 0x4;
        private const uint CM_REMOVAL_POLICY_EXPECT_ORDERLY_REMOVAL = 2;
        private const uint CM_REMOVAL_POLICY_EXPECT_SURPRISE_REMOVAL = 3;
        private const uint CM_GETIDLIST_FILTER_PRESENT = 0x100;
        private const uint CM_GETIDLIST_FILTER_CLASS = 0x200;
        private const uint CM_DISABLE_UI_NOT_OK = 0x4;
        private const uint CM_PROB_DISABLED = 22;

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Locate_DevNodeW(out uint node, string deviceId, uint flags);
        [DllImport("cfgmgr32.dll")]
        private static extern int CM_Get_DevNode_Status(out uint status, out uint problem, uint node, uint flags);
        [DllImport("cfgmgr32.dll")]
        private static extern int CM_Get_Parent(out uint parent, uint node, uint flags);
        [DllImport("cfgmgr32.dll")]
        private static extern int CM_Get_Child(out uint child, uint node, uint flags);
        [DllImport("cfgmgr32.dll")]
        private static extern int CM_Get_Sibling(out uint sibling, uint node, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_IDW(uint node, StringBuilder buffer, int length, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_ID_List_SizeW(out uint length, string filter, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, uint length, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_DevNode_Registry_PropertyW(uint node, uint property, out uint type, [Out] byte[] buffer, ref uint length, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Request_Device_EjectW(uint node, out int vetoType, StringBuilder vetoName, int length, uint flags);
        [DllImport("cfgmgr32.dll")]
        private static extern int CM_Enable_DevNode(uint node, uint flags);
        [DllImport("cfgmgr32.dll")]
        private static extern int CM_Disable_DevNode(uint node, uint flags);
    }
}
