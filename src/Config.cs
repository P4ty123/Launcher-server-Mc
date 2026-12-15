using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace MineServer
{
    /// <summary>Lettura/scrittura dei file .ini del programma (chiave=valore, UTF-8).</summary>
    static class Ini
    {
        public static Dictionary<string, string> Read(string path)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(path)) return d;
            try
            {
                foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
                {
                    int i = line.IndexOf('=');
                    if (i > 0) d[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                }
            }
            catch { }
            return d;
        }

        public static void Write(string path, StringBuilder sb)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch { }
        }

        public static string S(Dictionary<string, string> d, string k, string def)
        {
            string v;
            return d.TryGetValue(k, out v) ? v : def;
        }

        public static int I(Dictionary<string, string> d, string k, int def)
        {
            string v; int r;
            return d.TryGetValue(k, out v) && int.TryParse(v, out r) ? r : def;
        }

        public static bool B(Dictionary<string, string> d, string k, bool def)
        {
            string v; bool r;
            return d.TryGetValue(k, out v) && bool.TryParse(v, out r) ? r : def;
        }

        public static string OneLine(string v)
        {
            return (v ?? "").Replace("\r", " ").Replace("\n", " ");
        }
    }

    /// <summary>
    /// Un server (profilo). Ogni server ha il suo file servers\&lt;Id&gt;.ini.
    /// Id = 0 vuol dire "di prova, non salvato" (test automatici).
    /// </summary>
    public class AppConfig
    {
        public int Id = 0;
        public string Name = "";
        public bool AutoStart = false;           // si accende all'accensione del PC
        public string ServerType = "Paper";
        public string McVersion = "";
        public string ServerDir = "";
        public int RamGB = 10;
        public string JavaPath = "";
        public string LaunchMode = "jar";   // "jar" oppure "args" (Forge moderno)
        public string LaunchTarget = "";
        public string LoaderVersion = "";
        public bool Installed = false;
        public bool AutoRestart = true;
        public bool BackupEnabled = true;
        public string BackupTime = "04:00";
        public int BackupKeep = 7;
        public bool DailyRestart = false;
        public string RestartTime = "05:00";
        public bool Geyser = false;
        public string JvmArgs = "";             // argomenti di avvio scritti dall'utente (come su exaroton)
        public bool AikarFlags = true;          // flag consigliati per Minecraft
        public bool IdleSleep = false;          // spegne il server quando è vuoto e lo riaccende quando qualcuno entra
        public int IdleMinutes = 15;
        public bool AutoJoin = true;            // chi sveglia il server resta in attesa ed entra da solo quando è pronto
        public bool BackupOnPause = false;      // backup del mondo ogni volta che il server va in pausa
        // Personalizza (testi con i colori "&")
        public string WelcomeMsg = DefWelcome;
        public string LeaveMsg = "";
        public string StartMsg = "";
        public string PauseMotd = DefPause;
        public string WakeMsg = DefWake;
        public string PauseTag = DefPauseTag;   // al posto dei giocatori nella lista, mentre è in pausa
        public const string DefWelcome = "&eCiao &b{giocatore}&e, benvenuto!";
        public const string DefPause = "&6Server in pausa: &eentra per accenderlo (circa 1 minuto)";
        public const string DefWake = "&6Il server si sta accendendo... &eRiprova tra circa un minuto.";
        public const string DefPauseTag = "&9● In pausa";

        public static string BaseDir
        {
            get { return AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'); }
        }

        public static string ServersDir
        {
            get { return Path.Combine(BaseDir, "servers"); }
        }

        string FilePath
        {
            get { return Path.Combine(ServersDir, Id + ".ini"); }
        }

        /// <summary>Il primo server usa la cartella "backup" di sempre, gli altri "backup-2", "backup-3"...</summary>
        public string BackupDir
        {
            get { return Path.Combine(BaseDir, Id <= 1 ? "backup" : "backup-" + Id); }
        }

        public string DisplayName
        {
            get
            {
                if (!string.IsNullOrEmpty(Name)) return Name;
                return Installed ? ServerType + " " + McVersion : "Server " + Id;
            }
        }

        public string TypeLabel
        {
            get { return Installed ? ServerType + " " + McVersion : "(da installare)"; }
        }

        void ReadFrom(Dictionary<string, string> d)
        {
            Name = Ini.S(d, "Name", Name);
            AutoStart = Ini.B(d, "AutoStart", AutoStart);
            ServerType = Ini.S(d, "ServerType", ServerType);
            McVersion = Ini.S(d, "McVersion", McVersion);
            ServerDir = Ini.S(d, "ServerDir", ServerDir);
            RamGB = Ini.I(d, "RamGB", RamGB);
            JavaPath = Ini.S(d, "JavaPath", JavaPath);
            LaunchMode = Ini.S(d, "LaunchMode", LaunchMode);
            LaunchTarget = Ini.S(d, "LaunchTarget", LaunchTarget);
            LoaderVersion = Ini.S(d, "LoaderVersion", LoaderVersion);
            Installed = Ini.B(d, "Installed", Installed);
            AutoRestart = Ini.B(d, "AutoRestart", AutoRestart);
            BackupEnabled = Ini.B(d, "BackupEnabled", BackupEnabled);
            BackupTime = Ini.S(d, "BackupTime", BackupTime);
            BackupKeep = Ini.I(d, "BackupKeep", BackupKeep);
            DailyRestart = Ini.B(d, "DailyRestart", DailyRestart);
            RestartTime = Ini.S(d, "RestartTime", RestartTime);
            Geyser = Ini.B(d, "Geyser", Geyser);
            JvmArgs = Ini.S(d, "JvmArgs", JvmArgs);
            AikarFlags = Ini.B(d, "AikarFlags", AikarFlags);
            IdleSleep = Ini.B(d, "IdleSleep", IdleSleep);
            BackupOnPause = Ini.B(d, "BackupOnPause", BackupOnPause);
            AutoJoin = Ini.B(d, "AutoJoin", AutoJoin);
            IdleMinutes = Math.Max(1, Math.Min(240, Ini.I(d, "IdleMinutes", IdleMinutes)));
            WelcomeMsg = Ini.S(d, "WelcomeMsg", WelcomeMsg);
            LeaveMsg = Ini.S(d, "LeaveMsg", LeaveMsg);
            StartMsg = Ini.S(d, "StartMsg", StartMsg);
            PauseMotd = Ini.S(d, "PauseMotd", PauseMotd);
            WakeMsg = Ini.S(d, "WakeMsg", WakeMsg);
            PauseTag = Ini.S(d, "PauseTag", PauseTag);
        }

        public static AppConfig LoadFile(string path)
        {
            var c = new AppConfig();
            int id;
            if (!int.TryParse(Path.GetFileNameWithoutExtension(path), out id) || id <= 0) return null;
            c.Id = id;
            c.ReadFrom(Ini.Read(path));
            return c;
        }

        /// <summary>Server dal vecchio config.ini (versioni fino alla 1.3): diventa il server n. 1.</summary>
        public static AppConfig FromLegacy(Dictionary<string, string> d)
        {
            var c = new AppConfig();
            c.Id = 1;
            c.ReadFrom(d);
            c.AutoStart = c.Installed && Ini.B(d, "StartServerOnLaunch", true);
            return c;
        }

        public void Save()
        {
            if (Id <= 0) return;
            lock (this)
            {
                var sb = new StringBuilder();
                sb.AppendLine("Name=" + Ini.OneLine(Name));
                sb.AppendLine("AutoStart=" + AutoStart);
                sb.AppendLine("ServerType=" + ServerType);
                sb.AppendLine("McVersion=" + McVersion);
                sb.AppendLine("ServerDir=" + ServerDir);
                sb.AppendLine("RamGB=" + RamGB);
                sb.AppendLine("JavaPath=" + JavaPath);
                sb.AppendLine("LaunchMode=" + LaunchMode);
                sb.AppendLine("LaunchTarget=" + LaunchTarget);
                sb.AppendLine("LoaderVersion=" + LoaderVersion);
                sb.AppendLine("Installed=" + Installed);
                sb.AppendLine("AutoRestart=" + AutoRestart);
                sb.AppendLine("BackupEnabled=" + BackupEnabled);
                sb.AppendLine("BackupTime=" + BackupTime);
                sb.AppendLine("BackupKeep=" + BackupKeep);
                sb.AppendLine("DailyRestart=" + DailyRestart);
                sb.AppendLine("RestartTime=" + RestartTime);
                sb.AppendLine("Geyser=" + Geyser);
                sb.AppendLine("JvmArgs=" + Ini.OneLine(JvmArgs));
                sb.AppendLine("AikarFlags=" + AikarFlags);
                sb.AppendLine("IdleSleep=" + IdleSleep);
                sb.AppendLine("BackupOnPause=" + BackupOnPause);
                sb.AppendLine("AutoJoin=" + AutoJoin);
                sb.AppendLine("IdleMinutes=" + IdleMinutes);
                sb.AppendLine("WelcomeMsg=" + Ini.OneLine(WelcomeMsg));
                sb.AppendLine("LeaveMsg=" + Ini.OneLine(LeaveMsg));
                sb.AppendLine("StartMsg=" + Ini.OneLine(StartMsg));
                sb.AppendLine("PauseMotd=" + Ini.OneLine(PauseMotd));
                sb.AppendLine("WakeMsg=" + Ini.OneLine(WakeMsg));
                sb.AppendLine("PauseTag=" + Ini.OneLine(PauseTag));
                Ini.Write(FilePath, sb);
            }
        }

        public void DeleteFile()
        {
            try { if (Id > 0 && File.Exists(FilePath)) File.Delete(FilePath); } catch { }
        }
    }

    /// <summary>Impostazioni del programma (valgono per tutti i server): config.ini.</summary>
    public class GlobalConfig
    {
        public int CurrentId = 1;
        public string ServerPriority = "AboveNormal";   // Normal, AboveNormal, High, RealTime
        public bool BoostEnabled = false;
        public bool BoostAggressive = false;
        public bool BoostTrim = true;
        public bool BoostServices = false;      // modalità dedicata: abbassa anche i servizi di Windows (mai quelli critici)
        public bool AutostartAdmin = false;
        public bool CheckUpdates = true;
        public bool PlayitEnabled = false;
        public bool AutoPowerPlan = false;      // Prestazioni eccellenti / Risparmio di energia in automatico
        public string PowerPerfGuid = "";
        public string PerfPlanKind = "ultimate";   // piano con un server acceso: "ultimate" (Prestazioni eccellenti) o "high" (Prestazioni elevate)
        public string PowerSaverGuid = "";
        public string PowerOriginalGuid = "";   // piano che c'era prima, rimesso alla chiusura
        public bool StaggerStart = true;        // all'accensione del PC: un server alla volta
        public bool TempAlert = true;
        public bool KeepAwake = true;
        public bool SaveAllEnabled = false;     // salva il mondo (save-all) di tutti i server accesi agli orari SaveAllTimes
        public string SaveAllTimes = "08:00, 14:00, 20:00";
        public bool BackupAllEnabled = false;   // backup .zip di tutti i server (accesi, in pausa o spenti) alle BackupAllTime
        public string BackupAllTime = "05:00";
        public string SaveAllWeek = "";         // orari per giorno, lunedì..domenica separati da "|" (vuoto = quel giorno no)
        public string BackupAllWeek = "";
        public bool SaverWhenPaused = true;     // "Risparmio di energia" anche quando i server sono solo in pausa
        public string ThemeMode = "auto";       // modalità notte: auto (come Windows), light, dark
        public string PlayitRegion = "global";  // regione dei tunnel playit (diversa da global = solo Premium)

        public readonly List<AppConfig> Servers = new List<AppConfig>();

        /// <summary>Stesso orario nei giorni scelti (days = 7 caratteri lun..dom, '1' = sì).</summary>
        public static string MakeWeek(string times, string days)
        {
            var parts = new string[7];
            for (int i = 0; i < 7; i++)
                parts[i] = (days == null || days.Length < 7 || days[i] == '1') ? (times ?? "").Trim() : "";
            return string.Join("|", parts);
        }

        /// <summary>Orari del giorno i (0 = lunedì) della settimana salvata.</summary>
        public static string DayTimes(string week, int i)
        {
            var parts = (week ?? "").Split('|');
            return i >= 0 && i < parts.Length ? parts[i].Trim() : "";
        }

        public static string SetDay(string week, int i, string times)
        {
            var parts = new string[7];
            for (int k = 0; k < 7; k++) parts[k] = DayTimes(week, k);
            parts[i] = (times ?? "").Replace("|", "").Trim();
            return string.Join("|", parts);
        }

        public static int DayIndex(DateTime when) { return ((int)when.DayOfWeek + 6) % 7; }   // lunedì = 0

        /// <summary>Se false le impostazioni non vengono scritte su disco (test automatici).</summary>
        public bool Persist = true;

        static string FilePath
        {
            get { return Path.Combine(AppConfig.BaseDir, "config.ini"); }
        }

        public static GlobalConfig Load()
        {
            var g = new GlobalConfig();
            var d = Ini.Read(FilePath);
            g.CurrentId = Ini.I(d, "CurrentId", g.CurrentId);
            g.ServerPriority = Ini.S(d, "ServerPriority", g.ServerPriority);
            g.BoostEnabled = Ini.B(d, "BoostEnabled", g.BoostEnabled);
            g.BoostAggressive = Ini.B(d, "BoostAggressive", g.BoostAggressive);
            g.BoostTrim = Ini.B(d, "BoostTrim", g.BoostTrim);
            g.BoostServices = Ini.B(d, "BoostServices", g.BoostServices);
            g.AutostartAdmin = Ini.B(d, "AutostartAdmin", g.AutostartAdmin);
            g.CheckUpdates = Ini.B(d, "CheckUpdates", g.CheckUpdates);
            g.PlayitEnabled = Ini.B(d, "PlayitEnabled", g.PlayitEnabled);
            g.AutoPowerPlan = Ini.B(d, "AutoPowerPlan", g.AutoPowerPlan);
            g.PowerPerfGuid = Ini.S(d, "PowerPerfGuid", g.PowerPerfGuid);
            g.PerfPlanKind = Ini.S(d, "PerfPlanKind", g.PerfPlanKind);
            g.PowerSaverGuid = Ini.S(d, "PowerSaverGuid", g.PowerSaverGuid);
            g.PowerOriginalGuid = Ini.S(d, "PowerOriginalGuid", g.PowerOriginalGuid);
            g.StaggerStart = Ini.B(d, "StaggerStart", g.StaggerStart);
            g.SaverWhenPaused = Ini.B(d, "SaverWhenPaused", g.SaverWhenPaused);
            g.TempAlert = Ini.B(d, "TempAlert", g.TempAlert);
            g.KeepAwake = Ini.B(d, "KeepAwake", g.KeepAwake);
            g.SaveAllEnabled = Ini.B(d, "SaveAllEnabled", g.SaveAllEnabled);
            g.SaveAllTimes = Ini.S(d, "SaveAllTimes", g.SaveAllTimes);
            g.BackupAllEnabled = Ini.B(d, "BackupAllEnabled", g.BackupAllEnabled);
            g.BackupAllTime = Ini.S(d, "BackupAllTime", g.BackupAllTime);
            // 1.7.14 aveva un solo orario + giorni sì/no: lo trasformo in orari per giorno
            g.SaveAllWeek = Ini.S(d, "SaveAllWeek", MakeWeek(g.SaveAllTimes, Ini.S(d, "SaveAllDays", "1111111")));
            g.BackupAllWeek = Ini.S(d, "BackupAllWeek", MakeWeek(g.BackupAllTime, Ini.S(d, "BackupAllDays", "1111111")));
            g.ThemeMode = Ini.S(d, "ThemeMode", g.ThemeMode);
            g.PlayitRegion = Ini.S(d, "PlayitRegion", g.PlayitRegion);
            if (Array.IndexOf(PlayitAgent.RegionKeys, g.PlayitRegion) < 0) g.PlayitRegion = "global";
            if (g.ThemeMode != "light" && g.ThemeMode != "dark") g.ThemeMode = "auto";

            if (Directory.Exists(AppConfig.ServersDir))
            {
                foreach (var f in Directory.GetFiles(AppConfig.ServersDir, "*.ini"))
                {
                    var c = AppConfig.LoadFile(f);
                    if (c != null) g.Servers.Add(c);
                }
            }
            if (g.Servers.Count == 0)
            {
                // primo avvio della 1.4 (o primo avvio in assoluto): il server di prima diventa il n. 1
                var c = AppConfig.FromLegacy(d);
                if (!c.Installed && d.Count == 0) c.Name = "Il mio server";
                g.Servers.Add(c);
                c.Save();
                g.CurrentId = 1;
                // riscrivo config.ini solo se il file del server è stato salvato davvero (niente dati persi)
                if (File.Exists(Path.Combine(AppConfig.ServersDir, "1.ini"))) g.Save();
            }
            g.Servers.Sort((a, b) => a.Id.CompareTo(b.Id));
            if (g.Find(g.CurrentId) == null) g.CurrentId = g.Servers[0].Id;
            return g;
        }

        public AppConfig Find(int id)
        {
            foreach (var s in Servers) if (s.Id == id) return s;
            return null;
        }

        public AppConfig AddServer(string name)
        {
            var c = new AppConfig();
            c.Id = Servers.Count == 0 ? 1 : Servers.Max(s => s.Id) + 1;
            c.Name = name;
            Servers.Add(c);
            c.Save();
            return c;
        }

        public void RemoveServer(AppConfig c)
        {
            Servers.Remove(c);
            c.DeleteFile();
            if (Find(CurrentId) == null && Servers.Count > 0) CurrentId = Servers[0].Id;
            Save();
        }

        public void Save()
        {
            if (!Persist) return;
            lock (this)
            {
                var sb = new StringBuilder();
                sb.AppendLine("# Impostazioni generali. Ogni server ha il suo file nella cartella 'servers'.");
                sb.AppendLine("CurrentId=" + CurrentId);
                sb.AppendLine("ServerPriority=" + ServerPriority);
                sb.AppendLine("BoostEnabled=" + BoostEnabled);
                sb.AppendLine("BoostAggressive=" + BoostAggressive);
                sb.AppendLine("BoostTrim=" + BoostTrim);
                sb.AppendLine("BoostServices=" + BoostServices);
                sb.AppendLine("AutostartAdmin=" + AutostartAdmin);
                sb.AppendLine("CheckUpdates=" + CheckUpdates);
                sb.AppendLine("PlayitEnabled=" + PlayitEnabled);
                sb.AppendLine("AutoPowerPlan=" + AutoPowerPlan);
                sb.AppendLine("PowerPerfGuid=" + PowerPerfGuid);
                sb.AppendLine("PerfPlanKind=" + PerfPlanKind);
                sb.AppendLine("PowerSaverGuid=" + PowerSaverGuid);
                sb.AppendLine("PowerOriginalGuid=" + PowerOriginalGuid);
                sb.AppendLine("StaggerStart=" + StaggerStart);
                sb.AppendLine("SaverWhenPaused=" + SaverWhenPaused);
                sb.AppendLine("TempAlert=" + TempAlert);
                sb.AppendLine("KeepAwake=" + KeepAwake);
                sb.AppendLine("SaveAllEnabled=" + SaveAllEnabled);
                sb.AppendLine("SaveAllTimes=" + SaveAllTimes);
                sb.AppendLine("BackupAllEnabled=" + BackupAllEnabled);
                sb.AppendLine("BackupAllTime=" + BackupAllTime);
                sb.AppendLine("SaveAllWeek=" + SaveAllWeek);
                sb.AppendLine("BackupAllWeek=" + BackupAllWeek);
                sb.AppendLine("ThemeMode=" + ThemeMode);
                sb.AppendLine("PlayitRegion=" + PlayitRegion);
                Ini.Write(FilePath, sb);
            }
        }
    }
}
