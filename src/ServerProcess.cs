using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Text;
using System.Threading;

namespace MineServer
{
    public class ServerProcess
    {
        readonly AppConfig cfg;
        Process proc;
        StreamWriter stdin;
        readonly List<DateTime> crashes = new List<DateTime>();
        TimeSpan lastCpu;
        DateTime lastCpuAt = DateTime.MinValue;

        public event Action<string> Output;
        public event Action StateChanged;
        public event Action<int> Started;
        /// <summary>Il server non è partito perché mancano delle mod richieste da altre (id delle mod mancanti).</summary>
        public event Action<List<string>> MissingMods;
        readonly List<string> missing = new List<string>();
        // Forge/NeoForge: "Mod ID: 'geckolib', Requested by: 'x', ... Actual version: '[MISSING]'"
        static readonly Regex MissingForge = new Regex(@"Mod ID: '([^']+)', Requested by: '[^']+'.*'\[MISSING\]'");
        // Fabric: "... requires any version of geckolib, which is missing!" / "... of mod 'GeckoLib' (geckolib), which is missing!"
        static readonly Regex MissingFabric = new Regex(@"(?:of (?:mod '[^']*' \(([a-z0-9_\-]+)\)|([a-z0-9_\-]+))).*?, which is missing");
        public volatile bool StopRequested;
        public DateTime StartedAt;

        public ServerProcess(AppConfig c) { cfg = c; }

        public int Pid
        {
            get
            {
                try { return proc != null && !proc.HasExited ? proc.Id : -1; }
                catch { return -1; }
            }
        }

        public bool IsRunning
        {
            get
            {
                try { return proc != null && !proc.HasExited; }
                catch { return false; }
            }
        }

        /// <summary>Flag di Aikar (G1GC) adatti a server con poca CPU.</summary>
        const string Encoding8 = "-Dfile.encoding=UTF-8 -Dstdout.encoding=UTF-8 -Dstderr.encoding=UTF-8";

        /// <summary>Divide gli argomenti scritti dall'utente (rispetta le parti tra virgolette).</summary>
        public static List<string> SplitArgs(string s)
        {
            var res = new List<string>();
            // un argomento = pezzi senza spazi oppure tra virgolette, anche attaccati (es. -Dnome="con spazi")
            foreach (Match m in Regex.Matches(s ?? "", "(?:\"[^\"]*\"|[^\\s\"])+"))
            {
                string a = m.Value.Replace("\"", "");
                if (a.Length > 0) res.Add(a);
            }
            return res;
        }

        /// <summary>Controlla gli argomenti di avvio: null se vanno bene, altrimenti il problema (in italiano).</summary>
        public static string CheckArgs(string s)
        {
            foreach (var a in SplitArgs(s))
            {
                if (!a.StartsWith("-")) return "\"" + a + "\" non è un argomento di Java (devono iniziare con il trattino, es. -Xmx6G).";
                string l = a.ToLowerInvariant();
                if (l == "-jar" || l == "-cp" || l == "-classpath")
                    return "\"" + a + "\" non si può usare: il file da avviare lo sceglie il programma.";
                if (Regex.IsMatch(a, @"^-Xm[sx]\d+[kmgKMG]?$") == false && (l.StartsWith("-xms") || l.StartsWith("-xmx")))
                    return "\"" + a + "\" non è scritto bene: si scrive per esempio -Xms6G oppure -Xmx6144M.";
            }
            return null;
        }

        /// <summary>
        /// Argomenti di Java per il server: RAM (se l'utente non scrive -Xms/-Xmx), flag di Aikar (se attivi e se l'utente
        /// non ha scelto un altro garbage collector), poi gli argomenti scritti dall'utente.
        /// </summary>
        public static List<string> BuildJvmArgs(AppConfig c)
        {
            var custom = SplitArgs(c.JvmArgs);
            bool userMem = custom.Any(a => a.StartsWith("-Xms") || a.StartsWith("-Xmx"));
            bool otherGc = custom.Any(a => Regex.IsMatch(a, @"^-XX:\+Use\w*GC$") && a != "-XX:+UseG1GC");
            var res = new List<string>();
            int mb = c.RamGB * 1024;
            if (!userMem) { res.Add("-Xms" + mb + "M"); res.Add("-Xmx" + mb + "M"); }
            string rest = c.AikarFlags && !otherGc ? JvmFlags(c.RamGB).Substring(JvmFlags(c.RamGB).IndexOf(" -XX") + 1) : Encoding8;
            res.AddRange(SplitArgs(rest));
            res.AddRange(custom);
            return res;
        }

        static string Quote(string a)
        {
            return a.IndexOf(' ') >= 0 ? "\"" + a + "\"" : a;
        }

        public static string JvmFlags(int ramGB)
        {
            int mb = ramGB * 1024;
            return "-Xms" + mb + "M -Xmx" + mb + "M" +
                   " -XX:+UseG1GC -XX:+ParallelRefProcEnabled -XX:MaxGCPauseMillis=200" +
                   " -XX:+UnlockExperimentalVMOptions -XX:+DisableExplicitGC -XX:+AlwaysPreTouch" +
                   " -XX:G1NewSizePercent=30 -XX:G1MaxNewSizePercent=40 -XX:G1HeapRegionSize=8M" +
                   " -XX:G1ReservePercent=20 -XX:G1HeapWastePercent=5 -XX:G1MixedGCCountTarget=4" +
                   " -XX:InitiatingHeapOccupancyPercent=15 -XX:G1MixedGCLiveThresholdPercent=90" +
                   " -XX:SurvivorRatio=32 -XX:+PerfDisableSharedMem -XX:MaxTenuringThreshold=1" +
                   " -Dusing.aikars.flags=https://mcflags.emc.gs -Daikars.new.flags=true" +
                   " -Dfile.encoding=UTF-8 -Dstdout.encoding=UTF-8 -Dstderr.encoding=UTF-8";
        }

        /// <summary>Id della mod mancante se la riga del log dice che ne manca una, altrimenti null.</summary>
        public static string MissingId(string line)
        {
            if (line.IndexOf("MISSING", StringComparison.Ordinal) < 0 && line.IndexOf("which is missing", StringComparison.Ordinal) < 0) return null;
            var m = MissingForge.Match(line);
            if (m.Success) return m.Groups[1].Value;
            if ((m = MissingFabric.Match(line)).Success) return m.Groups[1].Value.Length > 0 ? m.Groups[1].Value : m.Groups[2].Value;
            return null;
        }

        /// <summary>Righe dopo cui il server non partirà più (Forge spesso resta appeso invece di chiudersi).</summary>
        public static bool IsFatalStartLine(string line)
        {
            return line.IndexOf("Failed to start the minecraft server", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   line.IndexOf("Crash report saved to", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        int fatalFor;   // pid per cui è già partito il controllo

        /// <summary>Dopo un errore fatale, se il processo è ancora vivo dopo 20 secondi lo chiudo: così parte il controllo del crash.</summary>
        void CheckFatal(Process p, string line)
        {
            if (!IsFatalStartLine(line)) return;
            int pid;
            try { pid = p.Id; } catch { return; }
            if (fatalFor == pid) return;
            fatalFor = pid;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Thread.Sleep(20000);
                try
                {
                    if (p.HasExited || StopRequested) return;
                    Raise("[Manager] Il server si è bloccato dopo l'errore qui sopra: lo chiudo.");
                    p.Kill();
                }
                catch { }
            });
        }

        void CheckMissing(string line)
        {
            string id = MissingId(line);
            if (string.IsNullOrEmpty(id)) return;
            lock (missing) if (!missing.Contains(id)) missing.Add(id);
        }

        void Raise(string s)
        {
            var h = Output;
            if (h != null) h(s);
        }

        void FireState()
        {
            var h = StateChanged;
            if (h != null) h();
        }

        public void Start()
        {
            if (IsRunning) return;
            if (!cfg.Installed) throw new Exception("Il server non è ancora installato.");
            if (!File.Exists(cfg.JavaPath)) throw new Exception("Java non trovato: reinstalla il server dalla scheda 1.");
            if (!Directory.Exists(cfg.ServerDir)) throw new Exception("Cartella del server non trovata.");

            string bad = CheckArgs(cfg.JvmArgs);
            if (bad != null) throw new Exception("Argomenti di avvio non validi (scheda 3. Impostazioni): " + bad);
            var jvm = BuildJvmArgs(cfg);
            string flags = string.Join(" ", jvm.Select(Quote));
            string args;
            if (cfg.LaunchMode == "args")
            {
                // Forge/NeoForge moderni: i parametri JVM vanno in user_jvm_args.txt, uno per riga
                File.WriteAllText(Path.Combine(cfg.ServerDir, "user_jvm_args.txt"),
                    "# Generato da MineServer Manager\r\n" + string.Join("\r\n", jvm.Select(Quote)) + "\r\n");
                args = "@user_jvm_args.txt @" + cfg.LaunchTarget + " nogui";
            }
            else
            {
                args = flags + " -jar \"" + cfg.LaunchTarget + "\" nogui";
            }

            var psi = new ProcessStartInfo(cfg.JavaPath, args);
            psi.WorkingDirectory = cfg.ServerDir;
            psi.UseShellExecute = false;
            psi.RedirectStandardInput = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;

            var p = new Process();
            p.StartInfo = psi;
            p.EnableRaisingEvents = true;
            lock (missing) missing.Clear();
            p.OutputDataReceived += (s, e) => { if (e.Data != null) { CheckMissing(e.Data); CheckFatal(p, e.Data); Raise(e.Data); } };
            p.ErrorDataReceived += (s, e) => { if (e.Data != null) { CheckMissing(e.Data); CheckFatal(p, e.Data); Raise(e.Data); } };
            p.Exited += OnExited;

            StopRequested = false;
            p.Start();
            proc = p;
            stdin = new StreamWriter(p.StandardInput.BaseStream, new UTF8Encoding(false));
            stdin.AutoFlush = true;
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();

            StartedAt = DateTime.Now;
            lastCpuAt = DateTime.MinValue;
            Raise("[Manager] Server avviato: " + cfg.ServerType + " " + cfg.McVersion + ", RAM " + cfg.RamGB + " GB");
            if (!string.IsNullOrWhiteSpace(cfg.JvmArgs) || !cfg.AikarFlags)
                Raise("[Manager] Argomenti di avvio: " + flags);
            FireState();
            var st = Started;
            if (st != null)
            {
                try { st(p.Id); } catch (Exception ex) { Raise("[Manager] Priorità non applicata: " + ex.Message); }
            }
        }

        void OnExited(object sender, EventArgs e)
        {
            var p = sender as Process;
            int code = -1;
            try { code = p.ExitCode; } catch { }
            Raise("[Manager] Server fermato (codice " + code + ").");
            FireState();

            List<string> miss;
            lock (missing) miss = missing.ToList();
            if (miss.Count > 0 && !StopRequested)
            {
                // riavviare non serve: senza quelle mod il server non partirà mai
                Raise("[Manager] Il server non parte perché mancano queste mod (servono ad altre mod): " + string.Join(", ", miss) + ".");
                var h = MissingMods;
                if (h != null) h(miss);
                return;
            }

            if (StopRequested || !cfg.AutoRestart) return;

            lock (crashes)
            {
                crashes.Add(DateTime.Now);
                crashes.RemoveAll(t => (DateTime.Now - t).TotalMinutes > 10);
                if (crashes.Count >= 3)
                {
                    Raise("[Manager] 3 crash in 10 minuti: riavvio automatico sospeso. Controlla il log qui sopra.");
                    return;
                }
            }
            Raise("[Manager] Crash rilevato, riavvio tra 10 secondi...");
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Thread.Sleep(10000);
                try { if (!StopRequested && !IsRunning) Start(); }
                catch (Exception ex) { Raise("[Manager] Riavvio non riuscito: " + ex.Message); }
            });
        }

        public bool SendCommand(string cmd)
        {
            if (!IsRunning || stdin == null) return false;
            if (cmd.Trim().Equals("stop", StringComparison.OrdinalIgnoreCase)) StopRequested = true;
            try { stdin.WriteLine(cmd); return true; }
            catch { return false; }
        }

        public bool WaitForExit(int ms)
        {
            try { return proc == null || proc.WaitForExit(ms); }
            catch { return true; }
        }

        /// <summary>Ferma il server in modo pulito (bloccante: chiamare da un thread in background).</summary>
        public void Stop()
        {
            StopRequested = true;
            if (!IsRunning) return;
            Raise("[Manager] Arresto del server (salvataggio del mondo)...");
            SendCommand("stop");
            if (!WaitForExit(120000))
            {
                Raise("[Manager] Il server non risponde, lo chiudo forzatamente.");
                try { proc.Kill(); } catch { }
                WaitForExit(10000);
            }
        }

        public void Restart()
        {
            Stop();
            Thread.Sleep(3000);
            Start();
        }

        public bool GetStats(out long ramMB, out double cpu, out TimeSpan uptime)
        {
            ramMB = 0; cpu = 0; uptime = TimeSpan.Zero;
            if (!IsRunning) return false;
            try
            {
                proc.Refresh();
                ramMB = proc.WorkingSet64 / 1048576;
                var now = DateTime.UtcNow;
                var t = proc.TotalProcessorTime;
                if (lastCpuAt != DateTime.MinValue)
                {
                    double el = (now - lastCpuAt).TotalMilliseconds;
                    if (el > 0) cpu = (t - lastCpu).TotalMilliseconds / el / Environment.ProcessorCount * 100.0;
                }
                lastCpu = t;
                lastCpuAt = now;
                uptime = DateTime.Now - StartedAt;
                return true;
            }
            catch { return false; }
        }
    }
}
