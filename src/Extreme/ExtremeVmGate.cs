using System;
using System.IO;
using System.Management;

namespace MemoryCare.Extreme {
    public static class ExtremeVmGate {
        public static bool Allowed() {
            try {
                const string marker=@"C:\MemoryCareExtremeTestGuest.confirmed";
                if(!File.Exists(marker)||File.ReadAllText(marker).Trim()!="MemoryCare isolated VM test only")return false;
                using(var query=new ManagementObjectSearcher("SELECT Manufacturer,Model FROM Win32_ComputerSystem"))foreach(ManagementObject system in query.Get())using(system){string value=Convert.ToString(system["Manufacturer"])+" "+Convert.ToString(system["Model"]);return value.IndexOf("Virtual Machine",StringComparison.OrdinalIgnoreCase)>=0||value.IndexOf("VMware",StringComparison.OrdinalIgnoreCase)>=0||value.IndexOf("VirtualBox",StringComparison.OrdinalIgnoreCase)>=0;}
            }catch{return false;}return false;
        }
    }
}
