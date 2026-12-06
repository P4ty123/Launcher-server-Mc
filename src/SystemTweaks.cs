using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MineServer
{
    public static class SystemTweaks
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string AppName = "MineServerManager";

        // ------------------------------------------------------------ avvio automatico

        static bool RunKeyExists()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue(AppName) != null;
            }
            catch { return false; }
        }

        public static bool TaskExists()
        {
            try
            {
                var psi = new ProcessStartInfo("schtasks.exe", "/Query /TN \"" + AppName + "\"");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (var p = Process.Start(psi))
                {
                    p.StandardOutput.ReadToEnd();
                    p.WaitForExit(10000);
                    return p.ExitCode == 0;
                }
            }
            catch { return false; }
        }

        public static bool IsAutostart()
        {
            return RunKeyExists() || TaskExists();
        }

        /// <summary>
        /// Senza admin: chiave Run dell'utente. Con admin: attività pianificata "con i privilegi più elevati"
        /// (Windows non avvia programmi elevati dalla chiave Run). Ritorna un errore o null.
        /// </summary>
        public static string SetAutostart(bool on, bool admin)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (on && !admin) k.SetValue(AppName, "\"" + Application.ExecutablePath + "\" --autostart");
                    else k.DeleteValue(AppName, false);
                }
            }
            catch (Exception ex) { return ex.Message; }

            if (on && admin) return CreateAdminTask();
            if (TaskExists())
            {
                string err = RunElevatedBat("schtasks /Delete /TN \"" + AppName + "\" /F >nul 2>&1\r\n");
                if (err != null) return err;
            }
            return null;
        }

        static string CreateAdminTask()
        {
            string user = SecurityElement.Escape(WindowsIdentity.GetCurrent().Name);
            string exe = SecurityElement.Escape(Application.ExecutablePath);
            string dir = SecurityElement.Escape(Path.GetDirectoryName(Application.ExecutablePath));
            string xml =
                "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
                "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
                "  <RegistrationInfo><Description>Avvia MineServer Manager con i permessi di amministratore</Description></RegistrationInfo>\r\n" +
                "  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + user + "</UserId><Delay>PT15S</Delay></LogonTrigger></Triggers>\r\n" +
                "  <Principals><Principal id=\"Author\"><UserId>" + user + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>\r\n" +
                "  <Settings>\r\n" +
                "    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n" +
                "    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n" +
                "    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n" +
                "    <AllowHardTerminate>false</AllowHardTerminate>\r\n" +
                "    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\r\n" +
                "    <Priority>4</Priority>\r\n" +
                "    <Enabled>true</Enabled>\r\n" +
                "  </Settings>\r\n" +
                "  <Actions Context=\"Author\"><Exec><Command>" + exe + "</Command><Arguments>--autostart</Arguments><WorkingDirectory>" + dir + "</WorkingDirectory></Exec></Actions>\r\n" +
                "</Task>\r\n";
            string xmlPath = Path.Combine(Path.GetTempPath(), "mineserver_task.xml");
            File.WriteAllText(xmlPath, xml, Encoding.Unicode);
            string err = RunElevatedBat("schtasks /Create /TN \"" + AppName + "\" /XML \"" + xmlPath + "\" /F\r\n");
            if (err != null) return err;
            return TaskExists() ? null : "Attività pianificata non creata.";
        }

        // ------------------------------------------------------------ ottimizzazioni

        /// <summary>Esegue un .bat come amministratore (un solo prompt UAC, nessuno se siamo già admin).</summary>
        public static string RunElevatedBat(string body)
        {
            string bat = Path.Combine(Path.GetTempPath(), "mineserver_admin.bat");
            File.WriteAllText(bat, "@echo off\r\n" + body, Encoding.Default);
            try
            {
                var psi = new ProcessStartInfo(bat);
                psi.Verb = "runas";
                psi.UseShellExecute = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                using (var p = Process.Start(psi)) p.WaitForExit();
                return null;
            }
            catch (Win32Exception) { return "Permessi di amministratore negati."; }
            catch (Exception ex) { return ex.Message; }
        }

        public static string ApplyElevated(bool power, bool firewall, int port)
        {
            return ApplyElevated(power, firewall, new[] { port }, new[] { 19132 });
        }

        /// <summary>Con più server: apre le porte di tutti (es. "25565,25566").</summary>
        public static string ApplyElevated(bool power, bool firewall, IList<int> javaPorts, IList<int> bedrockPorts)
        {
            var sb = new StringBuilder();
            if (power)
            {
                sb.AppendLine("powercfg -setactive SCHEME_MIN");
                sb.AppendLine("powercfg -change -standby-timeout-ac 0");
                sb.AppendLine("powercfg -change -hibernate-timeout-ac 0");
                sb.AppendLine("powercfg -change -disk-timeout-ac 0");
                sb.AppendLine("powercfg -change -monitor-timeout-ac 10");
                sb.AppendLine("powercfg -h off");
                // disco e PCIe sempre attivi su TUTTI i piani (NVMe in risparmio = schermata blu su alcuni mini PC)
                sb.AppendLine("for /f \"tokens=2 delims=:(\" %%G in ('powercfg /list ^| findstr GUID') do (");
                sb.AppendLine("  powercfg -setacvalueindex %%G SUB_PCIEXPRESS ASPM 0");
                sb.AppendLine("  powercfg -setacvalueindex %%G SUB_DISK DISKIDLE 0");
                sb.AppendLine("  powercfg -setacvalueindex %%G SUB_DISK " + PowerPlan.NvmeIdle + " 0");
                sb.AppendLine(")");
                sb.AppendLine("powercfg -setactive SCHEME_CURRENT");
            }
            if (firewall) sb.Append(FirewallScript(javaPorts, bedrockPorts, true));
            return RunElevatedBat(sb.ToString());
        }

        /// <summary>Apre nel firewall SOLO le porte indicate, una regola per porta ("MineServer TCP 25565"):
        /// Java in TCP (Minecraft Java non usa UDP), Bedrock/Geyser in UDP. Aprire un server non tocca le regole degli altri.
        /// removeLegacy = toglie anche le regole delle versioni vecchie del programma (che aprivano pure UDP sulle porte Java).</summary>
        public static string FirewallScript(IList<int> javaPorts, IList<int> bedrockPorts, bool removeLegacy)
        {
            var sb = new StringBuilder();
            if (removeLegacy)
                foreach (var n in new[] { "Minecraft Server TCP", "Minecraft Server UDP", "Minecraft Bedrock (Geyser)" })
                    sb.AppendLine("netsh advfirewall firewall delete rule name=\"" + n + "\" >nul 2>&1");
            foreach (var p in javaPorts.Distinct())
            {
                sb.AppendLine("netsh advfirewall firewall delete rule name=\"MineServer TCP " + p + "\" >nul 2>&1");
                sb.AppendLine("netsh advfirewall firewall add rule name=\"MineServer TCP " + p + "\" dir=in action=allow protocol=TCP localport=" + p);
            }
            if (bedrockPorts != null)
                foreach (var p in bedrockPorts.Distinct())
                {
                    sb.AppendLine("netsh advfirewall firewall delete rule name=\"MineServer UDP " + p + "\" >nul 2>&1");
                    sb.AppendLine("netsh advfirewall firewall add rule name=\"MineServer UDP " + p + "\" dir=in action=allow protocol=UDP localport=" + p);
                }
            return sb.ToString();
        }

        public static string OpenFirewall(IList<int> javaPorts, IList<int> bedrockPorts, bool removeLegacy)
        {
            return RunElevatedBat(FirewallScript(javaPorts, bedrockPorts, removeLegacy));
        }

        // ------------------------------------------------------------ stato del firewall (senza permessi di amministratore)

        const string FwKey = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy";

        /// <summary>true = firewall acceso (almeno un profilo), false = spento del tutto, null = non si sa.</summary>
        public static bool? FirewallOn()
        {
            try
            {
                bool any = false, known = false;
                foreach (var prof in new[] { "StandardProfile", "PublicProfile", "DomainProfile" })
                    using (var k = Registry.LocalMachine.OpenSubKey(FwKey + "\\" + prof))
                    {
                        if (k == null) continue;
                        object v = k.GetValue("EnableFirewall");
                        if (v == null) continue;
                        known = true;
                        if (Convert.ToInt32(v) != 0) any = true;
                    }
                // servizio del firewall disattivato (succede sui Windows "alleggeriti")
                using (var s = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\mpssvc"))
                    if (s != null && Convert.ToInt32(s.GetValue("Start", 2)) == 4) return false;
                return known ? (bool?)any : null;
            }
            catch { return null; }
        }

        /// <summary>C'è una regola in entrata attiva che lascia passare questa porta (protocollo 6 = TCP, 17 = UDP)?</summary>
        public static bool PortAllowed(int port, bool tcp)
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(FwKey + "\\FirewallRules"))
                {
                    if (k == null) return false;
                    foreach (var name in k.GetValueNames())
                        if (RuleAllows(k.GetValue(name) as string, port, tcp)) return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>Legge una regola nel formato del registro: "v2.30|Action=Allow|Active=TRUE|Dir=In|Protocol=6|LPort=25565|Name=...|".</summary>
        public static bool RuleAllows(string rule, int port, bool tcp)
        {
            if (string.IsNullOrEmpty(rule)) return false;
            var f = rule.Split('|');
            Func<string, string> get = key =>
            {
                foreach (var x in f) if (x.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)) return x.Substring(key.Length + 1);
                return null;
            };
            if (!string.Equals(get("Action"), "Allow", StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.Equals(get("Active"), "TRUE", StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.Equals(get("Dir"), "In", StringComparison.OrdinalIgnoreCase)) return false;
            if (get("App") != null || get("Svc") != null || get("RA4") != null || get("RA6") != null || get("LA4") != null) return false;
            string proto = get("Protocol");
            if (proto != (tcp ? "6" : "17")) return false;
            foreach (var x in f)
            {
                if (!x.StartsWith("LPort=", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var part in x.Substring(6).Split(','))
                {
                    var r = part.Split('-');
                    int a, b;
                    if (r.Length == 1 && int.TryParse(r[0], out a) && a == port) return true;
                    if (r.Length == 2 && int.TryParse(r[0], out a) && int.TryParse(r[1], out b) && port >= a && port <= b) return true;
                }
            }
            return false;
        }

        // ------------------------------------------------------------ rete

        public static List<string> LocalIPs()
        {
            var list = new List<string>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    // schede virtuali (Hyper-V, VirtualBox, VPN...): non servono agli amici per collegarsi
                    string desc = (ni.Name + " " + ni.Description).ToLowerInvariant();
                    if (desc.Contains("vethernet") || desc.Contains("virtual") || desc.Contains("hyper-v") ||
                        desc.Contains("vmware") || desc.Contains("tap-") || desc.Contains("wsl")) continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                        if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                            list.Add(ua.Address + "   (" + ni.Name + ")");
                }
            }
            catch { }
            return list;
        }
    }
}
