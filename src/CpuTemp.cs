using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;

namespace MineServer
{
    /// <summary>
    /// Temperatura del processore (Intel e AMD), senza driver propri:
    /// 1) LibreHardwareMonitor / OpenHardwareMonitor se sono aperti (WMI o server web 8085): valore preciso del
    ///    processore (AMD "Core (Tctl/Tdie)", Intel "CPU Package");
    /// 2) altrimenti il sensore ACPI di Windows ("Thermal Zone"): non serve niente, ma è indicativo e su alcuni PC manca.
    /// Windows da solo non dà la temperatura vera della CPU: per leggerla serve un driver, che ha LibreHardwareMonitor.
    /// </summary>
    public static class CpuTemp
    {
        public const string LhmUrl = "https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases";

        static readonly object sync = new object();
        static double lastValue = double.NaN;
        static string lastSource = "";
        static bool lastPrecise;
        static DateTime lastAt = DateTime.MinValue;
        static Thread worker;

        /// <summary>Ultima lettura (NaN = nessun sensore). Avvia la lettura in sottofondo (ogni 5 secondi).</summary>
        /// <summary>Solo per gli screenshot su GitHub (il PC virtuale non ha sensori).</summary>
        public static double DemoValue = double.NaN;

        public static double Latest(out string source, out bool precise)
        {
            if (!double.IsNaN(DemoValue)) { source = "esempio"; precise = true; return DemoValue; }
            Start();
            lock (sync)
            {
                bool fresh = (DateTime.Now - lastAt).TotalSeconds < 30;
                source = lastSource;
                precise = lastPrecise;
                return fresh ? lastValue : double.NaN;
            }
        }

        public static void Start()
        {
            lock (sync)
            {
                if (worker != null) return;
                worker = new Thread(() =>
                {
                    while (true)
                    {
                        string src; bool pr;
                        double v = double.NaN;
                        try { v = ReadNow(out src, out pr); }
                        catch { src = ""; pr = false; }
                        lock (sync) { lastValue = v; lastSource = src; lastPrecise = pr; lastAt = DateTime.Now; }
                        Thread.Sleep(5000);
                    }
                });
                worker.IsBackground = true;
                worker.Priority = ThreadPriority.BelowNormal;
                worker.Name = "CpuTemp";
                worker.Start();
            }
        }

        static bool Valid(double c) { return !double.IsNaN(c) && c > 5 && c < 125; }

        /// <summary>Legge subito. source = da dove viene; precise = sensore vero del processore.</summary>
        public static double ReadNow(out string source, out bool precise)
        {
            precise = true;
            foreach (var ns in new[] { "LibreHardwareMonitor", "OpenHardwareMonitor" })
            {
                double v = FromMonitorWmi(ns);
                if (Valid(v)) { source = ns + " (sensore del processore)"; return v; }
            }
            double w = FromMonitorWeb();
            if (Valid(w)) { source = "LibreHardwareMonitor (sensore del processore)"; return w; }

            precise = false;
            double t = FromThermalZoneCounter();
            if (!Valid(t)) t = FromAcpiWmi();
            if (Valid(t)) { source = "sensore ACPI di Windows (indicativo)"; return t; }
            source = "";
            return double.NaN;
        }

        // ------------------------------------------------------------ LibreHardwareMonitor / OpenHardwareMonitor

        /// <summary>Sceglie il sensore giusto tra quelli della CPU: AMD Tctl/Tdie, Intel Package, altrimenti il più alto.</summary>
        public static double PickCpu(IList<KeyValuePair<string, double>> cpuSensors)
        {
            if (cpuSensors.Count == 0) return double.NaN;
            string[] best = { "Core (Tctl/Tdie)", "Tctl/Tdie", "Core (Tdie)", "Tdie", "CPU Package", "Package", "Core (Tctl)", "Tctl", "CPU Cores", "Core Average", "Core Max" };
            foreach (var b in best)
                foreach (var kv in cpuSensors)
                    if (string.Equals(kv.Key, b, StringComparison.OrdinalIgnoreCase) && Valid(kv.Value)) return kv.Value;
            var ok = cpuSensors.Where(kv => Valid(kv.Value) && kv.Key.IndexOf("Distance", StringComparison.OrdinalIgnoreCase) < 0).ToList();
            return ok.Count == 0 ? double.NaN : ok.Max(kv => kv.Value);
        }

        static bool IsCpuId(string id)
        {
            id = (id ?? "").ToLowerInvariant();
            return (id.Contains("/amdcpu/") || id.Contains("/intelcpu/") || id.Contains("/cpu/")) && id.Contains("/temperature/");
        }

        static double FromMonitorWmi(string ns)
        {
            try
            {
                var list = new List<KeyValuePair<string, double>>();
                var scope = new ManagementScope(@"\\.\root\" + ns);
                scope.Options.Timeout = TimeSpan.FromSeconds(2);
                scope.Connect();
                using (var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT Name, Identifier, Value FROM Sensor WHERE SensorType='Temperature'")))
                    foreach (ManagementObject o in s.Get())
                    {
                        string id = Convert.ToString(o["Identifier"]);
                        if (!IsCpuId(id)) continue;
                        list.Add(new KeyValuePair<string, double>(Convert.ToString(o["Name"]), Convert.ToDouble(o["Value"], CultureInfo.InvariantCulture)));
                    }
                return PickCpu(list);
            }
            catch { return double.NaN; }
        }

        static bool webDown;
        static DateTime webRetry = DateTime.MinValue;

        /// <summary>Server web di LibreHardwareMonitor (Opzioni → Remote Web Server, porta 8085).</summary>
        static double FromMonitorWeb()
        {
            if (webDown && DateTime.Now < webRetry) return double.NaN;
            try
            {
                var req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:8085/data.json");
                req.Timeout = 800;
                req.ReadWriteTimeout = 800;
                req.Proxy = null;
                string json;
                using (var r = req.GetResponse())
                using (var sr = new StreamReader(r.GetResponseStream())) json = sr.ReadToEnd();
                webDown = false;
                return FromMonitorJson(json);
            }
            catch
            {
                webDown = true;
                webRetry = DateTime.Now.AddMinutes(1);
                return double.NaN;
            }
        }

        /// <summary>data.json di LibreHardwareMonitor: albero di nodi con Text, Value ("62,0 °C"), SensorId.</summary>
        public static double FromMonitorJson(string json)
        {
            var list = new List<KeyValuePair<string, double>>();
            Walk(Net.ParseJson(json), list);
            return PickCpu(list);
        }

        static readonly Regex Num = new Regex(@"-?\d+(?:[.,]\d+)?");

        static void Walk(object node, List<KeyValuePair<string, double>> list)
        {
            if (node == null) return;
            string id = J.S(J.P(node, "SensorId"));
            string val = J.S(J.P(node, "Value"));
            if (id != null && IsCpuId(id) && val != null)
            {
                var m = Num.Match(val);
                double d;
                if (m.Success && double.TryParse(m.Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                    list.Add(new KeyValuePair<string, double>(J.S(J.P(node, "Text")) ?? "", d));
            }
            var kids = J.A(J.P(node, "Children"));
            if (kids != null) foreach (var k in kids) Walk(k, list);
        }

        // ------------------------------------------------------------ ACPI di Windows

        /// <summary>Contatore "Thermal Zone Information": non serve essere amministratore. Valori in Kelvin.</summary>
        static double FromThermalZoneCounter()
        {
            try
            {
                if (!PerformanceCounterCategory.Exists("Thermal Zone Information")) return double.NaN;
                var cat = new PerformanceCounterCategory("Thermal Zone Information");
                double best = double.NaN;
                foreach (var inst in cat.GetInstanceNames())
                {
                    double k = double.NaN;
                    try
                    {
                        using (var pc = new PerformanceCounter("Thermal Zone Information", "High Precision Temperature", inst, true))
                            k = pc.NextValue() / 10.0;
                    }
                    catch
                    {
                        try { using (var pc = new PerformanceCounter("Thermal Zone Information", "Temperature", inst, true)) k = pc.NextValue(); }
                        catch { }
                    }
                    double c = k - 273.15;
                    if (Valid(c) && (double.IsNaN(best) || c > best)) best = c;
                }
                return best;
            }
            catch { return double.NaN; }
        }

        /// <summary>MSAcpi_ThermalZoneTemperature (decimi di Kelvin): spesso serve essere amministratore.</summary>
        static double FromAcpiWmi()
        {
            try
            {
                double best = double.NaN;
                using (var s = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature"))
                    foreach (ManagementObject o in s.Get())
                    {
                        double c = Convert.ToDouble(o["CurrentTemperature"], CultureInfo.InvariantCulture) / 10.0 - 273.15;
                        if (Valid(c) && (double.IsNaN(best) || c > best)) best = c;
                    }
                return best;
            }
            catch { return double.NaN; }
        }
    }
}
