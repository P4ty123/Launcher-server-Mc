using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace MineServer
{
    /// <summary>
    /// Test automatici eseguiti da GitHub Actions su un vero PC Windows.
    ///   --selftest risultati.txt              test rapidi (rete, mod, backup, priorità, interfaccia, aggiornamenti)
    ///   --selftest-e2e Paper risultati.txt    prova completa: installa, avvia, comandi, backup, arresto
    /// Il codice di uscita è 0 se tutto è andato bene.
    /// </summary>
    public static class SelfTest
    {
        static StreamWriter w;
        static int failures, total;

        static void Log(string s)
        {
            lock (typeof(SelfTest))
            {
                w.WriteLine(s);
                w.Flush();
            }
        }

        static void Check(string name, Func<bool> test)
        {
            total++;
            var sw = Stopwatch.StartNew();
            try
            {
                bool ok = test();
                Log((ok ? "[OK]    " : "[ERRORE] ") + name + "  (" + sw.Elapsed.TotalSeconds.ToString("0.0") + " s)");
                if (!ok) failures++;
            }
            catch (Exception ex)
            {
                Log("[ERRORE] " + name + "  ->  " + ex.GetType().Name + ": " + ex.Message);
                failures++;
            }
        }

        static int Finish()
        {
            Log("");
            Log(failures == 0
                ? "RISULTATO: tutti i " + total + " test superati"
                : "RISULTATO: " + failures + " test falliti su " + total);
            return failures == 0 ? 0 : 1;
        }

        static string TempDir()
        {
            string d = Path.Combine(Path.GetTempPath(), "mss-test-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(d);
            return d;
        }

        /// <summary>Simula un giocatore che prova a entrare e restituisce il messaggio con cui viene respinto.</summary>
        static string Login(int port, string name)
        {
            using (var c = new System.Net.Sockets.TcpClient("127.0.0.1", port))
            {
                c.ReceiveTimeout = 5000;
                var s = c.GetStream();
                var hs = new MemoryStream();
                McProto.WriteVarInt(hs, 767);
                McProto.WriteString(hs, "localhost");
                hs.WriteByte((byte)(port >> 8));
                hs.WriteByte((byte)(port & 0xFF));
                McProto.WriteVarInt(hs, 2);
                McProto.SendPacket(s, 0x00, hs.ToArray());
                var ls = new MemoryStream();
                McProto.WriteString(ls, name);
                ls.Write(new byte[16], 0, 16);                       // UUID
                McProto.SendPacket(s, 0x00, ls.ToArray());
                int id;
                var body = McProto.ReadPacket(s, 65536, out id);
                return id == 0x00 ? McProto.ReadString(body, 65536) : "(pacchetto " + id + ")";
            }
        }

        /// <summary>Crea un .jar/.zip finto con un solo file dentro.</summary>
        static void MakeJar(string path, string entry, string content)
        {
            if (File.Exists(path)) File.Delete(path);
            using (var z = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create))
            {
                var e = z.CreateEntry(entry);
                using (var sw = new StreamWriter(e.Open(), new UTF8Encoding(false))) sw.Write(content);
            }
        }

        static void MakeJarMulti(string path, params string[] nameContent)
        {
            if (File.Exists(path)) File.Delete(path);
            using (var z = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create))
                for (int i = 0; i + 1 < nameContent.Length; i += 2)
                {
                    var e = z.CreateEntry(nameContent[i]);
                    using (var sw = new StreamWriter(e.Open(), new UTF8Encoding(false))) sw.Write(nameContent[i + 1]);
                }
        }

        static Process Dummy()
        {
            var psi = new ProcessStartInfo("ping.exe", "-n 120 127.0.0.1");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            var p = Process.Start(psi);
            // GitHub Actions avvia i processi "sotto il normale": parto sempre da Normale
            p.PriorityClass = ProcessPriorityClass.Normal;
            return p;
        }

        // ================================================================== test rapidi

        public static int RunUnit(string outFile)
        {
            using (w = new StreamWriter(outFile, false, new UTF8Encoding(false)))
            {
                Log("MineServer Manager " + AppInfo.Version + " - test rapidi");
                Log("Windows " + Environment.OSVersion.Version + "   .NET " + Environment.Version +
                    "   CPU " + Environment.ProcessorCount + "   amministratore: " + PriorityManager.IsAdmin() +
                    "   priorità del test: " + PriorityManager.CurrentClassName(Process.GetCurrentProcess().Id));
                Log("");

                Check("Confronto versioni", () =>
                {
                    var c = new VersionComparer();
                    return c.Compare("1.21.10", "1.21.9") > 0 && c.Compare("26.1", "1.21.10") > 0 &&
                           c.Compare("1.0.0", "1.0") == 0 && c.Compare("1.0.1", "1.0.0") > 0;
                });

                foreach (var t in Installer.Types)
                {
                    string tt = t;
                    Check("Elenco versioni " + tt, () =>
                    {
                        var l = Installer.GetVersions(tt);
                        Log("         " + l.Count + " versioni, la più recente: " + (l.Count > 0 ? l[0] : "-"));
                        return l.Count > 0;
                    });
                }

                Check("Versione di Java richiesta", () =>
                {
                    string v = Installer.GetVersions("Vanilla")[0];
                    int j = Installer.JavaMajorFor(v);
                    Log("         Minecraft " + v + " -> Java " + j);
                    return j >= 17;
                });

                Check("Ricerca mod su Modrinth (Fabric)", () =>
                {
                    string v = Installer.GetVersions("Fabric")[0];
                    var r = Installer.Search("lithium", "Fabric", v);
                    Log("         " + r.Count + " risultati per " + v);
                    return r.Count > 0;
                });

                Check("Ricerca plugin su Modrinth (Paper)", () =>
                {
                    string v = Installer.GetVersions("Paper")[0];
                    var r = Installer.Search("chunky", "Paper", v);
                    Log("         " + r.Count + " risultati per " + v);
                    return r.Count > 0;
                });

                Check("Lettura/scrittura server.properties", () =>
                {
                    string d = TempDir();
                    var list = new List<KeyValuePair<string, string>>();
                    list.Add(new KeyValuePair<string, string>("motd", "Ciao è un test"));
                    list.Add(new KeyValuePair<string, string>("view-distance", "7"));
                    Props.Write(d, list);
                    bool ok = Props.Read(d).Count == 2 && Props.Get(d, "motd") == "Ciao è un test" &&
                              Props.Get(d, "view-distance") == "7";
                    Directory.Delete(d, true);
                    return ok;
                });

                Check("Backup e ripristino di un mondo", () =>
                {
                    string d = TempDir();
                    var cfg = new AppConfig();
                    cfg.ServerDir = d;
                    cfg.BackupKeep = 3;
                    Directory.CreateDirectory(Path.Combine(d, "world", "region"));
                    Directory.CreateDirectory(Path.Combine(d, "world_nether"));
                    var data = new byte[300000];
                    new Random(1).NextBytes(data);
                    File.WriteAllBytes(Path.Combine(d, "world", "region", "r.0.0.mca"), data);
                    File.WriteAllText(Path.Combine(d, "world", "level.dat"), "dati");
                    File.WriteAllText(Path.Combine(d, "world", "session.lock"), "x");
                    File.WriteAllText(Path.Combine(d, "world_nether", "level.dat"), "nether");

                    string zip = Backup.Run(cfg, new ServerProcess(cfg), s => Log("         " + s));
                    Directory.Delete(Path.Combine(d, "world"), true);
                    Directory.Delete(Path.Combine(d, "world_nether"), true);
                    Backup.Restore(cfg, zip);
                    bool ok = File.ReadAllBytes(Path.Combine(d, "world", "region", "r.0.0.mca")).SequenceEqual(data) &&
                              File.ReadAllText(Path.Combine(d, "world_nether", "level.dat")) == "nether" &&
                              !File.Exists(Path.Combine(d, "world", "session.lock"));
                    File.Delete(zip);
                    Directory.Delete(d, true);
                    return ok;
                });

                Check("Priorità del server: Alta + disco/RAM prioritari", () =>
                {
                    using (var p = Dummy())
                    {
                        string warn = PriorityManager.ApplyToServer(p.Id, "High", true);
                        string now = PriorityManager.CurrentClassName(p.Id);
                        Log("         priorità ottenuta: " + now + (warn != null ? "  (" + warn + ")" : ""));
                        try { p.Kill(); } catch { }
                        return warn == null && now == "Alta";
                    }
                });

                Check("Priorità del server: Tempo reale (richiede admin)", () =>
                {
                    using (var p = Dummy())
                    {
                        string warn = PriorityManager.ApplyToServer(p.Id, "RealTime", false);
                        string now = PriorityManager.CurrentClassName(p.Id);
                        Log("         priorità ottenuta: " + now);
                        try { p.Kill(); } catch { }
                        return PriorityManager.IsAdmin() ? now == "Tempo reale" : warn != null;
                    }
                });

                Check("Modalità server dedicato: abbassa e ripristina gli altri processi", () =>
                {
                    using (var p = Dummy())
                    {
                        Thread.Sleep(300);
                        var pm = new PriorityManager();
                        pm.Enabled = true;
                        pm.Aggressive = false;
                        pm.ApplyAll(pid => false, false);
                        string lowered = PriorityManager.CurrentClassName(p.Id);
                        Log("         processi abbassati: " + pm.LoweredCount + ", non modificabili: " + pm.SkippedCount +
                            ", processo di prova: " + lowered);
                        pm.Enabled = false;
                        pm.RestoreAll();
                        string restored = PriorityManager.CurrentClassName(p.Id);
                        Log("         dopo il ripristino: " + restored);
                        try { p.Kill(); } catch { }
                        return lowered == "Sotto il normale" && restored == "Normale";
                    }
                });

                Check("Modalità server dedicato: intensità Massima", () =>
                {
                    using (var p = Dummy())
                    {
                        Thread.Sleep(300);
                        var pm = new PriorityManager();
                        pm.Enabled = true;
                        pm.Aggressive = true;
                        pm.ApplyAll(pid => false, false);
                        string lowered = PriorityManager.CurrentClassName(p.Id);
                        pm.Enabled = false;
                        pm.RestoreAll();
                        string restored = PriorityManager.CurrentClassName(p.Id);
                        Log("         processo di prova: " + lowered + " -> " + restored);
                        try { p.Kill(); } catch { }
                        return lowered == "Bassa" && restored == "Normale";
                    }
                });

                Check("Interfaccia grafica (apertura di tutte le schede)", () =>
                {
                    using (var f = new MainForm(false, false))
                    {
                        f.Show();
                        Application.DoEvents();
                        var tabs = f.Controls.OfType<TabControl>().First();
                        for (int i = 0; i < tabs.TabCount; i++)
                        {
                            tabs.SelectedIndex = i;
                            Application.DoEvents();
                        }
                        Log("         " + tabs.TabCount + " schede aperte senza errori");
                        // modalità notte: avanti e indietro, su tutte le schede
                        f.SetTheme("dark");
                        for (int i = 0; i < tabs.TabCount; i++) { tabs.SelectedIndex = i; Application.DoEvents(); }
                        bool darkOk = Theme.Dark && f.BackColor == Theme.Back;
                        f.SetTheme("light");
                        Application.DoEvents();
                        bool lightOk = !Theme.Dark && f.BackColor == System.Drawing.SystemColors.Control;
                        f.SetTheme("auto");
                        Log("         modalità notte: scura " + (darkOk ? "ok" : "NO") + ", chiara " + (lightOk ? "ok" : "NO"));
                        f.Close();
                        Application.DoEvents();
                        return tabs.TabCount == 9 && darkOk && lightOk;
                    }
                });

                Check("playit.gg: scarica il programma e contatta il servizio", () =>
                {
                    var pa = new PlayitAgent();
                    pa.Log = s => Log("         " + s);
                    pa.EnsureBinary(null);
                    var psi = new ProcessStartInfo(Path.Combine(PlayitAgent.Dir, "playitd.exe"), "--help");
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    psi.RedirectStandardOutput = true;
                    psi.RedirectStandardError = true;
                    string help;
                    int code;
                    using (var p = Process.Start(psi))
                    {
                        help = p.StandardOutput.ReadToEnd();
                        p.WaitForExit(20000);
                        code = p.ExitCode;
                    }
                    bool argsOk = help.Contains("--secret") && help.Contains("--socket-path") && help.Contains("--log-path");
                    Log("         playitd.exe --help: codice " + code + ", opzioni attese presenti: " + argsOk);
                    var body = new Dictionary<string, object>();
                    body["code"] = Guid.NewGuid().ToString("N").Substring(0, 10);
                    body["agent_type"] = "self-managed";
                    body["version"] = "MineServer Manager test";
                    string txt = Net.PostString("https://api.playit.gg/claim/setup", Net.ToJson(body), null);
                    Log("         api.playit.gg/claim/setup -> " + txt);
                    return code == 0 && argsOk && J.S(J.P(Net.ParseJson(txt), "status")) == "success";
                });

                Check("Controllo aggiornamenti su GitHub", () =>
                {
                    try
                    {
                        var u = Updater.CheckLatest();
                        Log("         ultima versione pubblicata: " + u.Version + (u.ExeUrl != null ? " (con exe)" : " (senza exe)"));
                        return true;
                    }
                    catch (WebException ex)
                    {
                        var r = ex.Response as HttpWebResponse;
                        if (r != null && (int)r.StatusCode == 403)
                        {
                            Log("         limite di richieste dell'API GitHub raggiunto (normale sui PC condivisi di GitHub)");
                            return true;
                        }
                        if (r != null && r.StatusCode == HttpStatusCode.NotFound)
                        {
                            Log("         nessuna versione pubblicata ancora (normale al primo giro)");
                            return true;
                        }
                        throw;
                    }
                    catch (Exception ex)
                    {
                        if (!ex.Message.StartsWith("Nessuna versione")) throw;
                        Log("         nessuna versione pubblicata ancora (normale al primo giro)");
                        return true;
                    }
                });

                Check("Pausa automatica: lista server, risveglio Java e Bedrock", () =>
                {
                    var wl = new WakeListener();
                    string woke = null;
                    var ev = new ManualResetEvent(false);
                    wl.WakeRequested = who => { woke = who; ev.Set(); };
                    wl.CanWake = n => n != "Intruso";
                    wl.MaxPlayers = () => 2;
                    wl.Start(25599, 19199);
                    try
                    {
                        // il controllo "la porta risponde?" non deve svegliare il server
                        bool answers = wl.Answers();
                        Thread.Sleep(300);
                        Log("         controllo della porta: " + (answers ? "risponde" : "NON risponde") + (woke != null ? "  (ERRORE: ha svegliato il server)" : ""));
                        if (!answers || woke != null) return false;
                        int online = McProto.QueryPlayers(25599, 5000);
                        Log("         lista server: " + online + " giocatori");
                        // come exaroton: al posto dei giocatori la scritta "In pausa" (versione diversa = protocollo -1)
                        string st = McProto.QueryStatus(25599, 5000) ?? "";
                        Log("         stato in pausa: " + st);
                        bool tag = st.Contains("In pausa") && st.Contains("\"protocol\":-1") && st.Contains("\"max\":2");

                        // Bedrock: Unconnected Ping -> Pong
                        bool pong;
                        using (var u = new System.Net.Sockets.UdpClient())
                        {
                            u.Client.ReceiveTimeout = 5000;
                            var ping = new byte[33];
                            ping[0] = 0x01;
                            u.Send(ping, ping.Length, "127.0.0.1", 19199);
                            var from = new IPEndPoint(IPAddress.Any, 0);
                            var r = u.Receive(ref from);
                            pong = r.Length > 35 && r[0] == 0x1C && Encoding.UTF8.GetString(r, 35, r.Length - 35).StartsWith("MCPE;");
                        }
                        Log("         risposta Bedrock: " + pong);

                        string kickIntruso = Login(25599, "Intruso");
                        bool notWoken = !ev.WaitOne(1000);
                        string kick = Login(25599, "Tester");
                        bool woken = ev.WaitOne(5000);
                        Log("         non in whitelist: " + kickIntruso);
                        Log("         messaggio al giocatore: " + kick + "   risvegliato da: " + woke);
                        return online == 0 && tag && McText.HasMagic("&c&kxx") && !McText.HasMagic("&cxx") &&
                               pong && notWoken && woken && woke == "Tester" &&
                               kick.Contains("accendendo") && kickIntruso.Contains("whitelist");
                    }
                    finally { wl.Stop(); }
                });

                Check("Pausa automatica: il giocatore aspetta ed entra da solo quando il server è pronto", () =>
                {
                    const int port = 25598;
                    var wl = new WakeListener();
                    bool ready = false;
                    string gotName = null;
                    System.Net.Sockets.TcpListener fake = null;
                    var fakeDone = new ManualResetEvent(false);
                    wl.AutoJoin = () => true;
                    wl.ServerReady = () => ready;
                    wl.Log = m => Log("         [pausa] " + m);
                    wl.WakeRequested = who =>
                    {
                        // come MainForm.WakeUp: chiude l'ascolto e "accende" il server (qui un server finto, pronto dopo 6 s)
                        wl.Stop();
                        new Thread(() =>
                        {
                            Thread.Sleep(1500);
                            fake = new System.Net.Sockets.TcpListener(IPAddress.Loopback, port);
                            fake.Start();
                            Thread.Sleep(4500);
                            ready = true;
                            try
                            {
                                using (var sc = fake.AcceptTcpClient())
                                {
                                    sc.ReceiveTimeout = 5000;
                                    var ss = sc.GetStream();
                                    int id;
                                    McProto.ReadPacket(ss, 4096, out id);                       // handshake
                                    var ls = McProto.ReadPacket(ss, 4096, out id);              // login start
                                    gotName = McProto.ReadString(ls, 64);
                                    McProto.SendPacket(ss, 0x00, McProto.StringBody("{\"text\":\"server vero\"}"));
                                }
                            }
                            catch { }
                            fakeDone.Set();
                        }) { IsBackground = true }.Start();
                    };
                    wl.Start(port, 0);
                    try
                    {
                        int waits = 0;
                        string result = null;
                        using (var c = new System.Net.Sockets.TcpClient("127.0.0.1", port))
                        {
                            c.ReceiveTimeout = 15000;
                            var s = c.GetStream();
                            var hs = new MemoryStream();
                            McProto.WriteVarInt(hs, 767);
                            McProto.WriteString(hs, "localhost");
                            hs.WriteByte((byte)(port >> 8));
                            hs.WriteByte((byte)(port & 0xFF));
                            McProto.WriteVarInt(hs, 2);
                            McProto.SendPacket(s, 0x00, hs.ToArray());
                            var ls = new MemoryStream();
                            McProto.WriteString(ls, "Tester");
                            ls.Write(new byte[16], 0, 16);
                            McProto.SendPacket(s, 0x00, ls.ToArray());
                            while (result == null)
                            {
                                int id;
                                var body = McProto.ReadPacket(s, 65536, out id);
                                if (id == 0x04)
                                {
                                    waits++;
                                    int mid = McProto.ReadVarInt(body);
                                    var resp = new MemoryStream();
                                    McProto.WriteVarInt(resp, mid);
                                    resp.WriteByte(0);                                  // "non capito", come il gioco
                                    McProto.SendPacket(s, 0x02, resp.ToArray());
                                }
                                else result = id == 0x00 ? McProto.ReadString(body, 65536) : "(pacchetto " + id + ")";
                            }
                        }
                        fakeDone.WaitOne(5000);
                        Log("         attese: " + waits + ", risposta: " + result + ", il server vero ha visto: " + gotName);
                        return waits >= 1 && result.Contains("server vero") && gotName == "Tester";
                    }
                    finally { wl.Stop(); try { if (fake != null) fake.Stop(); } catch { } }
                });

                Check("Mod mancanti riconosciute nel log (Forge e Fabric)", () =>
                {
                    string a = ServerProcess.MissingId("\tMod ID: 'geckolib', Requested by: 'ribbits', Expected range: '[4.4.5,)', Actual version: '[MISSING]'");
                    string b = ServerProcess.MissingId(" - Mod 'Ribbits' (ribbits) 3.0.4 requires version 4.4.5 or later of mod 'GeckoLib' (geckolib), which is missing!");
                    string c = ServerProcess.MissingId(" - Mod 'Foo' (foo) 1.0 requires any version of architectury, which is missing!");
                    string d = ServerProcess.MissingId("[18:43:07] [main/INFO] Found 15 dependencies adding them to mods collection");
                    Log("         " + a + ", " + b + ", " + c + ", " + (d ?? "(niente)"));
                    return a == "geckolib" && b == "geckolib" && c == "architectury" && d == null;
                });

                Check("Personalizza: colori, descrizione in server.properties, logo 64x64", () =>
                {
                    string comp = McText.ToComponent("&eCiao &b&lMarco&r \"ok\" &7{x}");
                    Log("         tellraw: " + comp);
                    bool ok = comp == "[\"\",{\"text\":\"Ciao \",\"color\":\"yellow\"},{\"text\":\"Marco\",\"color\":\"aqua\",\"bold\":true}," +
                                      "{\"text\":\" \\\"ok\\\" \"},{\"text\":\"{x}\",\"color\":\"gray\"}]";
                    ok = ok && McText.ToSection("&6Oro & basta &zx") == "§6Oro & basta &zx";
                    ok = ok && McText.Plain("&6&lCiao &rmondo") == "Ciao mondo";
                    ok = ok && McText.Fill("{giocatore} {online}/{max}", "Bob", "2", "20") == "Bob 2/20";

                    string d = TempDir();
                    var list = new List<KeyValuePair<string, string>>();
                    list.Add(new KeyValuePair<string, string>("view-distance", "7"));
                    list.Add(new KeyValuePair<string, string>("motd", "A Minecraft Server"));
                    Props.Write(d, list);
                    McText.SetMotd(d, "&6&lCasa è bella", "&bSeconda \\ riga");
                    McText.SetProp(d, "max-players", "12");
                    string raw = Props.Get(d, "motd");
                    string l1, l2;
                    McText.GetMotd(d, out l1, out l2);
                    Log("         motd scritto: " + raw);
                    ok = ok && raw == "\\u00A76\\u00A7lCasa \\u00E8 bella\\n\\u00A7bSeconda \\\\ riga" &&
                         l1 == "&6&lCasa è bella" && l2 == "&bSeconda \\ riga" &&
                         Props.Get(d, "view-distance") == "7" && Props.Get(d, "max-players") == "12";

                    using (var big = new System.Drawing.Bitmap(300, 200))
                    using (var icon = McText.MakeIcon(big))
                    {
                        string f = Path.Combine(d, "server-icon.png");
                        icon.Save(f, System.Drawing.Imaging.ImageFormat.Png);
                        using (var back = McText.LoadImage(f)) ok = ok && back.Width == 64 && back.Height == 64;
                    }
                    return ok;
                });

                Check("Più server: profili, vecchia configurazione, riavvio dopo aggiornamento", () =>
                {
                    // vecchio config.ini (fino alla 1.3) -> server n. 1
                    var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    d["ServerType"] = "Fabric"; d["McVersion"] = "1.21.10"; d["ServerDir"] = @"C:\x\server-fabric";
                    d["Installed"] = "True"; d["RamGB"] = "8"; d["StartServerOnLaunch"] = "True"; d["IdleSleep"] = "True";
                    d["WelcomeMsg"] = "&eCiao {giocatore}"; d["BoostEnabled"] = "True";
                    var c = AppConfig.FromLegacy(d);
                    bool ok = c.Id == 1 && c.ServerType == "Fabric" && c.RamGB == 8 && c.AutoStart && c.IdleSleep &&
                              c.WelcomeMsg == "&eCiao {giocatore}" && c.BackupDir.EndsWith("backup");

                    // salvataggio e rilettura di un profilo
                    var t = new AppConfig();
                    t.Id = 9000 + new Random().Next(999);
                    t.Name = "Prova = test"; t.ServerType = "Paper"; t.RamGB = 3; t.AutoStart = true; t.LeaveMsg = "riga1\nriga2";
                    t.Save();
                    string f = Path.Combine(AppConfig.ServersDir, t.Id + ".ini");
                    var back = AppConfig.LoadFile(f);
                    t.DeleteFile();
                    ok = ok && back != null && back.Name == "Prova = test" && back.RamGB == 3 && back.AutoStart &&
                         back.LeaveMsg == "riga1 riga2" && back.BackupDir.EndsWith("backup-" + t.Id) && !File.Exists(f);
                    Log("         profilo salvato e riletto: " + (back != null ? back.DisplayName : "-"));

                    // riaccensione dopo l'aggiornamento: nuovo formato e formato delle versioni vecchie
                    Updater.SetStartServerFlag("1,3");
                    string ids = Updater.ConsumeStartServerFlag();
                    string flagFile = Path.Combine(Path.GetTempPath(), "mineserver_avvia_server.flag");
                    File.WriteAllText(flagFile, DateTime.Now.ToString("o"));
                    string old = Updater.ConsumeStartServerFlag();
                    string none = Updater.ConsumeStartServerFlag();
                    Log("         flag: nuovo=" + ids + "  vecchio=" + old + "  vuoto=" + (none ?? "null"));
                    return ok && ids == "1,3" && old == "*" && none == null;
                });

                Check("Più server: porte diverse, Geyser, riconoscimento dei server esistenti", () =>
                {
                    string root = TempDir();
                    var all = new List<AppConfig>();
                    for (int i = 0; i < 3; i++)
                    {
                        var c = new AppConfig();
                        c.Id = i + 1;
                        c.Installed = true;
                        c.ServerDir = Path.Combine(root, "s" + i);
                        Directory.CreateDirectory(c.ServerDir);
                        all.Add(c);
                    }
                    McText.SetProp(all[0].ServerDir, "server-port", "25565");
                    McText.SetProp(all[1].ServerDir, "server-port", "25566");
                    // il terzo non ha ancora server.properties: porta predefinita 25565, deve averne una libera
                    int free = ServerTools.NextFreePort(all, all[2]);
                    bool ok = free == 25567 && ServerTools.BedrockPort(all[1]) == 19133;

                    var s0 = new ServerSlot(all[0]);
                    var s2 = new ServerSlot(all[2]);
                    s0.Sleeping = true;   // attivo (in pausa)
                    ok = ok && ServerTools.PortConflict(s2, new[] { s0, s2 }) == s0;
                    McText.SetProp(all[2].ServerDir, "server-port", free.ToString());
                    ok = ok && ServerTools.PortConflict(s2, new[] { s0, s2 }) == null;

                    // Geyser: cambia solo la porta della sezione bedrock
                    string gdir = Path.Combine(all[0].ServerDir, "plugins", "Geyser-Spigot");
                    Directory.CreateDirectory(gdir);
                    string yml = Path.Combine(gdir, "config.yml");
                    File.WriteAllText(yml, "bedrock:\n  address: 0.0.0.0\n  # porta\n  port: 19132\n  clone-remote-port: false\nremote:\n  port: 25565\n");
                    bool changed = ServerTools.SetGeyserPort(yml, 19133);
                    string y = File.ReadAllText(yml).Replace("\r\n", "\n");   // su Windows il file torna con \r\n
                    ok = ok && changed && y.Contains("  port: 19133") && y.Contains("remote:\n  port: 25565") &&
                         ServerTools.GeyserConfigs(all[0].ServerDir).Count == 1 && !ServerTools.SetGeyserPort(yml, 19133);

                    // riconoscimento: Paper (server.jar + plugins), Fabric, Forge moderno, cartella vuota
                    string paper = Path.Combine(root, "paper");
                    Directory.CreateDirectory(Path.Combine(paper, "plugins"));
                    Directory.CreateDirectory(Path.Combine(paper, "versions", "1.21.10"));
                    File.WriteAllText(Path.Combine(paper, "server.jar"), "non un vero jar");
                    var dp = ServerTools.Detect(paper);
                    string fabric = Path.Combine(root, "fabric");
                    Directory.CreateDirectory(Path.Combine(fabric, "libraries", "net", "minecraft", "server", "1.20.4"));
                    File.WriteAllText(Path.Combine(fabric, "fabric-server-launch.jar"), "x");
                    var df = ServerTools.Detect(fabric);
                    string forge = Path.Combine(root, "forge");
                    string fl = Path.Combine(forge, "libraries", "net", "minecraftforge", "forge", "1.20.1-47.3.0");
                    Directory.CreateDirectory(fl);
                    File.WriteAllText(Path.Combine(fl, "win_args.txt"), "x");
                    var dg = ServerTools.Detect(forge);
                    var de = ServerTools.Detect(TempDir());
                    Log("         Paper: " + dp.Type + " " + dp.Version + "  Fabric: " + df.Type + " " + df.Version +
                        "  Forge: " + dg.Type + " " + dg.Version + " (" + dg.Mode + ")  vuota: " + (de.Error != null));
                    ok = ok && dp.Type == "Paper" && dp.Version == "1.21.10" && df.Type == "Fabric" && df.Version == "1.20.4" &&
                         dg.Type == "Forge" && dg.Version == "1.20.1" && dg.Mode == "args" && dg.Target.EndsWith("win_args.txt") &&
                         de.Error != null;
                    ok = ok && ServerTools.TotalRamGB() > 0;
                    Log("         RAM del PC: " + ServerTools.TotalRamGB() + " GB");
                    return ok;
                });

                Check("Crash di Forge che resta appeso + mod client nel crash report (Oculus)", () =>
                {
                    bool f1 = ServerProcess.IsFatalStartLine("[19:52:42] [main/ERROR] [minecraft/Main]: Failed to start the minecraft server");
                    bool f2 = ServerProcess.IsFatalStartLine("[19:52:42] [main/FATAL] [ne.mi.se.lo.ServerModLoader/]: Crash report saved to .\\crash-reports\\crash.txt");
                    bool f3 = !ServerProcess.IsFatalStartLine("[19:52:42] [main/INFO]: Done (12.3s)! For help, type \"help\"");
                    string d = TempDir();
                    string mods = Path.Combine(d, "mods");
                    Directory.CreateDirectory(mods);
                    MakeJar(Path.Combine(mods, "oculus-mc1.20.1-1.8.0.jar"), "META-INF/mods.toml", "modLoader=\"javafml\"\n[[mods]]\nmodId=\"oculus\"\n");
                    MakeJar(Path.Combine(mods, "create-1.20.1-0.5.1.j.jar"), "META-INF/mods.toml", "modLoader=\"javafml\"\n[[mods]]\nmodId=\"create\"\n");
                    var log = new List<string> {
                        "-- MOD oculus --",
                        "Details:",
                        "\tMod File: /C:/MineServerManager/server-forge/mods/oculus-mc1.20.1-1.8.0.jar",
                        "\tFailure message: Oculus (oculus) has failed to load correctly",
                        "\t\tjava.lang.RuntimeException: Attempted to load class net/minecraft/client/gui/screens/Screen for invalid dist DEDICATED_SERVER",
                        "\tMod Version: 1.8.0",
                        "\tcreate-1.20.1-0.5.1.j.jar                         |Create                        |create                        |0.5.1.j             |COMMON_SET|Manifest: NOSIGNATURE",
                        "[19:52:42] [main/ERROR] [minecraft/Main]: Failed to start the minecraft server" };
                    var sus = ModCheck.SuspectsFromCrash(log, d);
                    Log("         fatale: " + f1 + " " + f2 + " " + f3 + "; sospette: " + string.Join(", ", sus));
                    return f1 && f2 && f3 && sus.Count == 1 && sus[0] == "oculus-mc1.20.1-1.8.0.jar";
                });

                Check("Versioni di Forge/NeoForge/Fabric e versione installata", () =>
                {
                    string rf, rn, rb;
                    var f = Installer.GetLoaderVersions("Forge", "1.20.1", out rf);
                    var n = Installer.GetLoaderVersions("NeoForge", "1.21.1", out rn);
                    var b = Installer.GetLoaderVersions("Fabric", "1.21.1", out rb);
                    Log("         Forge 1.20.1: " + f.Count + " (consigliata " + rf + ", es. " + string.Join(", ", f.Take(4)) + ")");
                    Log("         NeoForge 1.21.1: " + n.Count + " (consigliata " + rn + "), Fabric: " + b.Count + " (consigliata " + rb + ")");
                    var c = new AppConfig();
                    c.ServerType = "Forge";
                    c.LaunchTarget = "libraries/net/minecraftforge/forge/1.20.1-47.4.28/win_args.txt";
                    bool p1 = Installer.CurrentLoader(c) == "47.4.28";
                    c.LaunchTarget = "forge-1.16.5-36.2.39.jar";
                    bool p2 = Installer.CurrentLoader(c) == "36.2.39";
                    c.ServerType = "NeoForge";
                    c.LaunchTarget = "libraries/net/neoforged/neoforge/21.1.77/win_args.txt";
                    bool p3 = Installer.CurrentLoader(c) == "21.1.77";
                    Log("         lettura versione installata: " + p1 + " " + p2 + " " + p3);
                    return f.Contains("47.2.0") && f.Contains("47.4.28") && rf != null && n.Count > 5 && rn != null && b.Count > 5 && rb != null && p1 && p2 && p3;
                });

                Check("NeoForge: versioni di Minecraft dalle build", () =>
                {
                    bool ok = Installer.NeoForgeMc("21.1.77") == "1.21.1" && Installer.NeoForgeMc("20.4.237") == "1.20.4" &&
                              Installer.NeoForgeMc("21.0.10-beta") == "1.21" && Installer.NeoForgeMc("26.1.0.5") == "26.1" &&
                              Installer.NeoForgeMc("26.1.2.3") == "26.1.2";
                    var v = Installer.GetVersions("NeoForge");
                    string b = v.Contains("1.21.1") ? Installer.NeoForgeFor("1.21.1") : null;
                    Log("         " + v.Count + " versioni (es. " + string.Join(", ", v.Take(5)) + "); per 1.21.1 uso NeoForge " + b);
                    return ok && v.Contains("1.21.1") && b != null && b.StartsWith("21.1.");
                });

                Check("Mod solo client: metadati, elenco noto, sposta e rimetti, crash", () =>
                {
                    string d = TempDir();
                    string mods = Path.Combine(d, "mods");
                    Directory.CreateDirectory(mods);
                    MakeJar(Path.Combine(mods, "graficafabric.jar"), "fabric.mod.json", "{\"id\":\"graficafabric\",\"name\":\"Grafica\",\"environment\":\"client\"}");
                    MakeJar(Path.Combine(mods, "utilefabric.jar"), "fabric.mod.json", "{\"id\":\"utile\",\"name\":\"Utile\",\"environment\":\"*\"}");
                    MakeJar(Path.Combine(mods, "menuforge.jar"), "META-INF/mods.toml", "modLoader=\"javafml\"\nclientSideOnly=true\n[[mods]]\nmodId=\"menuforge\"\ndisplayName=\"Menu\"\n");
                    MakeJar(Path.Combine(mods, "oculus-1.20.1.jar"), "META-INF/mods.toml", "modLoader=\"javafml\"\n[[mods]]\nmodId=\"oculus\"\n");
                    MakeJar(Path.Combine(mods, "macchine.jar"), "META-INF/neoforge.mods.toml", "modLoader=\"javafml\"\n[[mods]]\nmodId=\"macchine\"\ndisplayName=\"Macchine\"\n");
                    var all = ModCheck.Scan(mods, false, null);
                    var client = all.Where(m => m.ClientOnly).Select(m => m.File).OrderBy(x => x).ToList();
                    Log("         solo client: " + string.Join(", ", client));
                    bool ok = client.SequenceEqual(new[] { "graficafabric.jar", "menuforge.jar", "oculus-1.20.1.jar" }) &&
                              all.First(m => m.File == "macchine.jar").Loader == "neoforge";
                    int moved = ModCheck.Disable(d, client);
                    ok = ok && moved == 3 && Directory.GetFiles(mods).Length == 2 && ModCheck.DisabledFiles(d).Length == 3;
                    int back = ModCheck.Enable(d, new[] { "menuforge.jar" });
                    ok = ok && back == 1 && File.Exists(Path.Combine(mods, "menuforge.jar"));
                    var lines = new List<string>
                    {
                        "[main/ERROR] [net.minecraftforge.fml.loading.RuntimeDistCleaner/DISTXFORM]: Attempted to load class net/minecraft/client/gui/screens/Screen for invalid dist DEDICATED_SERVER",
                        "\tat TRANSFORMER/menuforge@1.0/com.example.menu.Hook.<init>(Hook.java:12)"
                    };
                    var sus = ModCheck.SuspectsFromCrash(lines, d);
                    var none = ModCheck.SuspectsFromCrash(new List<string> { "java.lang.OutOfMemoryError: Java heap space" }, d);
                    Log("         dal crash: " + string.Join(", ", sus));
                    return ok && sus.Count == 1 && sus[0] == "menuforge.jar" && none.Count == 0;
                });

                Check("Mod: solo client / solo server / entrambi senza sbagliare (fonti in disaccordo = resta sul server)", () =>
                {
                    string d = TempDir();
                    string mods = Path.Combine(d, "mods");
                    Directory.CreateDirectory(mods);
                    // nell'elenco noto ma aggiunge ricette: NON va tolta
                    MakeJarMulti(Path.Combine(mods, "neat-1.jar"), "META-INF/mods.toml", "modLoader=\"javafml\"\n[[mods]]\nmodId=\"neat\"\n",
                                 "data/neat/recipes/barra.json", "{}");
                    // nell'elenco noto, Fabric senza environment ma con avvio "main": NON va tolta
                    MakeJar(Path.Combine(mods, "freecam-f.jar"), "fabric.mod.json", "{\"id\":\"freecam\",\"entrypoints\":{\"main\":[\"a.B\"]}}");
                    // solo server dichiarato
                    MakeJar(Path.Combine(mods, "backupserver.jar"), "fabric.mod.json", "{\"id\":\"backupserver\",\"environment\":\"server\"}");
                    // aggiunge blocchi
                    MakeJarMulti(Path.Combine(mods, "blocchi.jar"), "fabric.mod.json", "{\"id\":\"blocchi\",\"environment\":\"*\"}",
                                 "assets/blocchi/blockstates/pietra.json", "{}");
                    // dichiarata solo client: sicura
                    MakeJar(Path.Combine(mods, "hud.jar"), "fabric.mod.json", "{\"id\":\"hud\",\"environment\":\"client\"}");
                    // nell'elenco, nessun contenuto: probabile (non spuntata)
                    MakeJar(Path.Combine(mods, "zoomify-2.jar"), "fabric.mod.json", "{\"id\":\"zoomify\",\"entrypoints\":{\"client\":[\"z.Z\"]}}");
                    var all = ModCheck.Scan(mods, false, null).ToDictionary(m => m.File);
                    foreach (var m in all.Values) Log("         " + m.File + ": " + m.Side + (m.Note.Length > 0 ? " — " + m.Note : ""));
                    return !all["neat-1.jar"].ClientOnly && all["neat-1.jar"].Note.Length > 0 &&
                           !all["freecam-f.jar"].ClientOnly && all["freecam-f.jar"].Note.Length > 0 &&
                           all["backupserver.jar"].ServerOnly && !all["backupserver.jar"].ClientOnly &&
                           all["blocchi.jar"].AddsContent && all["blocchi.jar"].Side == "server e gioco" &&
                           all["hud.jar"].ClientOnly && all["hud.jar"].Sure &&
                           all["zoomify-2.jar"].ClientOnly && !all["zoomify-2.jar"].Sure;
                });

                Check("Firewall: lettura delle regole e porte da aprire (solo TCP per Java)", () =>
                {
                    bool ok = SystemTweaks.RuleAllows("v2.30|Action=Allow|Active=TRUE|Dir=In|Protocol=6|LPort=25565,12458|Name=Minecraft Server TCP|", 12458, true) &&
                              SystemTweaks.RuleAllows("v2.30|Action=Allow|Active=TRUE|Dir=In|Protocol=6|LPort=12000-13000|Name=x|", 12458, true) &&
                              !SystemTweaks.RuleAllows("v2.30|Action=Allow|Active=TRUE|Dir=In|Protocol=17|LPort=12458|Name=x|", 12458, true) &&
                              !SystemTweaks.RuleAllows("v2.30|Action=Block|Active=TRUE|Dir=In|Protocol=6|LPort=12458|Name=x|", 12458, true) &&
                              !SystemTweaks.RuleAllows("v2.30|Action=Allow|Active=FALSE|Dir=In|Protocol=6|LPort=12458|Name=x|", 12458, true);
                    string sc = SystemTweaks.FirewallScript(new[] { 12458 }, new int[0], false);
                    string all = SystemTweaks.FirewallScript(new[] { 25565, 12458 }, new[] { 19132 }, true);
                    Log("         firewall acceso: " + SystemTweaks.FirewallOn() + "; 25565 aperta: " + SystemTweaks.PortAllowed(25565, true));
                    Log("         una porta:\n" + sc + "         tutte:\n" + all);
                    return ok && sc.Contains("name=\"MineServer TCP 12458\" dir=in action=allow protocol=TCP localport=12458") &&
                           !sc.Contains("UDP") && !sc.Contains("Minecraft Server") && !sc.Contains("25565") &&
                           all.Contains("delete rule name=\"Minecraft Server UDP\"") && all.Contains("MineServer TCP 25565") &&
                           all.Contains("MineServer TCP 12458") && all.Contains("protocol=UDP localport=19132") && !all.Contains("protocol=UDP localport=25565");
                });

                Check("Orari del salvataggio di tutti i server", () =>
                {
                    var t = MainForm.ParseTimes("20, 8:00, 14.30 e 25:00, 08:00, 7:99");
                    Log("         " + string.Join(" | ", t));
                    // 7 dicembre 2026 = lunedì, 13 dicembre = domenica
                    string wk = GlobalConfig.MakeWeek("08:00", "1000001");
                    wk = GlobalConfig.SetDay(wk, 6, "9:00, 21:30");
                    bool days = MainForm.TimesToday(wk, new DateTime(2026, 12, 7)).Contains("08:00") &&
                                MainForm.TimesToday(wk, new DateTime(2026, 12, 8)).Count == 0 &&
                                string.Join(",", MainForm.TimesToday(wk, new DateTime(2026, 12, 13))) == "09:00,21:30";
                    return days && string.Join(",", t) == "08:00,14:30,20:00" && MainForm.ParseTimes("").Count == 0;
                });

                Check("Importa mondo: legge level.dat, confronta versioni, copia e rinomina il mondo vecchio", () =>
                {
                    string d = TempDir();
                    string src = Path.Combine(d, "saves", "Mio");
                    Directory.CreateDirectory(Path.Combine(src, "region"));
                    File.WriteAllText(Path.Combine(src, "region", "r.0.0.mca"), "x");
                    File.WriteAllText(Path.Combine(src, "session.lock"), "x");
                    var ms = new MemoryStream();
                    Action<byte> b1 = x => ms.WriteByte(x);
                    Action<string> str = x => { var bs = Encoding.UTF8.GetBytes(x); b1((byte)(bs.Length >> 8)); b1((byte)bs.Length); ms.Write(bs, 0, bs.Length); };
                    Action<byte, string> tag = (t, n) => { b1(t); str(n); };
                    tag(10, ""); tag(10, "Data");
                    tag(8, "LevelName"); str("Il mio mondo");
                    tag(3, "DataVersion"); b1(0); b1(0); b1(0x0D); b1(0x89);
                    tag(4, "Time"); for (int i = 0; i < 8; i++) b1(0);
                    tag(9, "ServerBrands"); b1(8); b1(0); b1(0); b1(0); b1(1); str("vanilla");
                    tag(10, "Version"); tag(8, "Name"); str("1.20.1"); b1(0);
                    b1(0); b1(0);
                    using (var fs = File.Create(Path.Combine(src, "level.dat")))
                    using (var gz = new System.IO.Compression.GZipStream(fs, System.IO.Compression.CompressionMode.Compress))
                        ms.WriteTo(gz);
                    string found = WorldImport.FindWorldFolder(Path.Combine(d, "saves"));
                    var wi = WorldImport.Read(found);
                    string srv = Path.Combine(d, "server");
                    Directory.CreateDirectory(Path.Combine(srv, "world"));
                    string old = WorldImport.Install(wi, srv, "world", false, x => { });
                    Log("         " + wi.Name + " | " + wi.Version + " | " + wi.DataVersion + " | vecchio: " + Path.GetFileName(old));
                    return found == src && wi.Name == "Il mio mondo" && wi.Version == "1.20.1" && wi.DataVersion == 3465 && !wi.Forge &&
                           WorldImport.Compare("1.20.1", "1.21.1") == -1 && WorldImport.Compare("26.3", "1.21.11") == 1 && WorldImport.Compare("1.21", "1.21.0") == 0 &&
                           File.Exists(Path.Combine(srv, "world", "region", "r.0.0.mca")) && !File.Exists(Path.Combine(srv, "world", "session.lock")) &&
                           old != null && Directory.Exists(old) && File.Exists(Path.Combine(src, "level.dat"));
                });

                Check("Firewall vero: apre una porta di prova, la vede aperta, la richiude", () =>
                {
                    if (!PriorityManager.IsAdmin()) { Log("         (saltato: serve amministratore)"); return true; }
                    int tp = 45678;
                    bool before = SystemTweaks.PortAllowed(tp, true);
                    string err = SystemTweaks.OpenFirewall(new[] { tp }, new int[0], false);
                    bool open = SystemTweaks.PortAllowed(tp, true);
                    bool udp = SystemTweaks.PortAllowed(tp, false);
                    SystemTweaks.RunElevatedBat("netsh advfirewall firewall delete rule name=\"MineServer TCP " + tp + "\" >nul 2>&1\r\n");
                    bool after = SystemTweaks.PortAllowed(tp, true);
                    Log("         firewall acceso: " + SystemTweaks.FirewallOn() + "; prima " + before + ", aperta " + open + " (udp " + udp + "), dopo " + after + (err != null ? "; errore " + err : ""));
                    return err == null && !before && open && !udp && !after;
                });

                Check("Temperatura CPU: AMD Tctl/Tdie, Intel Package, dati di LibreHardwareMonitor, lettura reale", () =>
                {
                    string amd = "{\"Text\":\"PC\",\"Children\":[{\"Text\":\"AMD Ryzen 5 5600H\",\"Children\":[{\"Text\":\"Temperatures\",\"Children\":[" +
                                 "{\"Text\":\"Core (Tctl/Tdie)\",\"Value\":\"63,5 °C\",\"SensorId\":\"/amdcpu/0/temperature/2\"}," +
                                 "{\"Text\":\"CCD1 (Tdie)\",\"Value\":\"71,0 °C\",\"SensorId\":\"/amdcpu/0/temperature/3\"}]}]}," +
                                 "{\"Text\":\"SSD\",\"Children\":[{\"Text\":\"Temperature\",\"Value\":\"40 °C\",\"SensorId\":\"/nvme/0/temperature/0\"}]}]}";
                    string intel = "{\"Children\":[{\"Text\":\"Intel N95\",\"Children\":[" +
                                   "{\"Text\":\"CPU Core #1\",\"Value\":\"55.0 °C\",\"SensorId\":\"/intelcpu/0/temperature/0\"}," +
                                   "{\"Text\":\"CPU Package\",\"Value\":\"58.0 °C\",\"SensorId\":\"/intelcpu/0/temperature/4\"}," +
                                   "{\"Text\":\"Core #1 Distance to TjMax\",\"Value\":\"50.0 °C\",\"SensorId\":\"/intelcpu/0/temperature/5\"}]}]}";
                    double a = CpuTemp.FromMonitorJson(amd), i = CpuTemp.FromMonitorJson(intel);
                    string src; bool pr;
                    double real = CpuTemp.ReadNow(out src, out pr);
                    Log("         AMD: " + a + "  Intel: " + i + "  questo PC: " + (double.IsNaN(real) ? "nessun sensore" : real.ToString("0.0") + " °C da " + src));
                    return a == 63.5 && i == 58.0;
                });

                Check("Lithium (Fabric/NeoForge) o Canary (Forge), mai due insieme", () =>
                {
                    bool ok = true;
                    var cases = new[] { new[] { "Fabric", Installer.GetVersions("Fabric")[0], "lithium" },
                                        new[] { "NeoForge", "1.21.1", "lithium" },
                                        new[] { "Forge", "1.20.1", "canary" } };
                    foreach (var c in cases)
                    {
                        string d = TempDir();
                        var inst = new Installer();
                        string got = inst.InstallTickOptimizer(c[0], c[1], d, null);
                        var jars = Directory.Exists(Path.Combine(d, "mods")) ? Directory.GetFiles(Path.Combine(d, "mods"), "*.jar").Select(Path.GetFileName).ToList() : new List<string>();
                        string again = new Installer().InstallTickOptimizer(c[0], c[1], d, null);
                        int after = Directory.GetFiles(Path.Combine(d, "mods"), "*.jar").Length;
                        Log("         " + c[0] + " " + c[1] + ": " + got + " -> " + string.Join(", ", jars) + "; di nuovo: " + again + " (" + after + " file)");
                        ok = ok && got == c[2] && Installer.TickOptimizerIn(d) == c[2] && again == c[2] && after == jars.Count;
                    }
                    return ok;
                });

                Check("Mod solo client: riconoscimento tramite Modrinth (mod vere)", () =>
                {
                    string d = TempDir();
                    string ver = Installer.GetVersions("Fabric")[0];
                    var inst = new Installer();
                    inst.InstallFromModrinth("lithium", "Fabric", ver, d, null);
                    inst.InstallFromModrinth("sodium", "Fabric", ver, d, null);
                    var logs = new List<string>();
                    var all = ModCheck.Scan(Path.Combine(d, "mods"), true, s => logs.Add(s));
                    foreach (var l in logs) Log("         " + l);
                    foreach (var m in all) Log("         " + m.File + ": " + (m.ClientOnly ? "solo client" : m.ServerOk ? "va sul server" : "?") + " " + m.Reason);
                    var lith = all.FirstOrDefault(m => m.File.ToLower().Contains("lithium"));
                    var sod = all.FirstOrDefault(m => m.File.ToLower().Contains("sodium"));
                    return lith != null && sod != null && !lith.ClientOnly && sod.ClientOnly && logs.Any(l => l.StartsWith("Modrinth ha riconosciuto"));
                });

                Check("Importa modpack: riconosce Modrinth, CurseForge, Server Pack e cartella dell'app", () =>
                {
                    string d = TempDir();
                    string mr = Path.Combine(d, "pack.mrpack");
                    MakeJar(mr, "modrinth.index.json", "{\"formatVersion\":1,\"game\":\"minecraft\",\"name\":\"Prova MR\",\"files\":[],\"dependencies\":{\"minecraft\":\"1.21.1\",\"neoforge\":\"21.1.77\"}}");
                    string cf = Path.Combine(d, "cf.zip");
                    MakeJar(cf, "manifest.json", "{\"manifestType\":\"minecraftModpack\",\"name\":\"Prova CF\",\"minecraft\":{\"version\":\"1.20.1\",\"modLoaders\":[{\"id\":\"forge-47.2.0\",\"primary\":true}]},\"files\":[{\"projectID\":1,\"fileID\":2,\"required\":true}],\"overrides\":\"overrides\"}");
                    string sp = Path.Combine(d, "serverpack.zip");
                    MakeJar(sp, "Prova Server/variables.txt", "MINECRAFT_VERSION=1.20.1\nMODLOADER=Forge\nMODLOADER_VERSION=47.3.0\n");
                    string sp2 = Path.Combine(d, "serverpack2.zip");
                    MakeJar(sp2, "neoforge-21.1.90-installer.jar", "x");
                    string folder = Path.Combine(d, "istanza");
                    Directory.CreateDirectory(folder);
                    File.WriteAllText(Path.Combine(folder, "minecraftinstance.json"),
                        "{\"name\":\"Prova App\",\"gameVersion\":\"1.20.1\",\"baseModLoader\":{\"name\":\"fabric-0.15.11-1.20.1\",\"minecraftVersion\":\"1.20.1\"}}");
                    var a = ModpackImporter.Inspect(mr);
                    var b = ModpackImporter.Inspect(cf);
                    var c = ModpackImporter.Inspect(sp);
                    var e = ModpackImporter.Inspect(sp2);
                    var f = ModpackImporter.Inspect(folder);
                    var g = ModpackImporter.Inspect(TempDir());
                    Log("         mrpack: " + a.Type + " " + a.Mc + " " + a.LoaderVersion + " | CurseForge: " + b.Type + " " + b.Mc + " " + b.LoaderVersion +
                        " | server pack: " + c.Type + " " + c.Mc + " " + c.LoaderVersion + " / " + e.Type + " " + e.Mc + " " + e.LoaderVersion +
                        " | app: " + f.Type + " " + f.Mc + " " + f.LoaderVersion + " | cartella vuota: " + (g.Error != null));
                    return a.Kind == "mrpack" && a.Type == "NeoForge" && a.Mc == "1.21.1" && a.LoaderVersion == "21.1.77" &&
                           b.Kind == "cf-client" && b.Type == "Forge" && b.Mc == "1.20.1" && b.LoaderVersion == "47.2.0" &&
                           c.Kind == "server-pack" && c.Type == "Forge" && c.Mc == "1.20.1" && c.LoaderVersion == "47.3.0" &&
                           e.Type == "NeoForge" && e.Mc == "1.21.1" && e.LoaderVersion == "21.1.90" &&
                           f.Kind == "cf-instance" && f.Type == "Fabric" && f.Mc == "1.20.1" && f.LoaderVersion == "0.15.11" &&
                           g.Error != null && a.Error == null && b.Error == null && c.Error == null && f.Error == null;
                });

                Check("CurseForge: download diretto dal sito (solo informativo)", () =>
                {
                    // JEI per 1.20.1: se CurseForge permette il download senza chiave, l'import dei modpack .zip è automatico
                    try
                    {
                        string saved = Net.DownloadToFolder("https://www.curseforge.com/api/v1/mods/238222/files/5846810/download", TempDir());
                        Log("         scaricato: " + Path.GetFileName(saved) + " (" + new FileInfo(saved).Length / 1024 + " KB)");
                    }
                    catch (Exception ex) { Log("         non riuscito (" + ex.Message + "): restano Server Pack e cartella dell'app"); }
                    return true;
                });

                Check("Ottimizza automaticamente: profili, file di Paper, ripristino", () =>
                {
                    string d = TempDir();
                    var c = new AppConfig();
                    c.Installed = true; c.ServerType = "Paper"; c.ServerDir = d;
                    var list = new List<KeyValuePair<string, string>>();
                    list.Add(new KeyValuePair<string, string>("view-distance", "10"));
                    list.Add(new KeyValuePair<string, string>("motd", "ciao"));
                    Props.Write(d, list);
                    Directory.CreateDirectory(Path.Combine(d, "config"));
                    string pw = Path.Combine(d, "config", "paper-world-defaults.yml");
                    File.WriteAllText(pw, "chunks:\n  prevent-moving-into-unloaded-chunks: false\ncollisions:\n  max-entity-collisions: 8\nenvironment:\n" +
                        "  treasure-maps:\n    enabled: true\n    find-already-discovered:\n      loot-tables: default\n      villager-trade: false\n" +
                        "hopper:\n  disable-move-event: false\nmisc:\n  redstone-implementation: VANILLA\ntick-rates:\n  mob-spawner: 1\n");
                    File.WriteAllText(Path.Combine(d, "spigot.yml"), "world-settings:\n  default:\n    merge-radius:\n      item: 2.5\n      exp: 3.0\n" +
                        "    entity-activation-range:\n      animals: 32\n      monsters: 32\n      misc: 16\n");
                    File.WriteAllText(Path.Combine(d, "bukkit.yml"), "spawn-limits:\n  monsters: 70\nticks-per:\n  monster-spawns: 1\n");
                    string sum = Optimizer.Apply(c, "leggero");
                    string y = File.ReadAllText(pw);
                    bool ok = Props.Get(d, "view-distance") == "7" && Props.Get(d, "simulation-distance") == "5" && Props.Get(d, "motd") == "ciao" &&
                              y.Contains("redstone-implementation: ALTERNATE_CURRENT") && y.Contains("disable-move-event: true") &&
                              y.Contains("villager-trade: true") && y.Contains("mob-spawner: 2") &&
                              File.ReadAllText(Path.Combine(d, "spigot.yml")).Contains("animals: 16") &&
                              File.ReadAllText(Path.Combine(d, "bukkit.yml")).Contains("monsters: 50");
                    // secondo profilo: la copia originale resta quella di prima
                    Optimizer.Apply(c, "qualita");
                    ok = ok && Props.Get(d, "view-distance") == "12" && File.ReadAllText(pw).Contains("redstone-implementation: VANILLA");
                    int n = Optimizer.Restore(c);
                    ok = ok && n == 4 && Props.Get(d, "view-distance") == "10" && File.ReadAllText(pw).Contains("mob-spawner: 1") && !Optimizer.HasBackup(c);
                    var mc = new AppConfig();
                    mc.ServerDir = TempDir();
                    Directory.CreateDirectory(Path.Combine(mc.ServerDir, "mods"));
                    for (int i = 0; i < 90; i++) File.WriteAllText(Path.Combine(mc.ServerDir, "mods", "m" + i + ".jar"), "x");
                    ok = ok && Optimizer.Recommend(mc, 12) == "modpack" && Optimizer.Recommend(c, 12) == "qualita" && Optimizer.Recommend(c, 4) == "leggero";
                    Log("         " + sum.Replace("\r\n", " | ").Replace("\n", " | "));
                    return ok;
                });

                Check("Argomenti di avvio personalizzati (come exaroton)", () =>
                {
                    var c = new AppConfig();
                    c.RamGB = 10;
                    string auto = string.Join(" ", ServerProcess.BuildJvmArgs(c));
                    c.JvmArgs = "-Xms6G -Xmx6G";
                    string mem = string.Join(" ", ServerProcess.BuildJvmArgs(c));
                    c.JvmArgs = "-Xmx8G -XX:+UseZGC -XX:+ZGenerational";
                    string zgc = string.Join(" ", ServerProcess.BuildJvmArgs(c));
                    c.JvmArgs = "-Dprova=\"con spazi\"";
                    var quoted = ServerProcess.BuildJvmArgs(c);
                    c.JvmArgs = ""; c.AikarFlags = false;
                    string noAikar = string.Join(" ", ServerProcess.BuildJvmArgs(c));
                    Log("         automatico: " + auto.Substring(0, 60) + "...");
                    Log("         -Xms6G -Xmx6G: " + mem.Substring(0, 60) + "...");
                    Log("         ZGC: " + zgc);
                    bool ok = auto.StartsWith("-Xms10240M -Xmx10240M -XX:+UseG1GC") &&
                              mem.StartsWith("-XX:+UseG1GC") && mem.EndsWith("-Xms6G -Xmx6G") && !mem.Contains("10240M") &&
                              !zgc.Contains("G1") && zgc.EndsWith("-Xmx8G -XX:+UseZGC -XX:+ZGenerational") && zgc.StartsWith("-Xms10240M") == false &&
                              quoted[quoted.Count - 1] == "-Dprova=con spazi" &&
                              noAikar == "-Xms10240M -Xmx10240M -Dfile.encoding=UTF-8 -Dstdout.encoding=UTF-8 -Dstderr.encoding=UTF-8";
                    ok = ok && ServerProcess.CheckArgs("-Xms6G -Xmx6G -XX:+UseZGC") == null && ServerProcess.CheckArgs("Xmx6G") != null &&
                         ServerProcess.CheckArgs("-jar altro.jar") != null && ServerProcess.CheckArgs("-Xmx6 G") != null && ServerProcess.CheckArgs("-Xmx6GB") != null;
                    return ok;
                });

                Check("Personalizza: effetti solo sulla parte selezionata", () =>
                {
                    int ss, sl;
                    // magico solo su "mondo": dopo torna normale
                    string a = McText.Wrap("Ciao mondo bello", 5, 5, "&k", out ss, out sl);
                    // testo rosso: magico solo su BBB, dopo torna rosso
                    string b = McText.Wrap("&cAAA BBB CCC", 6, 3, "&k", out ss, out sl);
                    // secondo effetto sulla stessa selezione: niente codici di ripristino doppi
                    int ss2, sl2;
                    string c = McText.Wrap(b, ss, sl, "&l", out ss2, out sl2);
                    // "Normale" su una parte di un testo rosso grassetto
                    string d = McText.Wrap("&c&lAAA BBB", 4, 3, "&r", out ss, out sl);
                    // selezione alla fine: nessun codice in più dopo
                    string e = McText.Wrap("Ciao mondo", 5, 5, "&c", out ss, out sl);
                    Log("         " + a + "  |  " + b + "  |  " + c + "  |  " + d + "  |  " + e);
                    var runs = McText.Parse(b, '&');
                    var last = runs[runs.Count - 1];
                    return a == "Ciao &kmondo&r bello" && b == "&cAAA &kBBB&r&c CCC" && c == "&cAAA &k&lBBB&r&c CCC" &&
                           d == "&c&l&rAAA&r&c&l BBB" && e == "Ciao &cmondo" &&
                           last.Text == " CCC" && last.Color == 12 && !last.Magic &&
                           McText.StateAt("&c&lAA&rBB&9", 12) == "&9" && McText.StateAt("&c&lAA", 6) == "&c&l";
                });

                Check("Whitelist copiata fra server e regione dei tunnel playit", () =>
                {
                    int added;
                    string src = "[{\"uuid\":\"a-1\",\"name\":\"Marco\"},{\"uuid\":\"b-2\",\"name\":\"Giulia\"}]";
                    string dst = "[{\"uuid\":\"c-3\",\"name\":\"marco\"}]";
                    string merged = ServerTools.MergeWhitelist(src, dst, out added);
                    var arr = J.A(Net.ParseJson(merged));
                    int added2;
                    ServerTools.MergeWhitelist(src, "", out added2);
                    bool ok = added == 1 && arr.Length == 2 && merged.Contains("Giulia") && added2 == 2;
                    // tunnel: con la regione c'è "alloc" di tipo region, senza no
                    string withRegion = Net.ToJson(PlayitAgent.TunnelRequest("id", "minecraft-java", "tcp", 25565, "germany"));
                    string global = Net.ToJson(PlayitAgent.TunnelRequest("id", "minecraft-java", "tcp", 25565, "global"));
                    Log("         whitelist unita: " + merged);
                    Log("         tunnel Germania: " + withRegion);
                    ok = ok && withRegion.Contains("\"alloc\":{\"type\":\"region\",\"data\":{\"region\":\"germany\"}}") &&
                         global.Contains("\"alloc\":null") &&
                         PlayitAgent.RegionKeys.Length == PlayitAgent.RegionLabels.Length;
                    return ok;
                });

                Check("Piani energetici (Prestazioni eccellenti / Risparmio di energia)", () =>
                {
                    string before = PowerPlan.Active();
                    var c = new GlobalConfig();
                    c.Persist = false;
                    try
                    {
                        Action<string> lg = s => Log("         " + s);
                        string perf = PowerPlan.EnsurePerformance(c, lg);
                        string saver = PowerPlan.EnsureSaver(c, lg);
                        Log("         prima: " + PowerPlan.NameOf(before) + "   acceso: " + PowerPlan.NameOf(perf) + "   spento: " + PowerPlan.NameOf(saver));
                        bool ok = perf != null && saver != null;
                        if (ok) ok = PowerPlan.SetActive(perf) && PowerPlan.Active() == perf;
                        if (ok) ok = PowerPlan.SetActive(saver) && PowerPlan.Active() == saver;
                        // la seconda volta deve riusare gli stessi piani, senza crearne altri
                        ok = ok && PowerPlan.EnsurePerformance(c, lg) == perf;
                        // disco e PCIe sempre attivi nei piani usati dal programma
                        long aspm = PowerPlan.AcValue(perf, "SUB_PCIEXPRESS", "ASPM"), disk = PowerPlan.AcValue(saver, "SUB_DISK", "DISKIDLE");
                        long nvme = PowerPlan.AcValue(perf, "SUB_DISK", PowerPlan.NvmeIdle);
                        Log("         PCIe ASPM: " + aspm + "   spegnimento disco: " + disk + "   riposo NVMe: " + nvme + "  (0 = sempre attivo, -1 = voce assente)");
                        ok = ok && aspm == 0 && disk == 0 && nvme <= 0;
                        return ok;
                    }
                    finally
                    {
                        if (before != null) PowerPlan.SetActive(before);
                    }
                });

                return Finish();
            }
        }

        // ================================================================== prova completa

        /// <summary>
        /// Prova completa. versions: vuoto = la più recente; "1.20" = tutte le 1.20.x (e la 1.20); "1.20.1" = solo quella.
        /// </summary>
        public static int RunE2E(string type, string outFile, string versions)
        {
            using (w = new StreamWriter(outFile, false, new UTF8Encoding(false)))
            {
                Log("MineServer Manager " + AppInfo.Version + " - prova completa " + type + " " + (versions ?? "(ultima versione)"));
                Log("");
                var toTest = new List<string>();
                Check("Elenco delle versioni da provare", () =>
                {
                    var all = Installer.GetVersions(type);
                    if (string.IsNullOrEmpty(versions)) toTest.Add(all[0]);
                    else
                        foreach (var v in all)
                            if (v == versions || v.StartsWith(versions + ".")) toTest.Add(v);
                    toTest.Reverse();
                    Log("         " + string.Join(", ", toTest));
                    return toTest.Count > 0;
                });

                var results = new List<string>();
                foreach (var ver in toTest)
                {
                    Log("");
                    Log("================ " + type + " " + ver + " ================");
                    int before = failures;
                    try { E2EOne(type, ver); }
                    catch (Exception ex) { Log("[ERRORE] " + ver + "  ->  " + ex.Message); failures++; }
                    results.Add((failures == before ? "  OK      " : "  PROBLEMI ") + type + " " + ver);
                }

                Log("");
                Log("RIEPILOGO");
                foreach (var r in results) Log(r);
                return Finish();
            }
        }

        static void E2EOne(string type, string ver)
        {
            string dir = Path.Combine(AppConfig.BaseDir, "e2e-" + type.ToLower() + "-" + ver);
            var cfg = new AppConfig();
            cfg.RamGB = 2;
            cfg.AutoRestart = false;
            // Vanilla: il server parte con argomenti di avvio scritti "a mano" (come su exaroton)
            if (type == "Vanilla") cfg.JvmArgs = "-Xms1G -Xmx2G -Dmineserver.prova=ok -XX:+UseStringDeduplication";
            bool installed = false;
            Check(ver + "  Installazione con Java e ottimizzazioni", () =>
            {
                var inst = new Installer();
                inst.Log = s => Log("         " + s);
                inst.InstallServer(cfg, type, ver, dir, type != "Vanilla", false);
                installed = true;
                // lo registro come server n. 1: serve agli screenshot (scheda "I miei server", Console...)
                cfg.Id = 1;
                cfg.Name = "Survival con gli amici";
                cfg.Save();
                return File.Exists(cfg.JavaPath);
            });
            if (!installed) return;

            if (type == "Forge" || type == "NeoForge")
            {
                // cambio solo del loader su un server installato (poi parte con quello)
                Check(ver + "  Cambio versione di " + type + " (mondo e mod restano)", () =>
                {
                    string rec;
                    var l = Installer.GetLoaderVersions(type, ver, out rec);
                    string now = Installer.CurrentLoader(cfg);
                    string other = l.FirstOrDefault(x => x != now && !Installer.IsBetaLoader(x));
                    Log("         " + l.Count + " versioni, consigliata " + rec + ", installata " + now + ", provo " + other);
                    if (other == null) return now != null;
                    File.WriteAllText(Path.Combine(cfg.ServerDir, "segnaposto-mod.txt"), "resto qui");
                    var inst = new Installer();
                    inst.Log = s => Log("         " + s);
                    inst.ChangeLoader(cfg, other);
                    bool ok = Installer.CurrentLoader(cfg) == other && cfg.LoaderVersion == other &&
                              File.Exists(Path.Combine(cfg.ServerDir, cfg.LaunchTarget.Replace('/', '\\'))) &&
                              File.Exists(Path.Combine(cfg.ServerDir, "segnaposto-mod.txt"));
                    Log("         ora: " + cfg.LaunchTarget);
                    return ok;
                });
            }

            var sp = new ServerProcess(cfg);
            var lines = new List<string>();
            var done = new ManualResetEvent(false);
            sp.Output += line =>
            {
                lock (lines) lines.Add(line);
                if (line.Contains("Done (")) done.Set();
            };

            // descrizione personalizzata (scheda Personalizza): deve comparire nella lista server
            try { McText.SetMotd(cfg.ServerDir, "&6Prova &lMineServer", "&bseconda riga"); }
            catch (Exception ex) { Log("         motd non scritto: " + ex.Message); }

            bool started = false;
            Check(ver + "  Avvio del server (attendo 'Done', massimo 12 minuti)", () =>
            {
                sp.Start();
                var sw = Stopwatch.StartNew();
                while (!started && sw.Elapsed.TotalMinutes < 12)
                {
                    started = done.WaitOne(1000);
                    if (!started && !sp.IsRunning) { Log("         il server si è chiuso da solo durante l'avvio"); break; }
                }
                if (!started)
                {
                    Log("         il server non è partito. Ultime righe del log:");
                    lock (lines) foreach (var l in lines.Skip(Math.Max(0, lines.Count - 60))) Log("           " + l);
                }
                return started;
            });

            if (started)
            {
                Check(ver + "  Priorità Alta + disco e RAM prioritari sul server", () =>
                {
                    string warn = PriorityManager.ApplyToServer(sp.Pid, "High", true);
                    Log("         priorità: " + PriorityManager.CurrentClassName(sp.Pid));
                    return warn == null;
                });

                Check(ver + "  Comando dalla console (list)", () =>
                {
                    var got = new ManualResetEvent(false);
                    Action<string> h = l => { if (l.Contains("players online") || l.Contains("giocatori")) got.Set(); };
                    sp.Output += h;
                    sp.SendCommand("list");
                    bool ok = got.WaitOne(30000);
                    sp.Output -= h;
                    return ok;
                });

                Check(ver + "  Giocatori online letti come nella lista server (per la pausa automatica)", () =>
                {
                    int port;
                    if (!int.TryParse(Props.Get(cfg.ServerDir, "server-port"), out port)) port = 25565;
                    int n = McProto.QueryPlayers(port, 10000);
                    Log("         porta " + port + ": " + n + " giocatori online");
                    return n == 0;
                });

                bool chunky = new[] { "plugins", "mods" }.Any(f => Directory.Exists(Path.Combine(cfg.ServerDir, f)) &&
                    Directory.GetFiles(Path.Combine(cfg.ServerDir, f), "*.jar").Any(j => Path.GetFileName(j).ToLower().Contains("chunky")));
                if (chunky)
                {
                    Check(ver + "  Pre-generazione Chunky: avvio e stop con un clic (cancel + confirm)", () =>
                    {
                        var started2 = new ManualResetEvent(false);
                        var stopped = new ManualResetEvent(false);
                        var seen = new List<string>();
                        Action<string> h = l =>
                        {
                            if (l.IndexOf("chunky", StringComparison.OrdinalIgnoreCase) < 0) return;
                            lock (seen) seen.Add(l);
                            string low = l.ToLowerInvariant();
                            if (low.Contains("task started") || low.Contains("task running") || low.Contains("processed")) started2.Set();
                            if (low.Contains("cancel") && !low.Contains("confirm")) stopped.Set();
                        };
                        sp.Output += h;
                        sp.SendCommand("chunky radius 2000");
                        sp.SendCommand("chunky start");
                        bool s1 = started2.WaitOne(30000);
                        // come il pulsante "Ferma pre-generazione"
                        sp.SendCommand("chunky cancel");
                        sp.SendCommand("chunky confirm");
                        bool s2 = stopped.WaitOne(20000);
                        Thread.Sleep(1500);
                        sp.Output -= h;
                        lock (seen) foreach (var l in seen.Skip(Math.Max(0, seen.Count - 8))) Log("           " + l);
                        Log("         partita: " + s1 + ", fermata: " + s2);
                        return s1 && s2;
                    });
                }

                Check(ver + "  Descrizione colorata nella lista server (Personalizza)", () =>
                {
                    int port;
                    if (!int.TryParse(Props.Get(cfg.ServerDir, "server-port"), out port)) port = 25565;
                    string st = McProto.QueryStatus(port, 10000) ?? "";
                    Log("         " + (st.Length > 300 ? st.Substring(0, 300) + "..." : st));
                    return st.Contains("Prova") && st.Contains("seconda riga");
                });

                Check(ver + "  Messaggio colorato in chat accettato dal server (tellraw)", () =>
                {
                    var got = new ManualResetEvent(false);
                    string bad = null;
                    Action<string> h = l =>
                    {
                        if (l.Contains("No player was found")) got.Set();
                        if (l.Contains("<--[HERE]") || l.Contains("Unknown or incomplete")) { bad = l; got.Set(); }
                    };
                    sp.Output += h;
                    sp.SendCommand("tellraw @a " + McText.ToComponent(McText.Fill("&eCiao &b&l{giocatore}&r, \"benvenuto\" &7(online: {online})", "Tester", "1", "20")));
                    bool ok = got.WaitOne(15000);
                    sp.Output -= h;
                    if (bad != null) Log("         il server ha rifiutato il messaggio: " + bad);
                    return ok && bad == null;
                });

                Check(ver + "  Backup a server acceso (save-off / save-all / save-on)", () =>
                {
                    string zip = Backup.Run(cfg, sp, s => Log("         " + s));
                    long kb = new FileInfo(zip).Length / 1024;
                    Log("         " + Path.GetFileName(zip) + " (" + kb + " KB)");
                    return kb > 10;
                });

                if (type == "Paper")
                {
                    Check(ver + "  spark: \"Trova cosa fa lag\" restituisce il link", () =>
                    {
                        var got = new ManualResetEvent(false);
                        string url = null;
                        var seen = new List<string>();
                        var rx = new System.Text.RegularExpressions.Regex(@"https://spark\.lucko\.me/[A-Za-z0-9]+");
                        Action<string> h = l =>
                        {
                            if (l.IndexOf("spark", StringComparison.OrdinalIgnoreCase) >= 0 || l.Contains("\u26A1") || l.Contains("lucko"))
                                lock (seen) seen.Add(l);
                            var m = rx.Match(l);
                            if (m.Success) { url = m.Value; got.Set(); }
                        };
                        sp.Output += h;
                        sp.SendCommand("spark profiler start --timeout 30");
                        bool ok = got.WaitOne(150000);
                        sp.Output -= h;
                        lock (seen) foreach (var l in seen.Take(25)) Log("           " + l);
                        Log("         " + (ok ? "risultato: " + url : "nessun link entro 150 secondi"));
                        return ok;
                    });

                    Check(ver + "  Ottimizza automaticamente sui file veri di Paper", () =>
                    {
                        string sum = Optimizer.Apply(cfg, "bilanciato");
                        string pw = Path.Combine(cfg.ServerDir, "config", "paper-world-defaults.yml");
                        bool ok = File.Exists(pw) && File.ReadAllText(pw).Contains("redstone-implementation: ALTERNATE_CURRENT") &&
                                  // le Paper nuove (26.x) non creano più spigot.yml
                                  (!File.Exists(Path.Combine(cfg.ServerDir, "spigot.yml")) ||
                                   File.ReadAllText(Path.Combine(cfg.ServerDir, "spigot.yml")).Contains("animals: 24")) &&
                                  Props.Get(cfg.ServerDir, "view-distance") == "8";
                        Log("         " + sum.Replace("\r\n", " | ").Replace("\n", " | "));
                        int n = Optimizer.Restore(cfg);
                        bool spigot = File.Exists(Path.Combine(cfg.ServerDir, "spigot.yml"));
                        Log("         file ripristinati: " + n + (spigot ? "" : " (niente spigot.yml/bukkit.yml in questa Paper)"));
                        return ok && n >= (spigot ? 3 : 2);
                    });
                }

                Check(ver + "  Utilizzo risorse", () =>
                {
                    long ram; double cpu; TimeSpan up;
                    sp.GetStats(out ram, out cpu, out up);
                    Thread.Sleep(2000);
                    sp.GetStats(out ram, out cpu, out up);
                    Log("         RAM " + ram + " MB, CPU " + cpu.ToString("0") + "%, acceso da " + up.TotalSeconds.ToString("0") + " s");
                    return ram > 0;
                });
            }

            Check(ver + "  Arresto pulito con salvataggio", () =>
            {
                sp.Stop();
                bool ok = !sp.IsRunning;
                lock (lines) ok = ok && (!started || lines.Any(l => l.Contains("Stopping") || l.Contains("Saving")));
                return ok;
            });

            if (type == "Fabric")
            {
                Check(ver + "  Importa modpack Modrinth (.mrpack): mod per il server, niente mod solo client, configurazioni", () =>
                {
                    string root = TempDir();
                    string mr = Path.Combine(root, "prova.mrpack");
                    string loader = J.S(J.P(J.A(Net.GetJson("https://meta.fabricmc.net/v2/versions/loader"))[0], "version"));
                    var files = new List<string>();
                    foreach (var slug in new[] { "lithium", "sodium" })
                    {
                        string q = "https://api.modrinth.com/v2/project/" + slug + "/version?loaders=" + Uri.EscapeDataString("[\"fabric\"]") +
                                   "&game_versions=" + Uri.EscapeDataString("[\"" + ver + "\"]");
                        var v = J.A(Net.GetJson(q))[0];
                        var f = J.A(J.P(v, "files"))[0];
                        string env = slug == "sodium" ? "unsupported" : "required";
                        files.Add("{\"path\":\"mods/" + J.S(J.P(f, "filename")) + "\",\"hashes\":{\"sha1\":\"" + J.S(J.P(f, "hashes", "sha1")) + "\"}," +
                                  "\"env\":{\"client\":\"required\",\"server\":\"" + env + "\"},\"downloads\":[\"" + J.S(J.P(f, "url")) + "\"]}");
                    }
                    string index = "{\"formatVersion\":1,\"game\":\"minecraft\",\"versionId\":\"1\",\"name\":\"Prova MineServer\",\"files\":[" + string.Join(",", files) +
                                   "],\"dependencies\":{\"minecraft\":\"" + ver + "\",\"fabric-loader\":\"" + loader + "\"}}";
                    using (var z = System.IO.Compression.ZipFile.Open(mr, System.IO.Compression.ZipArchiveMode.Create))
                    {
                        foreach (var e in new[] { new[] { "modrinth.index.json", index }, new[] { "overrides/config/prova.txt", "ok" },
                                                  new[] { "server-overrides/config/solo-server.txt", "ok" }, new[] { "client-overrides/config/solo-client.txt", "no" } })
                            using (var sw = new StreamWriter(z.CreateEntry(e[0]).Open())) sw.Write(e[1]);
                    }
                    var plan = ModpackImporter.Inspect(mr);
                    var imp = new ModpackImporter();
                    imp.Log = s => Log("         " + s);
                    var pc = new AppConfig();
                    string pdir = Path.Combine(root, "server");
                    var inst = new Installer();
                    inst.Log = s => { };
                    imp.Install(mr, plan, pc, pdir, inst);
                    var jars = Directory.GetFiles(Path.Combine(pdir, "mods"), "*.jar").Select(Path.GetFileName).ToList();
                    Log("         mod nel server: " + string.Join(", ", jars));
                    bool ok = plan.Type == "Fabric" && plan.LoaderVersion == loader && pc.Installed && pc.ServerType == "Fabric" &&
                              jars.Any(j => j.ToLower().Contains("lithium")) && !jars.Any(j => j.ToLower().Contains("sodium")) &&
                              imp.SkippedClientFiles == 1 && File.Exists(Path.Combine(pdir, "config", "prova.txt")) &&
                              File.Exists(Path.Combine(pdir, "config", "solo-server.txt")) && !File.Exists(Path.Combine(pdir, "config", "solo-client.txt"));
                    // il server del modpack si accende davvero
                    pc.RamGB = 2;
                    pc.AutoRestart = false;
                    var p2 = new ServerProcess(pc);
                    var done2 = new ManualResetEvent(false);
                    p2.Output += l => { if (l.Contains("Done (")) done2.Set(); };
                    p2.Start();
                    bool up = done2.WaitOne(600000);
                    p2.Stop();
                    Log("         server del modpack acceso: " + up);
                    return ok && up;
                });
            }

            Check(ver + "  Errori nel log del server (solo informativo)", () =>
            {
                List<string> errs;
                lock (lines)
                    errs = lines.Where(l => l.Contains("ERROR") || l.Contains("Exception") || l.Contains("FATAL")).ToList();
                Log("         " + errs.Count + " righe di errore");
                foreach (var e in errs.Take(40)) Log("           " + e);
                return true;
            });

            try
            {
                lock (lines) File.WriteAllLines(Path.Combine(AppConfig.BaseDir, "e2e-log-" + type.ToLower() + "-" + ver + ".txt"), lines, Encoding.UTF8);
            }
            catch { }
        }
    }
}
