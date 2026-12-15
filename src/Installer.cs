using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace MineServer
{
    public class ModHit
    {
        public string Id;
        public string Slug;
        public string Title;
        public string Description;
        public long Downloads;
    }

    public class Installer
    {
        public Action<string> Log = delegate { };
        public Action<int> Progress = delegate { };

        public static readonly string[] Types = { "Vanilla", "Paper", "Fabric", "Forge", "NeoForge" };

        const string MojangManifest = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
        const string PaperApi = "https://fill.papermc.io/v3/projects/paper";
        const string FabricMeta = "https://meta.fabricmc.net/v2/versions";
        const string ForgePromos = "https://files.minecraftforge.net/net/minecraftforge/forge/promotions_slim.json";
        const string ForgeMaven = "https://maven.minecraftforge.net/net/minecraftforge/forge/";
        const string NeoMaven = "https://maven.neoforged.net/releases/net/neoforged/neoforge/";
        const string NeoVersionsApi = "https://maven.neoforged.net/api/maven/versions/releases/net/neoforged/neoforge";
        const string Modrinth = "https://api.modrinth.com/v2";
        const string GeyserApi = "https://download.geysermc.org/v2/projects/";

        static object manifestCache;
        static readonly Regex ReleaseVersion = new Regex(@"^\d+(\.\d+)+$");

        // ---------------------------------------------------------------- info sui tipi

        public static string AddonFolder(string type) { return type == "Paper" ? "plugins" : "mods"; }

        public static string[] LoadersFor(string type)
        {
            if (type == "Fabric") return new[] { "fabric" };
            if (type == "Forge") return new[] { "forge" };
            if (type == "NeoForge") return new[] { "neoforge" };
            if (type == "Paper") return new[] { "paper", "spigot", "bukkit" };
            return new string[0];
        }

        public static string[] Recommended(string type)
        {
            // Lithium/Canary (velocizzano il tick) li mette InstallTickOptimizer, che controlla se ce n'è già uno
            if (type == "Fabric") return new[] { "fabric-api", "ferrite-core", "krypton", "chunky" };
            if (type == "Forge") return new[] { "ferrite-core", "modernfix", "chunky" };
            if (type == "NeoForge") return new[] { "ferrite-core", "modernfix", "chunky" };
            if (type == "Paper") return new[] { "chunky" };
            return new string[0];
        }

        // ---------------------------------------------------------------- Lithium / Canary

        /// <summary>Mod che velocizzano il tick (mob, blocchi, fisica) senza cambiare il gioco: mai due insieme.</summary>
        static readonly string[] TickIds = { "lithium", "canary", "radium", "roadrunner" };

        /// <summary>Lithium per Fabric e NeoForge (NeoForge solo versioni recenti: altrimenti Canary), Canary per Forge.</summary>
        public static string[] TickCandidates(string type)
        {
            if (type == "Fabric") return new[] { "lithium" };
            if (type == "NeoForge") return new[] { "lithium", "canary" };
            if (type == "Forge") return new[] { "canary" };
            return new string[0];
        }

        public static string TickName(string type)
        {
            if (type == "Fabric") return "Lithium";
            if (type == "NeoForge") return "Lithium (o Canary)";
            if (type == "Forge") return "Canary (Lithium per Forge)";
            return "";
        }

        /// <summary>Nome della mod di questo tipo già presente nella cartella mods, o null.</summary>
        public static string TickOptimizerIn(string serverDir)
        {
            string mods = Path.Combine(serverDir, "mods");
            if (!Directory.Exists(mods)) return null;
            foreach (var f in Directory.GetFiles(mods, "*.jar"))
            {
                string fn = Path.GetFileName(f).ToLowerInvariant();
                string id = "";
                try { id = (ModCheck.Read(f, false).Id ?? "").ToLowerInvariant(); } catch { }
                foreach (var t in TickIds)
                    if (id == t || fn.StartsWith(t + "-") || fn.StartsWith(t + "_") || fn.StartsWith(t + "+"))
                        return t;
            }
            return null;
        }

        /// <summary>Installa Lithium o Canary se non ce n'è già uno. Restituisce il nome installato (o già presente), null se nessuno.</summary>
        public string InstallTickOptimizer(string type, string ver, string dir, HashSet<string> visited)
        {
            var cand = TickCandidates(type);
            if (cand.Length == 0) return null;
            string have = TickOptimizerIn(dir);
            if (have != null) { Log("C'è già " + have + ": non aggiungo un'altra mod dello stesso tipo (insieme crasherebbero)."); return have; }
            foreach (var slug in cand)
            {
                try { if (InstallFromModrinth(slug, type, ver, dir, visited)) return slug; }
                catch (Exception ex) { Log("  " + slug + ": errore " + ex.Message); }
            }
            Log("Né Lithium né Canary esistono per " + type + " " + ver + ": il server funziona lo stesso.");
            return null;
        }

        // ---------------------------------------------------------------- versioni

        static object Manifest()
        {
            if (manifestCache == null) manifestCache = Net.GetJson(MojangManifest);
            return manifestCache;
        }

        public static List<string> GetVersions(string type)
        {
            var list = new List<string>();
            if (type == "Vanilla")
            {
                foreach (var v in J.A(J.P(Manifest(), "versions")))
                    if (J.S(J.P(v, "type")) == "release") list.Add(J.S(J.P(v, "id")));
            }
            else if (type == "Paper")
            {
                var vers = J.O(J.P(Net.GetJson(PaperApi), "versions"));
                if (vers != null)
                    foreach (var kv in vers)
                        foreach (var x in J.A(kv.Value) ?? new object[0])
                        {
                            string s = J.S(x);
                            if (s != null && ReleaseVersion.IsMatch(s) && !list.Contains(s)) list.Add(s);
                        }
                list.Sort(new VersionComparer());
                list.Reverse();
            }
            else if (type == "Fabric")
            {
                foreach (var v in J.A(Net.GetJson(FabricMeta + "/game")))
                    if (true.Equals(J.P(v, "stable"))) list.Add(J.S(J.P(v, "version")));
            }
            else if (type == "Forge")
            {
                var promos = J.O(J.P(Net.GetJson(ForgePromos), "promos"));
                if (promos != null)
                    foreach (var k in promos.Keys)
                    {
                        int i = k.LastIndexOf('-');
                        if (i <= 0) continue;
                        string mc = k.Substring(0, i);
                        if (ReleaseVersion.IsMatch(mc) && !list.Contains(mc)) list.Add(mc);
                    }
                list.Sort(new VersionComparer());
                list.Reverse();
            }
            else if (type == "NeoForge")
            {
                foreach (var kv in NeoBuilds())
                    if (kv.Value.Any(b => !IsBeta(b))) list.Add(kv.Key);   // solo versioni con build stabili
                list.Sort(new VersionComparer());
                list.Reverse();
            }
            return list;
        }

        // ---------------------------------------------------------------- NeoForge

        static Dictionary<string, List<string>> neoCache;

        static bool IsBeta(string v)
        {
            return v.IndexOf("beta", StringComparison.OrdinalIgnoreCase) >= 0 || v.IndexOf("alpha", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// Versione di Minecraft di una build NeoForge: 21.1.77 -> 1.21.1, 20.4.237 -> 1.20.4, 21.0.10 -> 1.21;
        /// dalla 26 Minecraft usa numeri nuovi: 26.1.0.5 -> 26.1, 26.1.2.3 -> 26.1.2.
        /// </summary>
        public static string NeoForgeMc(string neo)
        {
            string core = neo.Split('-')[0];
            var p = core.Split('.');
            int a;
            if (p.Length < 3 || !int.TryParse(p[0], out a)) return null;
            if (a >= 26)
                return p[0] + "." + p[1] + (p.Length >= 4 && p[2] != "0" ? "." + p[2] : "");
            return "1." + p[0] + (p[1] != "0" ? "." + p[1] : "");
        }

        /// <summary>Tutte le build NeoForge, raggruppate per versione di Minecraft (dalla più nuova).</summary>
        static Dictionary<string, List<string>> NeoBuilds()
        {
            if (neoCache != null) return neoCache;
            var all = new List<string>();
            try
            {
                foreach (var v in J.A(J.P(Net.GetJson(NeoVersionsApi), "versions")) ?? new object[0]) all.Add(J.S(v));
            }
            catch
            {
                // riserva: maven-metadata.xml
                string xml = Net.GetString(NeoMaven + "maven-metadata.xml");
                foreach (Match m in Regex.Matches(xml, "<version>([^<]+)</version>")) all.Add(m.Groups[1].Value);
            }
            var d = new Dictionary<string, List<string>>();
            foreach (var v in all)
            {
                string mc = NeoForgeMc(v);
                if (mc == null) continue;
                List<string> l;
                if (!d.TryGetValue(mc, out l)) { l = new List<string>(); d[mc] = l; }
                l.Add(v);
            }
            foreach (var l in d.Values) { l.Sort(new VersionComparer()); l.Reverse(); }
            neoCache = d;
            return d;
        }

        /// <summary>La build NeoForge da usare per una versione di Minecraft (stabile se c'è).</summary>
        public static string NeoForgeFor(string mc)
        {
            List<string> l;
            if (!NeoBuilds().TryGetValue(mc, out l) || l.Count == 0) return null;
            return l.FirstOrDefault(b => !IsBeta(b)) ?? l[0];
        }

        static string MojangVersionUrl(string mcVersion)
        {
            foreach (var v in J.A(J.P(Manifest(), "versions")))
                if (J.S(J.P(v, "id")) == mcVersion) return J.S(J.P(v, "url"));
            return null;
        }

        public static int JavaMajorFor(string mcVersion)
        {
            try
            {
                string url = MojangVersionUrl(mcVersion);
                if (url != null)
                {
                    var mj = J.P(Net.GetJson(url), "javaVersion", "majorVersion");
                    return mj != null ? Convert.ToInt32(mj) : 8;
                }
            }
            catch { }
            return 21;
        }

        // ---------------------------------------------------------------- Java

        void Prog(long done, long total)
        {
            Progress(total > 0 ? (int)(done * 100 / total) : -1);
        }

        static string FindJava(string dir)
        {
            if (!Directory.Exists(dir)) return null;
            foreach (var f in Directory.GetFiles(dir, "java.exe", SearchOption.AllDirectories))
                if (f.EndsWith("\\bin\\java.exe", StringComparison.OrdinalIgnoreCase)) return f;
            return null;
        }

        public string EnsureJava(int major)
        {
            var candidates = new List<int> { major };
            foreach (int lts in new[] { 8, 11, 17, 21, 25 })
                if (lts > major) candidates.Add(lts);

            foreach (int m in candidates)
            {
                string dir = Path.Combine(AppConfig.BaseDir, "runtime", "java" + m);
                string exe = FindJava(dir);
                if (exe != null) { Log("Java " + m + " già presente."); return exe; }

                foreach (string kind in new[] { "jre", "jdk" })
                {
                    string url = "https://api.adoptium.net/v3/binary/latest/" + m + "/ga/windows/x64/" + kind + "/hotspot/normal/eclipse";
                    try
                    {
                        Log("Scarico Java " + m + " (" + kind.ToUpper() + " Temurin)...");
                        if (Directory.Exists(dir)) Directory.Delete(dir, true);
                        Directory.CreateDirectory(dir);
                        string zip = Path.Combine(dir, "java.zip");
                        Net.Download(url, zip, Prog);
                        Log("Estraggo Java...");
                        Progress(-1);
                        ZipFile.ExtractToDirectory(zip, dir);
                        File.Delete(zip);
                        exe = FindJava(dir);
                        if (exe != null) { Log("Java " + m + " pronto."); return exe; }
                    }
                    catch (Exception ex)
                    {
                        Log("  non riuscito: " + ex.Message);
                    }
                }
            }
            throw new Exception("Impossibile scaricare Java " + major + ". Controlla la connessione.");
        }

        // ---------------------------------------------------------------- server

        /// <summary>
        /// Installa il server. loaderVersion (facoltativo, per i modpack): versione esatta di Fabric loader,
        /// Forge (es. "47.2.0") o NeoForge (es. "21.1.77"); vuoto = quella consigliata.
        /// </summary>
        public void InstallServer(AppConfig cfg, string type, string ver, string dir, bool optimMods, bool geyser)
        {
            InstallServer(cfg, type, ver, dir, optimMods, geyser, null);
        }

        public void InstallServer(AppConfig cfg, string type, string ver, string dir, bool optimMods, bool geyser, string loaderVersion)
        {
            Directory.CreateDirectory(dir);
            Log("=== Installo " + type + " " + ver + " in " + dir + " ===");

            int jm = JavaMajorFor(ver);
            Log("Minecraft " + ver + " richiede Java " + jm + ".");
            string java = EnsureJava(jm);

            string mode = "jar";
            string target = "server.jar";

            if (type == "Vanilla")
            {
                string vurl = MojangVersionUrl(ver);
                if (vurl == null) throw new Exception("Versione non trovata.");
                string surl = J.S(J.P(Net.GetJson(vurl), "downloads", "server", "url"));
                if (surl == null) throw new Exception("Questa versione non ha un server ufficiale scaricabile.");
                Log("Scarico il server ufficiale Mojang...");
                Net.Download(surl, Path.Combine(dir, target), Prog);
            }
            else if (type == "Paper")
            {
                var builds = J.A(Net.GetJson(PaperApi + "/versions/" + ver + "/builds"));
                if (builds == null || builds.Length == 0) throw new Exception("Nessuna build di Paper per " + ver + ".");
                object chosen = null;
                foreach (var b in builds)
                    if (J.S(J.P(b, "channel")) == "STABLE") { chosen = b; break; }
                if (chosen == null)
                {
                    chosen = builds[0];
                    Log("Attenzione: per " + ver + " non c'è ancora una build stabile, uso la più recente (sperimentale).");
                }
                string url = J.S(J.P(chosen, "downloads", "server:default", "url"));
                if (url == null) throw new Exception("Link di download di Paper non trovato.");
                Log("Scarico Paper build " + J.S(J.P(chosen, "id")) + "...");
                Net.Download(url, Path.Combine(dir, target), Prog);
            }
            else
            {
                string[] r = InstallLoader(type, ver, dir, loaderVersion, java);
                mode = r[0];
                target = r[1];
                loaderVersion = r[2];
            }

            File.WriteAllText(Path.Combine(dir, "eula.txt"), "eula=true\r\n");
            EnsureLightProperties(dir);

            if (optimMods)
            {
                Log("Installo le ottimizzazioni consigliate...");
                var visited = new HashSet<string>();
                InstallTickOptimizer(type, ver, dir, visited);
                foreach (var slug in Recommended(type))
                {
                    try { InstallFromModrinth(slug, type, ver, dir, visited); }
                    catch (Exception ex) { Log("  " + slug + ": errore " + ex.Message); }
                }
            }

            if (geyser)
            {
                try { InstallGeyser(type, ver, dir); }
                catch (Exception ex) { Log("Geyser non installato (" + ex.Message + "). Il server funziona lo stesso."); geyser = false; }
            }

            cfg.ServerType = type;
            cfg.McVersion = ver;
            cfg.ServerDir = dir;
            cfg.JavaPath = java;
            cfg.LaunchMode = mode;
            cfg.LaunchTarget = target;
            cfg.Geyser = geyser;
            cfg.LoaderVersion = loaderVersion ?? "";
            cfg.Installed = true;
            cfg.Save();
            Progress(100);
        }

        /// <summary>Installa (o cambia) il loader Fabric/Forge/NeoForge nella cartella: mondo, mod e config restano.
        /// Ritorna { modo di avvio, file da avviare, versione del loader usata }.</summary>
        string[] InstallLoader(string type, string ver, string dir, string loaderVersion, string java)
        {
            string mode = "jar", target = "server.jar", used = null;
            if (type == "Fabric")
            {
                string loader = string.IsNullOrEmpty(loaderVersion) ? FirstStable(FabricMeta + "/loader") : loaderVersion;
                string inst = FirstStable(FabricMeta + "/installer");
                Log("Fabric loader " + loader + ", installer " + inst + ".");
                target = "fabric-server-launch.jar";
                Net.Download(FabricMeta + "/loader/" + ver + "/" + loader + "/" + inst + "/server/jar",
                    Path.Combine(dir, target), Prog);
                Log("Al primo avvio Fabric scaricherà da solo il server Mojang.");
                used = loader;
            }
            else if (type == "Forge")
            {
                var promos = J.O(J.P(Net.GetJson(ForgePromos), "promos"));
                string fv = string.IsNullOrEmpty(loaderVersion) ? null : loaderVersion;
                if (fv != null) { }
                else if (promos != null && promos.ContainsKey(ver + "-recommended")) fv = J.S(promos[ver + "-recommended"]);
                else if (promos != null && promos.ContainsKey(ver + "-latest")) fv = J.S(promos[ver + "-latest"]);
                if (fv == null) throw new Exception("Nessuna versione di Forge per " + ver + ".");
                string full = ver + "-" + fv;
                used = fv;
                string instPath = Path.Combine(dir, "forge-installer.jar");
                Log("Scarico l'installer di Forge " + full + "...");
                Net.Download(ForgeMaven + full + "/forge-" + full + "-installer.jar", instPath, Prog);
                Log("Eseguo l'installer di Forge (qualche minuto, scarica molte librerie)...");
                Progress(-1);
                int code = RunProcess(java, "-jar \"" + instPath + "\" --installServer", dir);
                if (code != 0) throw new Exception("L'installer di Forge è terminato con errore (" + code + ").");

                string argsFile = Path.Combine(dir, "libraries", "net", "minecraftforge", "forge", full, "win_args.txt");
                if (File.Exists(argsFile))
                {
                    mode = "args";
                    target = "libraries/net/minecraftforge/forge/" + full + "/win_args.txt";
                }
                else
                {
                    var jars = Directory.GetFiles(dir, "forge-*.jar")
                        .Where(f => f.IndexOf("installer", StringComparison.OrdinalIgnoreCase) < 0).ToArray();
                    if (jars.Length == 0) throw new Exception("Forge installato ma non trovo il file da avviare.");
                    var mine = jars.FirstOrDefault(f => Path.GetFileName(f).Contains(full));
                    target = Path.GetFileName(mine ?? jars[0]);
                }
                try { File.Delete(instPath); } catch { }
                try { File.Delete(instPath + ".log"); } catch { }
            }

            else if (type == "NeoForge")
            {
                string nv = string.IsNullOrEmpty(loaderVersion) ? NeoForgeFor(ver) : loaderVersion;
                if (nv == null) throw new Exception("Nessuna versione di NeoForge per Minecraft " + ver + ".");
                used = nv;
                if (IsBeta(nv)) Log("Attenzione: per " + ver + " NeoForge è ancora in beta (" + nv + ").");
                string instPath = Path.Combine(dir, "neoforge-installer.jar");
                Log("Scarico l'installer di NeoForge " + nv + "...");
                Net.Download(NeoMaven + nv + "/neoforge-" + nv + "-installer.jar", instPath, Prog);
                Log("Eseguo l'installer di NeoForge (qualche minuto, scarica molte librerie)...");
                Progress(-1);
                int code = RunProcess(java, "-jar \"" + instPath + "\" --installServer", dir);
                if (code != 0) throw new Exception("L'installer di NeoForge è terminato con errore (" + code + ").");
                string argsRel = "libraries/net/neoforged/neoforge/" + nv + "/win_args.txt";
                if (!File.Exists(Path.Combine(dir, argsRel.Replace('/', '\\'))))
                    throw new Exception("NeoForge installato ma non trovo il file da avviare (" + argsRel + ").");
                mode = "args";
                target = argsRel;
                try { File.Delete(instPath); } catch { }
                try { File.Delete(instPath + ".log"); } catch { }
            }
            else throw new Exception("Tipo di server sconosciuto: " + type);
            return new[] { mode, target, used };
        }

        /// <summary>Cambia solo la versione del loader (Forge/NeoForge/Fabric) di un server già installato.</summary>
        public void ChangeLoader(AppConfig cfg, string loaderVersion)
        {
            if (!HasLoader(cfg.ServerType)) throw new Exception(cfg.ServerType + " non ha un loader da cambiare.");
            Log("=== Cambio " + LoaderName(cfg.ServerType) + " di " + cfg.DisplayName + " a " + loaderVersion + " ===");
            Log("Mondo, mod e impostazioni non vengono toccati.");
            string java = EnsureJava(JavaMajorFor(cfg.McVersion));
            string[] r = InstallLoader(cfg.ServerType, cfg.McVersion, cfg.ServerDir, loaderVersion, java);
            cfg.JavaPath = java;
            cfg.LaunchMode = r[0];
            cfg.LaunchTarget = r[1];
            cfg.LoaderVersion = r[2] ?? "";
            cfg.Save();
            Progress(100);
        }

        public static bool HasLoader(string type)
        {
            return type == "Fabric" || type == "Forge" || type == "NeoForge";
        }

        public static string LoaderName(string type)
        {
            return type == "Fabric" ? "Fabric loader" : type;
        }

        /// <summary>Versione del loader di un server installato: salvata, altrimenti letta dal file da avviare.</summary>
        public static string CurrentLoader(AppConfig cfg)
        {
            if (!string.IsNullOrEmpty(cfg.LoaderVersion)) return cfg.LoaderVersion;
            string t = (cfg.LaunchTarget ?? "").Replace('\\', '/');
            Match m;
            if (cfg.ServerType == "Forge")
            {
                m = Regex.Match(t, @"forge/[^/]+?-([^/]+)/");
                if (m.Success) return m.Groups[1].Value;
                m = Regex.Match(t, @"forge-[^-]+-([^-]+?)(-universal|-server|-shim)?\.jar$");
                if (m.Success) return m.Groups[1].Value;
            }
            if (cfg.ServerType == "NeoForge")
            {
                m = Regex.Match(t, @"neoforge/([^/]+)/");
                if (m.Success) return m.Groups[1].Value;
            }
            return null;
        }

        /// <summary>Versioni del loader disponibili per una versione di Minecraft (dalla più nuova) e quella consigliata.</summary>
        public static List<string> GetLoaderVersions(string type, string mc, out string recommended)
        {
            recommended = null;
            var list = new List<string>();
            if (type == "Forge")
            {
                var promos = J.O(J.P(Net.GetJson(ForgePromos), "promos"));
                if (promos != null && promos.ContainsKey(mc + "-recommended")) recommended = J.S(promos[mc + "-recommended"]);
                else if (promos != null && promos.ContainsKey(mc + "-latest")) recommended = J.S(promos[mc + "-latest"]);
                string xml = Net.GetString(ForgeMaven + "maven-metadata.xml");
                foreach (Match m in Regex.Matches(xml, "<version>([^<]+)</version>"))
                {
                    string v = m.Groups[1].Value;
                    if (!v.StartsWith(mc + "-")) continue;
                    string fv = v.Substring(mc.Length + 1);
                    if (fv.EndsWith("-" + mc)) fv = fv.Substring(0, fv.Length - mc.Length - 1);   // vecchie: 1.7.10-10.13.4.1614-1.7.10
                    if (fv.Length > 0 && char.IsDigit(fv[0]) && !list.Contains(fv)) list.Add(fv);
                }
            }
            else if (type == "NeoForge")
            {
                List<string> l;
                if (NeoBuilds().TryGetValue(mc, out l)) list.AddRange(l);
                recommended = NeoForgeFor(mc);
            }
            else if (type == "Fabric")
            {
                foreach (var v in J.A(Net.GetJson(FabricMeta + "/loader")) ?? new object[0])
                {
                    string s = J.S(J.P(v, "version"));
                    if (s == null) continue;
                    list.Add(s);
                    if (recommended == null && true.Equals(J.P(v, "stable"))) recommended = s;
                }
            }
            list.Sort(new VersionComparer());
            list.Reverse();
            if (recommended != null && !list.Contains(recommended)) list.Insert(0, recommended);
            return list;
        }

        public static bool IsBetaLoader(string v)
        {
            return IsBeta(v ?? "");
        }

        static string FirstStable(string url)
        {
            var arr = J.A(Net.GetJson(url));
            if (arr == null || arr.Length == 0) throw new Exception("Risposta Fabric non valida.");
            foreach (var v in arr)
                if (true.Equals(J.P(v, "stable"))) return J.S(J.P(v, "version"));
            return J.S(J.P(arr[0], "version"));
        }

        int RunProcess(string exe, string args, string dir)
        {
            var psi = new ProcessStartInfo(exe, args);
            psi.WorkingDirectory = dir;
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;
            using (var p = new Process())
            {
                p.StartInfo = psi;
                DataReceivedEventHandler h = (s, e) => { if (!string.IsNullOrEmpty(e.Data)) Log("  " + e.Data); };
                p.OutputDataReceived += h;
                p.ErrorDataReceived += h;
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                p.WaitForExit();
                return p.ExitCode;
            }
        }

        /// <summary>Se server.properties non esiste ancora, ne crea uno già alleggerito.</summary>
        static void EnsureLightProperties(string dir)
        {
            string f = Path.Combine(dir, "server.properties");
            if (File.Exists(f)) return;
            var sb = new StringBuilder();
            sb.AppendLine("#Creato da MineServer Manager - impostazioni leggere per mini PC");
            sb.AppendLine("motd=Server Minecraft");
            sb.AppendLine("max-players=10");
            sb.AppendLine("view-distance=7");
            sb.AppendLine("simulation-distance=5");
            sb.AppendLine("sync-chunk-writes=false");
            sb.AppendLine("network-compression-threshold=256");
            sb.AppendLine("entity-broadcast-range-percentage=75");
            sb.AppendLine("allow-flight=true");
            File.WriteAllText(f, sb.ToString(), new UTF8Encoding(false));
        }

        // ---------------------------------------------------------------- mod / plugin (Modrinth)

        static string JsonArr(IEnumerable<string> items)
        {
            return "[" + string.Join(",", items.Select(a => "\"" + a + "\"")) + "]";
        }

        public static List<ModHit> Search(string query, string type, string ver)
        {
            var facets = new List<string>();
            facets.Add("[" + string.Join(",", LoadersFor(type).Select(l => "\"categories:" + l + "\"")) + "]");
            facets.Add("[\"versions:" + ver + "\"]");
            if (type != "Paper")
            {
                facets.Add("[\"project_type:mod\"]");
                facets.Add("[\"server_side:required\",\"server_side:optional\"]");
            }
            string url = Modrinth + "/search?limit=40&index=relevance&query=" + Uri.EscapeDataString(query ?? "") +
                         "&facets=" + Uri.EscapeDataString("[" + string.Join(",", facets) + "]");
            var res = new List<ModHit>();
            foreach (var h in J.A(J.P(Net.GetJson(url), "hits")) ?? new object[0])
            {
                var m = new ModHit();
                m.Id = J.S(J.P(h, "project_id"));
                m.Slug = J.S(J.P(h, "slug"));
                m.Title = J.S(J.P(h, "title"));
                m.Description = J.S(J.P(h, "description"));
                object dl = J.P(h, "downloads");
                m.Downloads = dl == null ? 0 : Convert.ToInt64(dl);
                res.Add(m);
            }
            return res;
        }

        public bool InstallFromModrinth(string idOrSlug, string type, string ver, string serverDir, HashSet<string> visited)
        {
            if (visited == null) visited = new HashSet<string>();
            if (!visited.Add(idOrSlug)) return true;

            string url = Modrinth + "/project/" + Uri.EscapeDataString(idOrSlug) + "/version?loaders=" +
                         Uri.EscapeDataString(JsonArr(LoadersFor(type))) + "&game_versions=" +
                         Uri.EscapeDataString(JsonArr(new[] { ver }));
            object[] versions;
            try { versions = J.A(Net.GetJson(url)); }
            catch (WebException ex) { Log(idOrSlug + ": non trovato (" + ex.Message + ")"); return false; }

            if (versions == null || versions.Length == 0)
            {
                Log(idOrSlug + ": nessuna versione compatibile con " + type + " " + ver + ", saltato.");
                return false;
            }

            object chosen = versions[0];
            foreach (var v in versions)
                if (J.S(J.P(v, "version_type")) == "release") { chosen = v; break; }

            var files = J.A(J.P(chosen, "files"));
            if (files == null || files.Length == 0) return false;
            object f = files[0];
            foreach (var x in files)
                if (true.Equals(J.P(x, "primary"))) { f = x; break; }

            string fname = J.S(J.P(f, "filename"));
            string furl = J.S(J.P(f, "url"));
            string folder = Path.Combine(serverDir, AddonFolder(type));
            Directory.CreateDirectory(folder);
            string dest = Path.Combine(folder, fname);
            if (File.Exists(dest)) Log(fname + " già installata.");
            else
            {
                Log("Scarico " + fname + "...");
                Net.Download(furl, dest, Prog);
            }

            var deps = J.A(J.P(chosen, "dependencies"));
            if (deps != null)
                foreach (var d in deps)
                {
                    if (J.S(J.P(d, "dependency_type")) != "required") continue;
                    string pid = J.S(J.P(d, "project_id"));
                    if (string.IsNullOrEmpty(pid)) continue;
                    Log("  serve anche una dipendenza (" + pid + ")...");
                    try { InstallFromModrinth(pid, type, ver, serverDir, visited); }
                    catch (Exception ex) { Log("  dipendenza non installata: " + ex.Message); }
                }
            return true;
        }

        // ---------------------------------------------------------------- Geyser (Bedrock)

        public void InstallGeyser(string type, string ver, string dir)
        {
            string plat = type == "Paper" ? "spigot" : type == "Fabric" ? "fabric" : type == "NeoForge" ? "neoforge" : null;
            if (plat == null) { Log("Geyser non è disponibile per " + type + "."); return; }
            string folder = Path.Combine(dir, AddonFolder(type));
            Directory.CreateDirectory(folder);
            Log("Scarico Geyser + Floodgate (giocatori Bedrock)...");
            Log("Nota: Geyser supporta solo le versioni più recenti di Minecraft.");
            Net.Download(GeyserApi + "geyser/versions/latest/builds/latest/downloads/" + plat,
                Path.Combine(folder, "Geyser-" + plat + ".jar"), Prog);
            Net.Download(GeyserApi + "floodgate/versions/latest/builds/latest/downloads/" + plat,
                Path.Combine(folder, "floodgate-" + plat + ".jar"), Prog);
            if (type == "Fabric") InstallFromModrinth("fabric-api", type, ver, dir, null);
        }
    }
}
