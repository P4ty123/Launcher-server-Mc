using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MineServer
{
    public class MainForm : Form
    {
        readonly GlobalConfig gcfg;
        readonly List<ServerSlot> slots = new List<ServerSlot>();
        ServerSlot cur;
        /// <summary>Il server scelto nel menu in alto: tutte le schede lavorano su questo.</summary>
        AppConfig cfg { get { return cur.Cfg; } }
        ServerProcess server { get { return cur.Proc; } }
        readonly List<ServerSlot> startQueue = new List<ServerSlot>();   // accensione scaglionata
        DateTime nextQueuedStart = DateTime.MinValue;
        readonly bool autostartMode, startServerFlag;
        readonly PriorityManager prio = new PriorityManager();
        volatile bool boostRunning;
        bool suppress;
        bool loadingServer;   // true mentre riempio le schede con i dati di un altro server (niente salvataggi)
        bool reallyExit, busy, trayTipShown;
        int tickCount, loadToken;
        string lastMinute = "";
        static readonly Regex Ansi = new Regex(@"\x1B\[[0-9;?]*[A-Za-z]", RegexOptions.Compiled);
        readonly Dictionary<TabPage, Action> layouts = new Dictionary<TabPage, Action>();
        Timer timer;
        NotifyIcon tray;
        TabControl tabs;

        // Installa
        ComboBox cbType, cbVersion, cbLoader;
        Label lblLoader;
        Button btnChangeLoader;
        List<string> loaderValues = new List<string>();
        int loaderToken;
        ServerSlot loaderChanging;
        TextBox txtDir, txtInstallLog;
        CheckBox chkOptim, chkGeyser, chkEula;
        Button btnInstall, btnRefreshVers, btnModpack, btnWorld, btnClientMods, btnDisabledMods;
        ProgressBar progress;
        Label lblStatus, lblInstalled;
        string lastDefaultDir = "";

        // Console
        Label lblState, lblStats;
        DateTime tempAlertAt = DateTime.MinValue;
        CheckBox chkKeepAwake;
        Button btnStart, btnStop, btnRestart;
        TextBox txtLog, txtCmd;
        CheckBox chkAutoRestart;
        NumericUpDown numRadius;

        // Impostazioni
        DataGridView grid;
        NumericUpDown numRam;
        Label lblPropsInfo, lblJvmInfo;
        TextBox txtJvmArgs;
        CheckBox chkAikar;
        CheckBox chkAllProps;

        // Mod
        Label lblAddon;
        TextBox txtSearch;
        ListView lvResults;
        ListBox lbInstalled;
        readonly List<Control> modControls = new List<Control>();
        List<ModHit> lastHits = new List<ModHit>();

        // Backup
        CheckBox chkBackup, chkRestart;
        DateTimePicker dtBackup, dtRestart;
        NumericUpDown numKeep;
        ListBox lbBackups;

        // Sistema
        CheckBox chkPower, chkFirewall, chkAutostartWin;
        Label lblIps, lblLanHint;
        ComboBox cbRegion;
        Label lblRegion;
        bool regionLoading;
        Button btnShowIp, btnFirewall, btnFirewallAll;
        GroupBox gLan, gWhitelist;
        CheckBox chkAutostartAdmin, chkAutoUpdate;
        Label lblUpdate;
        Button btnUpdate;
        UpdateInfo pendingUpdate;
        bool updateBusy;

        // Prestazioni
        Label lblAdmin, lblPrioNow, lblBoost;
        Button btnElevate;
        ComboBox cbPrio, cbLevel;
        CheckBox chkBoost, chkTrim;

        // Pausa automatica e piani energetici
        readonly object powerLock = new object();
        string powerNow;
        CheckBox chkIdle, chkPowerAuto, chkSaverPause, chkBackupPause, chkAutoJoin;
        ComboBox cbPerfPlan;
        Label lblPowerNeedsBoost;
        NumericUpDown numIdle;
        Label lblIdle;

        // Personalizza
        TextBox txtMotd1, txtMotd2, txtWelcome, txtLeave, txtStartMsg, txtPauseMotd, txtPauseTag, txtWakeMsg, lastTextFocus;
        CheckBox chkPreviewPaused;
        int maxPlayers = 20;   // dalla tabella di server.properties (scheda 3)
        PictureBox picIcon;
        ServerListPreview listPreview;
        ChatPreview chatPreview;
        Bitmap pendingIcon;
        bool removeIcon, personalizeLoaded;
        Label lblPersInfo;
        static readonly Regex JoinRx = new Regex(@"\]: ([.*]?[A-Za-z0-9_]{1,16}) joined the game\s*$", RegexOptions.Compiled);
        static readonly Regex LeftRx = new Regex(@"\]: ([.*]?[A-Za-z0-9_]{1,16}) left the game\s*$", RegexOptions.Compiled);

        static readonly string[] TypeLabels =
        {
            "Vanilla  —  server ufficiale Mojang, nessuna modifica",
            "Paper  —  vanilla ottimizzato + plugin  (consigliato per il mini PC)",
            "Fabric  —  mod, ottime mod di performance",
            "Forge  —  mod classiche e modpack (1.18 - 1.20.1)",
            "NeoForge  —  modpack recenti (1.20.2 e successive)"
        };

        static readonly Dictionary<string, string> PropHelp = new Dictionary<string, string>
        {
            { "motd", "Descrizione nella lista server: si cambia nella scheda 7. Personalizza" },
            { "max-players", "Numero massimo di giocatori" },
            { "view-distance", "Distanza visiva in chunk. Più bassa = più leggero (consigliato 6-8)" },
            { "simulation-distance", "Distanza in cui il mondo 'vive' (mob, piante). Consigliato 4-6" },
            { "difficulty", "peaceful, easy, normal, hard" },
            { "gamemode", "survival, creative, adventure, spectator" },
            { "pvp", "true/false: i giocatori possono colpirsi" },
            { "online-mode", "true = solo account Minecraft originali" },
            { "white-list", "true = entrano solo i giocatori in whitelist (comando: whitelist add Nome)" },
            { "server-port", "Porta del server (di solito 25565)" },
            { "spawn-protection", "Raggio protetto attorno allo spawn (0 = nessuno)" },
            { "level-name", "Nome della cartella del mondo" },
            { "level-seed", "Seed del mondo (vale solo per mondi nuovi)" },
            { "hardcore", "true = una sola vita" },
            { "allow-flight", "true = evita kick ingiusti per 'volo' quando c'è lag" },
            { "sync-chunk-writes", "false = salvataggi più veloci (consigliato su SSD)" },
            { "network-compression-threshold", "256 = meno lavoro per la CPU" },
            { "entity-broadcast-range-percentage", "Distanza a cui si vedono le entità (%). 75 = più leggero" },
            { "enable-command-block", "true/false: blocchi comandi attivi" },
            { "max-tick-time", "-1 = il server non si chiude da solo se va in lag forte" }
        };

        /// <summary>Valori predefiniti di Minecraft per le righe da mostrare anche se server.properties non le ha ancora.</summary>
        static readonly Dictionary<string, string> PropDefaults = new Dictionary<string, string>
        {
            { "difficulty", "easy" }, { "gamemode", "survival" }, { "pvp", "true" }, { "online-mode", "true" },
            { "white-list", "false" }, { "spawn-protection", "16" }, { "level-name", "world" }, { "level-seed", "" },
            { "hardcore", "false" }, { "enable-command-block", "false" }
        };

        public MainForm(bool autostart, bool startServer)
        {
            autostartMode = autostart;
            startServerFlag = startServer;
            gcfg = GlobalConfig.Load();
            foreach (var c in gcfg.Servers) AddSlot(c);
            cur = slots.FirstOrDefault(x => x.Cfg.Id == gcfg.CurrentId) ?? slots[0];

            Text = "MineServer Manager " + AppInfo.Version + "  -  " + cur.Cfg.DisplayName;
            Size = new Size(960, 720);
            MinimumSize = new Size(880, 620);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9F);
            Icon = AppIcon();

            tabs = new ThemedTabControl();
            tabs.Dock = DockStyle.Fill;
            Controls.Add(tabs);
            BuildServerBar();

            BuildServersTab();
            BuildInstallTab();
            BuildConsoleTab();
            BuildSettingsTab();
            BuildModsTab();
            BuildAutoTab();
            BuildPlayersTab();
            BuildCustomizeTab();
            BuildPcTab();
            BuildTray();

            tabs.SelectedIndexChanged += (s, e) => OnTabChanged();

            timer = new Timer();
            timer.Interval = 250;
            timer.Tick += (s, e) => OnTick();
            timer.Start();
        }

        // ================================================================== utilità UI

        void UI(Action a)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(a); } catch { }
            }
            else a();
        }

        void Msg(string s)
        {
            MessageBox.Show(this, s, "MineServer Manager", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        bool Ask(string s)
        {
            return MessageBox.Show(this, s, "MineServer Manager", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        }

        TabPage NewTab(string title)
        {
            var p = new TabPage(title);
            p.UseVisualStyleBackColor = true;
            tabs.TabPages.Add(p);
            return p;
        }

        static T Put<T>(Control parent, T c, int x, int y, int w, int h) where T : Control
        {
            c.Location = new Point(x, y);
            if (w > 0) c.Width = w;
            if (h > 0) c.Height = h;
            parent.Controls.Add(c);
            return c;
        }

        static Label Lbl(Control p, string text, int x, int y)
        {
            var l = new Label();
            l.Text = text;
            l.AutoSize = true;
            return Put(p, l, x, y + 3, 0, 0);
        }

        static Button Btn(Control p, string text, int x, int y, int w, EventHandler click)
        {
            var b = new Button();
            b.Text = text;
            b.Click += click;
            return Put(p, b, x, y, w, 28);
        }

        static CheckBox Chk(Control p, string text, int x, int y, bool value)
        {
            var c = new CheckBox();
            c.Text = text;
            c.AutoSize = true;
            c.Checked = value;
            return Put(p, c, x, y, 0, 0);
        }

        void RegisterLayout(TabPage p, Action a)
        {
            layouts[p] = a;
            p.Resize += (s, e) => a();
        }

        void LayoutAll()
        {
            foreach (var a in layouts.Values) a();
        }

        static Icon AppIcon()
        {
            try
            {
                var ic = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (ic != null) return ic;
            }
            catch { }
            return MakeIcon();
        }

        static Icon MakeIcon()
        {
            var bmp = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bmp))
            using (var dirt = new SolidBrush(Color.FromArgb(134, 96, 67)))
            using (var dirt2 = new SolidBrush(Color.FromArgb(105, 74, 52)))
            using (var grass = new SolidBrush(Color.FromArgb(106, 170, 64)))
            using (var grass2 = new SolidBrush(Color.FromArgb(76, 140, 44)))
            {
                g.Clear(Color.Transparent);
                g.FillRectangle(dirt, 2, 2, 28, 28);
                g.FillRectangle(dirt2, 8, 18, 4, 4);
                g.FillRectangle(dirt2, 20, 24, 4, 4);
                g.FillRectangle(dirt2, 22, 14, 3, 3);
                g.FillRectangle(grass, 2, 2, 28, 9);
                g.FillRectangle(grass2, 6, 11, 4, 4);
                g.FillRectangle(grass2, 16, 11, 4, 6);
                g.FillRectangle(grass2, 26, 11, 4, 3);
            }
            return Icon.FromHandle(bmp.GetHicon());
        }

        string SelType()
        {
            int i = cbType.SelectedIndex;
            return Installer.Types[i < 0 ? 1 : i];
        }

        string DefaultDir(string type)
        {
            return ServerTools.DefaultDir(type, gcfg.Servers, cfg);
        }

        string AddonDir()
        {
            return Path.Combine(cfg.ServerDir, Installer.AddonFolder(cfg.ServerType));
        }

        static void OpenFolder(string path)
        {
            try
            {
                Directory.CreateDirectory(path);
                Process.Start("explorer.exe", "\"" + path + "\"");
            }
            catch { }
        }

        // ================================================================== 1. INSTALLA

        void BuildInstallTab()
        {
            var p = NewTab("1. Installa");
            lblInstalled = Lbl(p, "", 12, 10);
            lblInstalled.Font = new Font(Font, FontStyle.Bold);

            Lbl(p, "Tipo di server:", 12, 45);
            cbType = new ComboBox();
            cbType.DropDownStyle = ComboBoxStyle.DropDownList;
            cbType.Items.AddRange(TypeLabels);
            Put(p, cbType, 160, 45, 460, 0);

            Lbl(p, "Versione Minecraft:", 12, 80);
            cbVersion = new ComboBox();
            cbVersion.DropDownStyle = ComboBoxStyle.DropDownList;
            cbVersion.MaxDropDownItems = 20;
            Put(p, cbVersion, 160, 80, 120, 0);
            btnRefreshVers = Btn(p, "Aggiorna elenco", 288, 78, 112, (s, e) => LoadVersions());
            lblLoader = Lbl(p, "Forge:", 410, 82);
            cbLoader = new ComboBox();
            cbLoader.DropDownStyle = ComboBoxStyle.DropDownList;
            cbLoader.MaxDropDownItems = 20;
            Put(p, cbLoader, 478, 80, 170, 0);
            btnChangeLoader = Btn(p, "Cambia solo Forge...", 656, 78, 170, (s, e) => ChangeLoaderClick());
            themeTip.SetToolTip(btnChangeLoader, "Cambia la versione del loader del server già installato: mondo, mod e impostazioni restano.");
            cbVersion.SelectedIndexChanged += (s, e) => LoadLoaderVersions();

            Lbl(p, "Cartella del server:", 12, 115);
            txtDir = Put(p, new TextBox(), 160, 115, 460, 0);
            Btn(p, "Sfoglia...", 630, 113, 90, (s, e) =>
            {
                using (var d = new FolderBrowserDialog())
                {
                    d.Description = "Scegli la cartella del server (meglio se vuota)";
                    if (d.ShowDialog(this) == DialogResult.OK) txtDir.Text = d.SelectedPath;
                }
            });

            chkOptim = Chk(p, "", 160, 150, true);
            chkGeyser = Chk(p, "Fai entrare anche giocatori Bedrock (telefono, console) con Geyser", 160, 175, cfg.Geyser);
            chkEula = Chk(p, "Accetto l'EULA di Minecraft (obbligatoria per avviare un server)", 160, 200, false);
            var link = new LinkLabel();
            link.Text = "leggi l'EULA";
            link.AutoSize = true;
            link.LinkClicked += (s, e) => { try { Process.Start("https://aka.ms/MinecraftEULA"); } catch { } };
            Put(p, link, 560, 201, 0, 0);

            btnInstall = Btn(p, "Installa server", 160, 235, 200, (s, e) => DoInstall());
            btnInstall.Height = 36;
            btnInstall.Font = new Font(Font, FontStyle.Bold);
            btnModpack = Btn(p, "Importa modpack...", 370, 235, 200, (s, e) => ImportModpack());
            btnModpack.Height = 36;
            themeTip.SetToolTip(btnModpack, "Da Modrinth o CurseForge, tutto in un colpo.");
            btnWorld = Btn(p, "Importa mondo...", 580, 235, 180, (s, e) => ImportWorld());
            btnWorld.Height = 36;
            themeTip.SetToolTip(btnWorld, "Metti nel server scelto un mondo che hai già (single player o di un altro server).");

            progress = Put(p, new ProgressBar(), 160, 282, 460, 18);
            lblStatus = Lbl(p, "", 630, 280);

            txtInstallLog = new TextBox();
            txtInstallLog.Multiline = true;
            txtInstallLog.ReadOnly = true;
            txtInstallLog.ScrollBars = ScrollBars.Vertical;
            txtInstallLog.BackColor = Color.White;
            Put(p, txtInstallLog, 12, 312, 800, 200);

            RegisterLayout(p, () =>
            {
                if (p.ClientSize.Width < 200) return;
                txtInstallLog.Size = new Size(p.ClientSize.Width - 24, Math.Max(60, p.ClientSize.Height - 312 - 12));
            });

            cbType.SelectedIndexChanged += (s, e) => OnTypeChanged();
            int ti = Array.IndexOf(Installer.Types, cfg.ServerType);
            cbType.SelectedIndex = ti < 0 ? 1 : ti;
            if (cfg.Installed && cfg.ServerDir != "") txtDir.Text = cfg.ServerDir;
        }

        void OnTypeChanged()
        {
            string t = SelType();
            string def = DefaultDir(t);
            if (txtDir.Text.Trim() == "" || txtDir.Text == lastDefaultDir) txtDir.Text = def;
            lastDefaultDir = def;

            if (t == "Vanilla")
            {
                chkOptim.Text = "Su Vanilla non si possono aggiungere ottimizzazioni (per quelle scegli Paper o Fabric)";
                chkOptim.Enabled = false;
            }
            else if (t == "Paper")
            {
                chkOptim.Text = "Installa il plugin Chunky (serve per pre-generare il mondo)";
                chkOptim.Enabled = true;
            }
            else
            {
                chkOptim.Text = "Installa le mod di ottimizzazione: " + Installer.TickName(t) + ", " + string.Join(", ", Installer.Recommended(t));
                chkOptim.Enabled = true;
            }
            chkGeyser.Enabled = t == "Paper" || t == "Fabric" || t == "NeoForge";
            bool hasLoader = Installer.HasLoader(t);
            lblLoader.Visible = cbLoader.Visible = btnChangeLoader.Visible = hasLoader;
            lblLoader.Text = t == "Fabric" ? "Loader:" : t + ":";
            btnChangeLoader.Text = "Cambia solo " + (t == "Fabric" ? "il loader" : t) + "...";
            if (!chkGeyser.Enabled) chkGeyser.Checked = false;
            if (IsHandleCreated) LoadVersions();
        }

        void LoadVersions()
        {
            string t = SelType();
            int token = ++loadToken;
            cbVersion.Items.Clear();
            cbVersion.Items.Add("Caricamento...");
            cbVersion.SelectedIndex = 0;
            cbVersion.Enabled = false;
            Task.Run(() =>
            {
                List<string> vers = null;
                string err = null;
                try { vers = Installer.GetVersions(t); }
                catch (Exception ex) { err = ex.Message; }
                UI(() =>
                {
                    if (token != loadToken) return;
                    cbVersion.Items.Clear();
                    cbVersion.Enabled = true;
                    if (vers == null || vers.Count == 0)
                    {
                        cbVersion.Items.Add("(errore: controlla internet)");
                        cbVersion.SelectedIndex = 0;
                        AppendInstallLog("Impossibile scaricare l'elenco delle versioni: " + (err ?? "nessuna versione trovata"));
                        return;
                    }
                    cbVersion.Items.AddRange(vers.ToArray());
                    int i = cfg.ServerType == t ? vers.IndexOf(cfg.McVersion) : -1;
                    cbVersion.SelectedIndex = i >= 0 ? i : 0;
                });
            });
        }

        void AppendInstallLog(string s)
        {
            if (txtInstallLog.TextLength > 300000) txtInstallLog.Clear();
            txtInstallLog.AppendText(s + "\r\n");
        }

        void SetBusy(bool b, string status)
        {
            busy = b;
            btnInstall.Enabled = !b;
            if (btnModpack != null) btnModpack.Enabled = !b;
            if (btnWorld != null) btnWorld.Enabled = !b;
            cbType.Enabled = !b;
            cbVersion.Enabled = !b;
            btnRefreshVers.Enabled = !b;
            if (cbLoader != null) cbLoader.Enabled = !b && loaderValues.Count > 0;
            if (btnChangeLoader != null) btnChangeLoader.Enabled = !b;
            lblStatus.Text = status;
            if (!b)
            {
                progress.Style = ProgressBarStyle.Blocks;
                progress.Value = 0;
            }
        }

        void DoInstall()
        {
            if (busy) return;
            if (server.IsRunning) { Msg("Ferma il server prima di installare o aggiornare."); return; }
            if (!chkEula.Checked) { Msg("Per installare un server devi accettare l'EULA di Minecraft."); return; }
            string t = SelType();
            string ver = cbVersion.SelectedItem as string;
            if (ver == null || ver.Length == 0 || !char.IsDigit(ver[0])) { Msg("Scegli una versione di Minecraft."); return; }
            string dir = txtDir.Text.Trim();
            if (dir == "") { Msg("Scegli una cartella per il server."); return; }

            // server già installato + tipo o cartella diversi: di solito si vuole un server NUOVO, non perdere questo dall'elenco
            if (cfg.Installed && (cfg.ServerType != t ||
                !string.Equals(ServerTools.Full(cfg.ServerDir), ServerTools.Full(dir), StringComparison.OrdinalIgnoreCase)))
            {
                string old = cfg.DisplayName + " (" + cfg.ServerType + " " + cfg.McVersion + ")";
                int pick = ChooseOne("Installa server", "\"" + old + "\" è già installato.\nCosa vuoi fare?",
                    new[]
                    {
                        "Crea un NUOVO server " + t + " " + ver + "  (\"" + cfg.DisplayName + "\" resta com'è, consigliato)",
                        "Sostituisci \"" + cfg.DisplayName + "\" con " + t + " " + ver + "  (i suoi file restano sul disco)"
                    });
                if (pick < 0) return;
                if (pick == 0)
                {
                    var nc = gcfg.AddServer(t + " " + ver);
                    if (slots.Any(x => x.Cfg.Installed)) nc.RamGB = Math.Min(cfg.RamGB, 4);
                    nc.Save();
                    var nsl = AddSlot(nc);
                    RebuildCombo();
                    SwitchTo(nsl);
                    tabs.SelectedIndex = 1;
                    dir = DefaultDir(t);
                    txtDir.Text = dir;
                }
            }

            if (Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any())
            {
                bool same = cfg.Installed && string.Equals(Path.GetFullPath(cfg.ServerDir).TrimEnd('\\'),
                    Path.GetFullPath(dir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) && cfg.ServerType == t;
                string q = same
                    ? "In questa cartella c'è già un server " + t + ".\nLo aggiorno a " + ver + " mantenendo il mondo?\n\n(Consiglio: fai prima un backup dalla scheda 5. Backup, riavvii e pausa.)"
                    : "La cartella non è vuota.\nMettere un tipo di server diverso nella stessa cartella può creare problemi (mod incompatibili).\n\nContinuare lo stesso?";
                if (!Ask(q)) return;
            }

            bool optim = chkOptim.Enabled && chkOptim.Checked;
            bool gey = chkGeyser.Enabled && chkGeyser.Checked;
            string loaderSel = Installer.HasLoader(t) ? SelLoader() : null;
            SetBusy(true, "Installazione in corso...");

            var inst = new Installer();
            inst.Log = s => UI(() => AppendInstallLog(s));
            inst.Progress = pc => UI(() =>
            {
                if (pc < 0) progress.Style = ProgressBarStyle.Marquee;
                else
                {
                    progress.Style = ProgressBarStyle.Blocks;
                    progress.Value = Math.Max(0, Math.Min(100, pc));
                }
            });

            Task.Run(() =>
            {
                string err = null;
                try { inst.InstallServer(cfg, t, ver, dir, optim, gey, loaderSel); }
                catch (Exception ex) { err = ex.Message; }
                UI(() =>
                {
                    SetBusy(false, err == null ? "Fatto!" : "Errore");
                    if (err != null)
                    {
                        AppendInstallLog("ERRORE: " + err);
                        Msg("Installazione non riuscita:\n\n" + err);
                        return;
                    }
                    AppendInstallLog("=== Installazione completata ===");
                    EnsureUniquePort(cur);
                    RefreshAll();
                    Msg("Server installato!\n\nVai nella scheda Console e premi Avvia.\nIl primo avvio è più lento perché genera il mondo.");
                    tabs.SelectedIndex = 2;
                });
            });
        }

        /// <summary>Versione del loader scelta nel menu (null = consigliata).</summary>
        string SelLoader()
        {
            int i = cbLoader.SelectedIndex;
            if (i < 0 || i >= loaderValues.Count) return null;
            return loaderValues[i];
        }

        void LoadLoaderVersions()
        {
            string t = SelType();
            string ver = cbVersion.SelectedItem as string;
            int token = ++loaderToken;
            loaderValues.Clear();
            cbLoader.Items.Clear();
            if (!Installer.HasLoader(t) || ver == null || ver.Length == 0 || !char.IsDigit(ver[0]))
            {
                cbLoader.Enabled = false;
                return;
            }
            cbLoader.Items.Add("Caricamento...");
            cbLoader.SelectedIndex = 0;
            cbLoader.Enabled = false;
            Task.Run(() =>
            {
                List<string> list = null;
                string rec = null;
                try { list = Installer.GetLoaderVersions(t, ver, out rec); }
                catch { }
                UI(() =>
                {
                    if (token != loaderToken) return;
                    cbLoader.Items.Clear();
                    loaderValues.Clear();
                    if (list == null || list.Count == 0)
                    {
                        cbLoader.Items.Add("consigliata");
                        loaderValues.Add(null);
                        cbLoader.SelectedIndex = 0;
                        return;
                    }
                    foreach (var v in list)
                    {
                        string lab = v;
                        if (v == rec) lab += "  (consigliata)";
                        else if (Installer.IsBetaLoader(v)) lab += "  (beta)";
                        cbLoader.Items.Add(lab);
                        loaderValues.Add(v);
                    }
                    // il server scelto usa già questo loader: mostra la sua versione, altrimenti la consigliata
                    string mine = cfg.Installed && cfg.ServerType == t && cfg.McVersion == ver ? Installer.CurrentLoader(cfg) : null;
                    int i = mine != null ? loaderValues.IndexOf(mine) : -1;
                    if (i < 0 && rec != null) i = loaderValues.IndexOf(rec);
                    cbLoader.SelectedIndex = i >= 0 ? i : 0;
                    cbLoader.Enabled = !busy;
                });
            });
        }

        void ChangeLoaderClick()
        {
            if (busy) return;
            string t = SelType();
            var sl = cur;
            var c = sl.Cfg;
            if (!c.Installed) { Msg("Il server scelto non è ancora installato: usa \"Installa server\" e scegli lì la versione."); return; }
            if (!Installer.HasLoader(c.ServerType)) { Msg("\"" + c.DisplayName + "\" è un server " + c.ServerType + ": non ha Forge, NeoForge o Fabric da cambiare."); return; }
            if (c.ServerType != t) { Msg("\"" + c.DisplayName + "\" è un server " + c.ServerType + ": scegli " + c.ServerType + " in \"Tipo di server\"."); return; }
            string ver = cbVersion.SelectedItem as string;
            if (ver != c.McVersion)
            {
                Msg("Per cambiare solo " + Installer.LoaderName(t) + " lascia la stessa versione di Minecraft del server (" + c.McVersion + ").\n\n" +
                    "Cambiare versione di Minecraft è un'altra cosa (può rovinare mondo e mod).");
                return;
            }
            string lv = SelLoader();
            if (lv == null) { Msg("Scegli una versione nel menu \"" + lblLoader.Text.TrimEnd(':') + "\"."); return; }
            string now = Installer.CurrentLoader(c);
            if (lv == now) { Msg("\"" + c.DisplayName + "\" usa già " + Installer.LoaderName(t) + " " + lv + "."); return; }
            if (sl.Proc.IsRunning || sl.Sleeping) { Msg("Ferma prima \"" + c.DisplayName + "\" (scheda 2. Console, pulsante Ferma), poi riprova."); return; }
            if (!Ask("Cambio " + Installer.LoaderName(t) + " di \"" + c.DisplayName + "\"\n\n" +
                     "da:  " + (now ?? "(sconosciuta)") + "\na:    " + lv + "\n\n" +
                     "Il mondo, le mod e le impostazioni NON vengono toccati: cambia solo il programma che avvia il server.\n" +
                     "Se non va, puoi sempre rimettere la versione di prima da qui.\n\nProcedo?")) return;

            loaderChanging = sl;
            SetBusy(true, "Cambio " + Installer.LoaderName(t) + "...");
            var inst = new Installer();
            inst.Log = s => UI(() => AppendInstallLog(s));
            inst.Progress = pc => UI(() =>
            {
                if (pc < 0) progress.Style = ProgressBarStyle.Marquee;
                else { progress.Style = ProgressBarStyle.Blocks; progress.Value = Math.Max(0, Math.Min(100, pc)); }
            });
            Task.Run(() =>
            {
                string err = null;
                try { inst.ChangeLoader(c, lv); }
                catch (Exception ex) { err = ex.Message; }
                UI(() =>
                {
                    loaderChanging = null;
                    SetBusy(false, err == null ? "Fatto!" : "Errore");
                    if (err != null)
                    {
                        AppendInstallLog("ERRORE: " + err);
                        Msg("Cambio non riuscito, il server resta com'era:\n\n" + err);
                        return;
                    }
                    AppendInstallLog("=== " + Installer.LoaderName(t) + " " + lv + " installato ===");
                    sl.Add("[Manager] " + Installer.LoaderName(t) + " cambiato a " + lv + ".");
                    RefreshAll();
                    Msg("Fatto: \"" + c.DisplayName + "\" ora usa " + Installer.LoaderName(t) + " " + lv + ".\n\nVai nella scheda Console e premi Avvia.");
                });
            });
        }

        void UpdateInstalledLabel()
        {
            string lv = cfg.Installed && Installer.HasLoader(cfg.ServerType) ? Installer.CurrentLoader(cfg) : null;
            lblInstalled.Text = cfg.Installed
                ? "Server installato: " + cfg.ServerType + " " + cfg.McVersion +
                  (lv != null ? " (" + Installer.LoaderName(cfg.ServerType) + " " + lv + ")" : "") + "   →   " + cfg.ServerDir
                : "Nessun server installato: scegli tipo e versione, poi premi Installa.";
            lblInstalled.ForeColor = cfg.Installed ? Color.DarkGreen : Color.DarkOrange;
        }

        // ================================================================== 2. CONSOLE

        void BuildConsoleTab()
        {
            var p = NewTab("2. Console");
            lblState = Lbl(p, "● Fermo", 12, 12);
            lblState.Font = new Font("Segoe UI", 11F, FontStyle.Bold);
            btnStart = Btn(p, "Avvia", 150, 10, 100, (s, e) => StartServer());
            btnStop = Btn(p, "Ferma", 255, 10, 100, (s, e) => StopServer());
            btnRestart = Btn(p, "Riavvia", 360, 10, 100, (s, e) => RestartServer());
            lblStats = Lbl(p, "", 480, 14);
            lblStats.Click += (s, e) => ExplainTemp();


            txtLog = new TextBox();
            txtLog.Tag = "keep";   // la console è già scura
            txtLog.Multiline = true;
            txtLog.ReadOnly = true;
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.BackColor = Color.FromArgb(24, 24, 24);
            txtLog.ForeColor = Color.Gainsboro;
            txtLog.Font = new Font("Consolas", 9F);
            Put(p, txtLog, 12, 46, 800, 300);

            txtCmd = Put(p, new TextBox(), 12, 400, 500, 0);
            txtCmd.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { SendCmd(); e.SuppressKeyPress = true; }
            };
            var btnSend = Btn(p, "Invia comando", 520, 398, 110, (s, e) => SendCmd());

            var bList = Btn(p, "Chi è online?", 12, 440, 110, (s, e) => QuickCmd("list"));
            var bSave = Btn(p, "Salva mondo", 128, 440, 110, (s, e) => QuickCmd("save-all"));
            var lblR = Lbl(p, "Raggio (blocchi):", 260, 440);
            numRadius = new NumericUpDown();
            numRadius.Minimum = 500;
            numRadius.Maximum = 20000;
            numRadius.Increment = 500;
            numRadius.Value = 3000;
            Put(p, numRadius, 365, 443, 75, 0);
            var bGen = Btn(p, "Pre-genera mondo", 448, 440, 140, (s, e) => Pregen());
            var bStopGen = Btn(p, "Ferma pre-generazione", 594, 440, 160, (s, e) => StopPregen());
            var bLag = Btn(p, "Trova cosa fa lag", 760, 440, 140, (s, e) => FindLag());

            RegisterLayout(p, () =>
            {
                int w = p.ClientSize.Width, h = p.ClientSize.Height;
                if (w < 200 || h < 200) return;
                txtLog.Size = new Size(w - 24, h - 46 - 90);
                int y1 = h - 80;
                txtCmd.Location = new Point(12, y1 + 3);
                txtCmd.Width = w - 24 - 120;
                btnSend.Location = new Point(w - 12 - 110, y1);
                int y2 = h - 40;
                bList.Top = y2; bSave.Top = y2; bGen.Top = y2; bStopGen.Top = y2; bLag.Top = y2;
                lblR.Top = y2 + 6;
                numRadius.Top = y2 + 3;
            });
        }

        void StartServer()
        {
            StartSlot(cur, false);
        }

        /// <summary>Accende un server. quiet = all'accensione del PC / automatico: niente finestre, solo log.</summary>
        bool StartSlot(ServerSlot s, bool quiet)
        {
            if (!s.Cfg.Installed) { if (!quiet) Msg("Prima installa il server (scheda 1)."); return false; }
            if (s.Proc.IsRunning) return true;
            if (s == loaderChanging) { if (!quiet) Msg("Sto cambiando la versione del loader di questo server: aspetta che finisca (scheda 1)."); return false; }
            if (s.Sleeping)
            {
                s.Sleeping = false;
                s.Wake.Stop();
            }
            var other = ServerTools.PortConflict(s, slots);
            if (other != null)
            {
                string m = "'" + s.Cfg.DisplayName + "' usa la stessa porta di '" + other.Cfg.DisplayName + "', che è già acceso.\n" +
                           "Cambia la porta (server-port) nella scheda Impostazioni di uno dei due.";
                s.Add("[Manager] Non avviato: " + m.Replace("\n", " "));
                if (!quiet) Msg(m);
                RefreshServerList();
                return false;
            }
            int need = s.Cfg.RamGB, used = slots.Where(x => x != s && x.IsActive).Sum(x => x.Cfg.RamGB);
            int total = ServerTools.TotalRamGB();
            if (total > 0 && used > 0 && need + used > total - 2)
            {
                string m = "RAM insufficiente: '" + s.Cfg.DisplayName + "' chiede " + need + " GB, gli altri server ne usano già " + used +
                           " GB e il PC ne ha " + total + ".";
                if (quiet) { s.Add("[Manager] Non avviato: " + m); RefreshServerList(); return false; }
                if (!Ask(m + "\n\nWindows diventerebbe molto lento. Accendere lo stesso?\n(Consiglio: abbassa la RAM nella scheda Impostazioni o spegni un altro server.)"))
                    return false;
            }
            if (s.Cfg.Geyser)
            {
                foreach (var f in ServerTools.GeyserConfigs(s.Cfg.ServerDir))
                {
                    try { if (ServerTools.SetGeyserPort(f, ServerTools.BedrockPort(s.Cfg))) s.Add("[Manager] Porta Bedrock impostata a " + ServerTools.BedrockPort(s.Cfg) + "."); }
                    catch { }
                }
            }
            s.EmptySince = DateTime.MinValue;
            s.LastPlayers = -1;
            try { s.Proc.Start(); }
            catch (Exception ex)
            {
                s.Add("[Manager] Impossibile avviare il server: " + ex.Message);
                if (!quiet) Msg("Impossibile avviare '" + s.Cfg.DisplayName + "':\n" + ex.Message);
                return false;
            }
            if (s == cur) UpdateState();
            RefreshServerList();
            return true;
        }

        void StopServer()
        {
            StopSlot(cur);
        }

        void StopSlot(ServerSlot s)
        {
            if (s.Sleeping)
            {
                s.Sleeping = false;
                s.Wake.Stop();
                s.Add("[Pausa] Pausa annullata: il server resta spento e non si riaccenderà da solo.");
                if (s == cur) UpdateState();
                RefreshServerList();
                Task.Run(() => ApplyPowerPlan());
                return;
            }
            if (!s.Proc.IsRunning) return;
            if (s == cur)
            {
                lblState.Text = "● Arresto in corso...";
                lblState.ForeColor = Color.DarkOrange;
            }
            Task.Run(() => s.Proc.Stop());
            RefreshServerList();
        }

        void RestartServer()
        {
            RestartSlot(cur);
        }

        void RestartSlot(ServerSlot s)
        {
            if (!s.Cfg.Installed) return;
            // in pausa (o spento) "Riavvia" = accendi: prima si libera la porta tenuta dalla pausa,
            // altrimenti il server non riesce ad aprirla, crasha e il riavvio automatico lo ripete all'infinito
            if (s.Sleeping || !s.Proc.IsRunning)
            {
                if (s.Sleeping) s.Add("[Pausa] Riavvio richiesto: esco dalla pausa e accendo il server.");
                StartSlot(s, false);
                return;
            }
            if (s == cur)
            {
                lblState.Text = "● Riavvio in corso...";
                lblState.ForeColor = Color.DarkOrange;
            }
            Task.Run(() =>
            {
                try { s.Proc.Restart(); }
                catch (Exception ex) { s.Add("[Manager] Errore nel riavvio: " + ex.Message); }
            });
        }

        /// <summary>Messaggio nella console del server scelto.</summary>
        void Log(string line)
        {
            cur.Add(line);
        }

        void SendCmd()
        {
            string c = txtCmd.Text.Trim();
            if (c == "") return;
            if (c.StartsWith("/")) c = c.Substring(1);
            if (server.SendCommand(c)) Log("> " + c);
            else Log("[Manager] Il server non è acceso.");
            txtCmd.Clear();
        }

        void QuickCmd(string c)
        {
            if (server.SendCommand(c)) Log("> " + c);
            else Msg("Il server non è acceso.");
        }

        bool HasAddon(string name)
        {
            string f = AddonDir();
            return Directory.Exists(f) &&
                   Directory.GetFiles(f, "*.jar").Any(x => Path.GetFileName(x).ToLower().Contains(name));
        }

        void Pregen()
        {
            if (cfg.ServerType == "Vanilla") { Msg("Su Vanilla la pre-generazione non è disponibile: serve Paper, Fabric o Forge con Chunky."); return; }
            if (!server.IsRunning) { Msg("Avvia prima il server."); return; }
            if (!HasAddon("chunky")) { Msg("Serve Chunky: installalo dalla scheda 'Mod / Plugin' (cerca \"Chunky\"), poi riavvia il server."); return; }
            int r = (int)numRadius.Value;
            server.SendCommand("chunky radius " + r);
            server.SendCommand("chunky start");
            Log("[Manager] Pre-generazione avviata (raggio " + r + " blocchi). Sull'N95 può richiedere qualche ora: puoi giocare intanto, ma è meglio lasciarlo lavorare da solo.");
        }

        /// <summary>
        /// Ferma la pre-generazione di Chunky. Chunky chiede di confermare con "chunky confirm":
        /// lo mando subito io, così non bisogna scriverlo mentre la console scorre.
        /// </summary>
        void StopPregen()
        {
            if (!server.IsRunning) { Msg("Il server non è acceso."); return; }
            server.SendCommand("chunky cancel");
            Log("> chunky cancel");
            server.SendCommand("chunky confirm");
            Log("> chunky confirm");
            cur.LastChunky = DateTime.MinValue;   // la pausa automatica torna a funzionare subito
            Log("[Manager] Pre-generazione fermata. I pezzi di mondo già generati restano salvati; se la riavvii, Chunky li salta in fretta.");
        }

        void UpdateState()
        {
            bool r = server.IsRunning;
            if (!r && cur.Sleeping)
            {
                lblState.Text = "● In pausa";
                lblState.ForeColor = Color.SteelBlue;
            }
            else if (!(lblState.Text.Contains("in corso") && r))
            {
                lblState.Text = r ? "● Acceso" : "● Fermo";
                lblState.ForeColor = r ? Color.ForestGreen : Color.Firebrick;
            }
            btnStart.Enabled = !r && cfg.Installed;
            btnStop.Enabled = r || cur.Sleeping;
            btnRestart.Enabled = cfg.Installed;
            if (tray != null)
            {
                int on = slots.Count(x => x.IsRunning), zz = slots.Count(x => x.Sleeping);
                string t = "MineServer Manager - " + (on == 0 ? "nessun server acceso" : on == 1 ? "1 server acceso" : on + " server accesi") +
                           (zz > 0 ? ", " + zz + " in pausa" : "");
                tray.Text = t.Length > 63 ? t.Substring(0, 63) : t;
            }
            UpdateServerBarState();
        }

        void UpdateStats()
        {
            long ram; double cpu; TimeSpan up;
            if (server.GetStats(out ram, out cpu, out up))
            {
                string upS = up.TotalHours >= 1
                    ? ((int)up.TotalHours) + "h " + up.Minutes + "m"
                    : up.Minutes + "m " + up.Seconds + "s";
                lblStats.Text = "RAM usata: " + ram + " MB    CPU: " + cpu.ToString("0") + "%" + TempText() + "    Acceso da: " + upS +
                                "    Priorità: " + PriorityManager.CurrentClassName(server.Pid);
                if (lblState.Text.Contains("in corso") && (DateTime.Now - server.StartedAt).TotalSeconds > 5 && !server.StopRequested)
                    lblState.Text = "● Acceso";
                if (cfg.IdleSleep && cur.EmptySince != DateTime.MinValue)
                    lblStats.Text += "    Vuoto da " + (int)(DateTime.Now - cur.EmptySince).TotalMinutes + " min";
            }
            else
            {
                lblStats.Text = cur.Sleeping ? "Si riaccende da solo appena un giocatore prova a entrare." : "";
                string tt = TempText();
                if (tt.Length > 0) lblStats.Text = (lblStats.Text.Length > 0 ? lblStats.Text + "    " : "") + "Processore: " + tt.Substring(3);
            }
            UpdateTemp();
            if (lblPrioNow != null)
                lblPrioNow.Text = server.IsRunning ? "Priorità attuale: " + PriorityManager.CurrentClassName(server.Pid) : "(server spento)";
            UpdateState();
        }

        /// <summary>"  ·  63 °C" accanto all'uso della CPU nella Console; vuoto se il PC non ha un sensore leggibile.</summary>
        string TempText()
        {
            string src; bool precise;
            double t = CpuTemp.Latest(out src, out precise);
            if (double.IsNaN(t)) return " · ? °C (clicca qui)";   // Windows non la dà: un clic spiega come vederla
            return " · " + t.ToString("0") + " °C" + (t >= 90 ? " (troppo calda!)" : "");
        }

        void ExplainTemp()
        {
            string src; bool precise;
            double t = CpuTemp.Latest(out src, out precise);
            if (!double.IsNaN(t) && precise) return;
            string head = double.IsNaN(t)
                ? "Su questo PC Windows non dà la temperatura del processore (succede su molti mini PC e con ReviOS)."
                : "La temperatura che vedi viene da " + src + ": è solo indicativa.";
            if (Ask(head + "\n\nPer vederla precisa (Intel e AMD):\n" +
                    "1. Scarica LibreHardwareMonitor (gratis) ed estrai lo zip, per esempio in C:\\LibreHardwareMonitor.\n" +
                    "2. Avvialo come amministratore.\n" +
                    "3. Nel menu Options attiva \"Remote Web Server\" > \"Run\" (porta 8085), e se vuoi anche\n" +
                    "   \"Start Minimized\", \"Minimize To Tray\" e \"Run On Windows Startup\".\n" +
                    "4. Lascialo acceso: entro pochi secondi la temperatura compare qui.\n\n" +
                    "Apro la pagina per scaricarlo?"))
            {
                try { Process.Start(CpuTemp.LhmUrl); } catch { }
            }
        }

        /// <summary>Spiegazione al passaggio del mouse e avviso sopra i 90 °C (al massimo ogni 30 minuti).</summary>
        void UpdateTemp()
        {
            string src; bool precise;
            double t = CpuTemp.Latest(out src, out precise);
            bool has = !double.IsNaN(t);
            string tip = has
                ? "Temperatura del processore da: " + src + "." + (precise ? "" : "\nPer il valore preciso apri LibreHardwareMonitor e lascialo acceso.")
                : "Windows non dà la temperatura del processore su questo PC.\nClicca per sapere come vederla (LibreHardwareMonitor, gratis).";
            if (themeTip.GetToolTip(lblStats) != tip) themeTip.SetToolTip(lblStats, tip);
            lblStats.Cursor = has && precise ? Cursors.Default : Cursors.Hand;
            if (has && t >= 90 && gcfg.TempAlert && (DateTime.Now - tempAlertAt).TotalMinutes >= 30)
            {
                tempAlertAt = DateTime.Now;
                foreach (var s in slots.Where(x => x.IsRunning)) s.Add("[Manager] Attenzione: il processore è a " + t.ToString("0") + " °C.");
                if (tray != null) tray.ShowBalloonTip(6000, "MineServer Manager", "Il processore è a " + t.ToString("0") +
                    " °C: è molto caldo. Controlla la ventola e che il PC non sia chiuso o coperto.", ToolTipIcon.Warning);
            }
        }

        void FlushLog()
        {
            foreach (var o in slots) if (o != cur) o.DropPending();   // le altre console si rileggono dalla cronologia
            if (!cur.HasPending) return;
            var sb = new StringBuilder();
            string line;
            int n = 0;
            while (n < 400 && cur.TryTake(out line))
            {
                sb.Append(Ansi.Replace(line, "")).Append("\r\n");
                n++;
            }
            if (txtLog.TextLength > 400000) txtLog.Text = txtLog.Text.Substring(txtLog.TextLength - 150000);
            txtLog.AppendText(sb.ToString());
        }

        // ================================================================== 3. IMPOSTAZIONI

        void BuildSettingsTab()
        {
            var p = NewTab("3. Impostazioni");
            Lbl(p, "RAM dedicata al server (GB):", 12, 12);
            numRam = new NumericUpDown();
            numRam.Minimum = 2;
            numRam.Maximum = 14;
            numRam.Value = Math.Max(2, Math.Min(14, cfg.RamGB));
            Put(p, numRam, 200, 12, 60, 0);
            Lbl(p, "Con 16 GB totali l'ideale è 8-10 GB. Vale dal prossimo avvio.", 270, 12);
            numRam.ValueChanged += (s, e) => { if (loadingServer) return; cfg.RamGB = (int)numRam.Value; cfg.Save(); RefreshServerList(); };

            // argomenti di avvio, come su exaroton
            Lbl(p, "Argomenti di avvio:", 12, 44);
            txtJvmArgs = Put(p, new TextBox(), 130, 42, 460, 0);
            txtJvmArgs.Font = new Font("Consolas", 10F);
            txtJvmArgs.Text = cfg.JvmArgs;
            chkAikar = Chk(p, "Flag consigliati (Aikar)", 600, 44, cfg.AikarFlags);
            lblJvmInfo = Lbl(p, "", 130, 68);
            var jt = new ToolTip();
            jt.SetToolTip(txtJvmArgs, "Argomenti di Java aggiunti all'avvio (es. -Xms6G -Xmx6G).\n" +
                                      "-Xms/-Xmx scritti qui valgono al posto della RAM sopra. Vuoto = tutto automatico.");
            jt.SetToolTip(chkAikar, "Impostazioni di memoria consigliate per i server Minecraft (G1GC).\n" +
                                    "Se negli argomenti scegli un altro garbage collector (es. -XX:+UseZGC) vengono tolte da sole.");
            txtJvmArgs.TextChanged += (s, e) =>
            {
                UpdateJvmInfo();
                if (loadingServer) return;
                cfg.JvmArgs = txtJvmArgs.Text.Trim();
                cfg.Save();
            };
            chkAikar.CheckedChanged += (s, e) =>
            {
                UpdateJvmInfo();
                if (loadingServer) return;
                cfg.AikarFlags = chkAikar.Checked;
                cfg.Save();
            };

            UpdateJvmInfo();

            lblPropsInfo = Lbl(p, "Impostazioni del mondo: clicca su un valore per cambiarlo, poi Salva e riavvia il server.", 12, 96);
            chkAllProps = Chk(p, "Mostra anche quelle tecniche", 600, 96, false);
            chkAllProps.CheckedChanged += (s, e) => ShowAllProps();

            grid = new DataGridView();
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.RowHeadersVisible = false;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.BackgroundColor = SystemColors.Window;
            grid.EditMode = DataGridViewEditMode.EditOnEnter;
            grid.Columns.Add("k", "Impostazione");
            grid.Columns.Add("v", "Valore");
            grid.Columns.Add("d", "A cosa serve");
            grid.Columns[0].ReadOnly = true;
            grid.Columns[2].ReadOnly = true;
            grid.Columns[0].FillWeight = 28;
            grid.Columns[1].FillWeight = 25;
            grid.Columns[2].FillWeight = 60;
            Put(p, grid, 12, 122, 800, 300);

            var bSave = Btn(p, "Salva", 12, 0, 100, (s, e) => SaveProps());
            var bReload = Btn(p, "Ricarica", 118, 0, 100, (s, e) => LoadProps());
            var bPreset = Btn(p, "Ottimizza automaticamente...", 224, 0, 200, (s, e) => OptimizeDialog());
            bPreset.Font = new Font(Font, FontStyle.Bold);
            var bUnopt = Btn(p, "Ripristina originali", 430, 0, 150, (s, e) => RestoreOptimize());
            var bOpen = Btn(p, "Apri cartella server", 586, 0, 160, (s, e) => OpenFolder(cfg.ServerDir));

            RegisterLayout(p, () =>
            {
                int w = p.ClientSize.Width, h = p.ClientSize.Height;
                if (w < 200 || h < 200) return;
                grid.Size = new Size(w - 24, h - 122 - 50);
                txtJvmArgs.Width = Math.Max(250, w - 130 - 200);
                chkAikar.Left = txtJvmArgs.Right + 12;
                chkAllProps.Left = Math.Max(500, w - 12 - chkAllProps.Width);
                int y = h - 40;
                bSave.Top = y; bReload.Top = y; bPreset.Top = y; bUnopt.Top = y; bOpen.Top = y;
            });
        }

        /// <summary>Spiega cosa succede con gli argomenti scritti (o l'errore, in rosso).</summary>
        void UpdateJvmInfo()
        {
            if (lblJvmInfo == null) return;
            string t = txtJvmArgs.Text.Trim();
            string bad = ServerProcess.CheckArgs(t);
            if (bad != null)
            {
                lblJvmInfo.Text = "Attenzione: " + bad;
                lblJvmInfo.ForeColor = Color.Firebrick;
                return;
            }
            var custom = ServerProcess.SplitArgs(t);
            bool mem = custom.Any(a => a.StartsWith("-Xms") || a.StartsWith("-Xmx"));
            bool gc = custom.Any(a => System.Text.RegularExpressions.Regex.IsMatch(a, @"^-XX:\+Use\w*GC$") && a != "-XX:+UseG1GC");
            string msg = t.Length == 0 ? "Vuoto = automatico: RAM qui sopra" + (chkAikar.Checked ? " + flag consigliati." : ".")
                                       : (mem ? "Memoria: la tua (-Xms/-Xmx)" : "Memoria: RAM qui sopra") +
                                         (chkAikar.Checked ? (gc ? "  ·  flag di Aikar tolti (hai scelto un altro garbage collector)" : "  ·  + flag consigliati") : "") +
                                         "  ·  + i tuoi argomenti.";
            lblJvmInfo.Text = msg + "  Vale dal prossimo avvio.";
            lblJvmInfo.ForeColor = SystemColors.GrayText;
        }

        void LoadProps()
        {
            grid.Rows.Clear();
            if (!cfg.Installed) return;
            var props = Props.Read(cfg.ServerDir);
            var dict = new Dictionary<string, string>();
            foreach (var kv in props) dict[kv.Key] = kv.Value;
            // un server mai avviato ha un server.properties corto: mostro lo stesso le righe importanti col valore predefinito
            if (!dict.ContainsKey("server-port")) dict["server-port"] = ServerTools.JavaPort(cfg).ToString();
            foreach (var kv in PropDefaults) if (!dict.ContainsKey(kv.Key)) dict[kv.Key] = kv.Value;
            foreach (var key in PropHelp.Keys)
            {
                if (!dict.ContainsKey(key)) continue;
                int i = grid.Rows.Add(key, dict[key], PropHelp[key]);
                if (key == "motd")
                {
                    // il testo con i colori è scritto in un formato difficile da leggere: si cambia nella scheda Personalizza
                    grid.Rows[i].Cells[1].ReadOnly = true;
                    grid.Rows[i].Cells[1].Style.ForeColor = SystemColors.GrayText;
                }
            }
            // le altre (tecniche) restano nella tabella, nascoste: così Salva le conserva tutte
            foreach (var kv in props.OrderBy(x => x.Key))
                if (!PropHelp.ContainsKey(kv.Key))
                {
                    int i = grid.Rows.Add(kv.Key, kv.Value, "");
                    grid.Rows[i].Tag = "tecnica";
                }
            ShowAllProps();
        }

        void ShowAllProps()
        {
            grid.CurrentCell = null;
            foreach (DataGridViewRow r in grid.Rows)
                if ("tecnica".Equals(r.Tag)) r.Visible = chkAllProps.Checked;
        }

        void SetGridValue(string key, string value)
        {
            foreach (DataGridViewRow r in grid.Rows)
                if ((string)r.Cells[0].Value == key) { r.Cells[1].Value = value; return; }
            string help;
            PropHelp.TryGetValue(key, out help);
            grid.Rows.Add(key, value, help ?? "");
        }

        void ApplyPreset()
        {
            if (!cfg.Installed) { Msg("Prima installa il server."); return; }
            SetGridValue("view-distance", "7");
            SetGridValue("simulation-distance", "5");
            SetGridValue("sync-chunk-writes", "false");
            SetGridValue("network-compression-threshold", "256");
            SetGridValue("entity-broadcast-range-percentage", "75");
            SetGridValue("allow-flight", "true");
            SetGridValue("max-tick-time", "-1");
            Msg("Preset applicato nella tabella. Premi Salva e poi riavvia il server.");
        }

        void SaveProps()
        {
            if (!cfg.Installed) return;
            grid.EndEdit();
            var list = new List<KeyValuePair<string, string>>();
            foreach (DataGridViewRow r in grid.Rows)
            {
                string k = r.Cells[0].Value as string;
                if (string.IsNullOrEmpty(k)) continue;
                string v = r.Cells[1].Value == null ? "" : r.Cells[1].Value.ToString();
                list.Add(new KeyValuePair<string, string>(k, v));
            }
            int oldPort = ServerTools.JavaPort(cfg);
            try
            {
                Props.Write(cfg.ServerDir, list);
                Msg(server.IsRunning ? "Salvato! Riavvia il server per applicare le modifiche." : "Salvato!");
            }
            catch (Exception ex) { Msg("Errore nel salvataggio: " + ex.Message); return; }
            int newPort = ServerTools.JavaPort(cfg);
            if (newPort != oldPort && SystemTweaks.FirewallOn() == true && !SystemTweaks.PortAllowed(newPort, true) &&
                Ask("Hai cambiato la porta in " + newPort + ": nel firewall di Windows è chiusa.\nLa apro adesso? (Chiede il permesso di amministratore.)"))
                OpenFirewallPorts(new[] { cur }, false, false);
        }

        // ================================================================== 4. MOD / PLUGIN

        void BuildModsTab()
        {
            var p = NewTab("4. Mod / Plugin");
            lblAddon = Lbl(p, "", 12, 10);
            lblAddon.Font = new Font(Font, FontStyle.Bold);

            modControls.Add(Lbl(p, "Cerca su Modrinth:", 12, 44));
            txtSearch = Put(p, new TextBox(), 130, 44, 300, 0);
            txtSearch.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { DoSearch(); e.SuppressKeyPress = true; }
            };
            modControls.Add(txtSearch);
            modControls.Add(Btn(p, "Cerca", 440, 42, 80, (s, e) => DoSearch()));
            modControls.Add(Btn(p, "Installa pacchetto ottimizzazione", 530, 42, 230, (s, e) => InstallRecommended()));

            lvResults = new ListView();
            lvResults.View = View.Details;
            lvResults.FullRowSelect = true;
            lvResults.MultiSelect = false;
            lvResults.HideSelection = false;
            lvResults.Columns.Add("Nome", 220);
            lvResults.Columns.Add("Download", 90);
            lvResults.Columns.Add("Descrizione", 480);
            lvResults.DoubleClick += (s, e) => InstallSelectedMod();
            Put(p, lvResults, 12, 76, 800, 210);
            modControls.Add(lvResults);

            var bInst = Btn(p, "Installa selezionata", 12, 292, 160, (s, e) => InstallSelectedMod());
            modControls.Add(bInst);
            btnClientMods = Btn(p, "Controlla mod solo client", 182, 292, 190, (s, e) => CheckClientMods());
            btnDisabledMods = Btn(p, "Mod disattivate...", 378, 292, 140, (s, e) => ShowDisabledMods());
            var lInst = Lbl(p, "Installate (dentro la cartella del server):", 12, 330);
            lbInstalled = new ListBox();
            lbInstalled.IntegralHeight = false;
            Put(p, lbInstalled, 12, 354, 800, 150);
            modControls.Add(lbInstalled);

            var bRem = Btn(p, "Rimuovi selezionata", 12, 0, 160, (s, e) => RemoveMod());
            var bOpen = Btn(p, "Apri cartella", 178, 0, 120, (s, e) => OpenFolder(AddonDir()));
            var bRef = Btn(p, "Aggiorna elenco", 304, 0, 130, (s, e) => RefreshMods());
            var lHint = Lbl(p, "Puoi anche copiare a mano i file .jar nella cartella (es. mod da CurseForge).", 445, 0);
            modControls.Add(bRem); modControls.Add(bOpen); modControls.Add(bRef);

            RegisterLayout(p, () =>
            {
                int w = p.ClientSize.Width, h = p.ClientSize.Height;
                if (w < 200 || h < 200) return;
                lvResults.Width = w - 24;
                lvResults.Columns[2].Width = Math.Max(200, w - 24 - 320 - 25);
                lbInstalled.Size = new Size(w - 24, Math.Max(60, h - 354 - 50));
                int y = h - 40;
                bRem.Top = y; bOpen.Top = y; bRef.Top = y; lHint.Top = y + 6;
            });
        }

        bool ModsUsable()
        {
            return cfg.Installed && cfg.ServerType != "Vanilla";
        }

        void RefreshMods()
        {
            bool ok = ModsUsable();
            if (!cfg.Installed) lblAddon.Text = "Installa prima un server (scheda 1).";
            else if (cfg.ServerType == "Vanilla")
                lblAddon.Text = "Vanilla non supporta mod né plugin. Per usarli installa Paper (plugin), Fabric o Forge (mod).";
            else
                lblAddon.Text = (cfg.ServerType == "Paper" ? "Plugin" : "Mod") + " per " + cfg.ServerType + " " + cfg.McVersion +
                                "  —  cartella: " + AddonDir();
            foreach (var c in modControls) c.Enabled = ok;
            bool modLoader = ok && cfg.ServerType != "Paper";   // i plugin di Paper non hanno mod "solo client"
            btnClientMods.Enabled = modLoader;
            btnDisabledMods.Enabled = modLoader;
            lbInstalled.Items.Clear();
            if (!ok) return;
            string dir = AddonDir();
            if (Directory.Exists(dir))
                foreach (var f in Directory.GetFiles(dir, "*.jar").OrderBy(x => x))
                    lbInstalled.Items.Add(Path.GetFileName(f));
        }

        void DoSearch()
        {
            if (!ModsUsable()) return;
            string q = txtSearch.Text.Trim();
            string t = cfg.ServerType, v = cfg.McVersion;
            lvResults.Items.Clear();
            lvResults.Items.Add(new ListViewItem("Ricerca in corso..."));
            Task.Run(() =>
            {
                List<ModHit> hits = null;
                string err = null;
                try { hits = Installer.Search(q, t, v); }
                catch (Exception ex) { err = ex.Message; }
                UI(() =>
                {
                    lvResults.Items.Clear();
                    lastHits = hits ?? new List<ModHit>();
                    if (err != null) { lvResults.Items.Add(new ListViewItem("Errore: " + err)); return; }
                    if (lastHits.Count == 0) { lvResults.Items.Add(new ListViewItem("Nessun risultato compatibile con " + t + " " + v)); return; }
                    foreach (var h in lastHits)
                    {
                        var it = new ListViewItem(h.Title);
                        it.SubItems.Add(h.Downloads.ToString("N0"));
                        it.SubItems.Add(h.Description);
                        it.Tag = h;
                        lvResults.Items.Add(it);
                    }
                });
            });
        }

        void InstallMods(string[] ids, string what)
        {
            InstallMods(ids, what, false);
        }

        void InstallMods(string[] ids, string what, bool tick)
        {
            if (!ModsUsable()) return;
            if (server.IsRunning) Log("[Mod] Nota: le nuove mod/plugin funzioneranno dopo il riavvio del server.");
            string t = cfg.ServerType, v = cfg.McVersion, dir = cfg.ServerDir;
            lblAddon.Text = "Installo " + what + "...";
            Task.Run(() =>
            {
                var inst = new Installer();
                var lines = new List<string>();
                inst.Log = s => { lock (lines) lines.Add(s); Log("[Mod] " + s); };
                var visited = new HashSet<string>();
                if (tick) inst.InstallTickOptimizer(t, v, dir, visited);
                foreach (var id in ids)
                {
                    try { inst.InstallFromModrinth(id, t, v, dir, visited); }
                    catch (Exception ex) { inst.Log(id + ": errore " + ex.Message); }
                }
                UI(() =>
                {
                    RefreshMods();
                    string summary;
                    lock (lines) summary = string.Join("\n", lines.Take(25));
                    Msg("Fatto.\n\n" + summary + (server.IsRunning ? "\n\nRiavvia il server per attivarle." : ""));
                });
            });
        }

        void InstallSelectedMod()
        {
            if (lvResults.SelectedItems.Count == 0) { Msg("Seleziona una mod dall'elenco dei risultati."); return; }
            var h = lvResults.SelectedItems[0].Tag as ModHit;
            if (h == null) return;
            InstallMods(new[] { h.Id }, h.Title);
        }

        /// <summary>Dopo l'import di un modpack: se manca, propone Lithium (Fabric/NeoForge) o Canary (Forge).</summary>
        void OfferTickOptimizer(AppConfig c)
        {
            if (Installer.TickCandidates(c.ServerType).Length == 0) return;
            string have = null;
            try { have = Installer.TickOptimizerIn(c.ServerDir); } catch { }
            if (have != null) { AppendInstallLog("Il modpack ha già " + have + " (velocizza il server): bene così."); return; }
            if (!Ask("Il modpack non ha " + Installer.TickName(c.ServerType) + ", una mod che rende il server più veloce senza cambiare il gioco.\n" +
                     "Va messa solo sul server: i tuoi amici non devono installarla.\n\n" +
                     "La aggiungo? (Se il server poi crasha all'avvio, toglila dalla scheda 4. Mod/Plugin.)")) return;
            string t = c.ServerType, v = c.McVersion, dir = c.ServerDir;
            SetBusy(true, "Aggiungo " + Installer.TickName(t) + "...");
            Task.Run(() =>
            {
                var inst = new Installer();
                inst.Log = s => UI(() => AppendInstallLog(s));
                string got = null;
                try { got = inst.InstallTickOptimizer(t, v, dir, null); }
                catch (Exception ex) { inst.Log("Errore: " + ex.Message); }
                UI(() =>
                {
                    SetBusy(false, got != null ? "Fatto!" : "Non disponibile");
                    RefreshMods();
                    if (got == null) Msg("Lithium e Canary non esistono per " + t + " " + v + ". Il server funziona lo stesso.");
                });
            });
        }

        void InstallRecommended()
        {
            var rec = Installer.Recommended(cfg.ServerType);
            if (rec.Length == 0) return;
            InstallMods(rec, "pacchetto ottimizzazione", Installer.TickCandidates(cfg.ServerType).Length > 0);
        }

        void RemoveMod()
        {
            var name = lbInstalled.SelectedItem as string;
            if (name == null) return;
            if (server.IsRunning) { Msg("Ferma il server prima di rimuovere una mod o un plugin."); return; }
            if (!Ask("Rimuovo " + name + "?")) return;
            try { File.Delete(Path.Combine(AddonDir(), name)); }
            catch (Exception ex) { Msg("Impossibile rimuovere: " + ex.Message); }
            RefreshMods();
        }

        // ================================================================== 5. BACKUP

        static DateTime TimeOf(string hhmm)
        {
            TimeSpan ts;
            if (!TimeSpan.TryParse(hhmm, out ts)) ts = new TimeSpan(4, 0, 0);
            return DateTime.Today + ts;
        }

        static DateTimePicker TimePicker(DateTime value)
        {
            var d = new DateTimePicker();
            d.Format = DateTimePickerFormat.Custom;
            d.CustomFormat = "HH:mm";
            d.ShowUpDown = true;
            d.Value = value;
            return d;
        }

        static string FmtSize(long bytes)
        {
            if (bytes >= 1073741824) return (bytes / 1073741824.0).ToString("0.0") + " GB";
            if (bytes >= 1048576) return (bytes / 1048576.0).ToString("0.0") + " MB";
            return Math.Max(1, bytes / 1024) + " KB";
        }

        void RefreshBackups()
        {
            lbBackups.Items.Clear();
            foreach (var f in Backup.List(cfg))
            {
                lbBackups.Items.Add(Path.GetFileName(f) + "   (" + FmtSize(new FileInfo(f).Length) + ")");
            }
        }

        void RunBackup(bool auto)
        {
            RunBackup(cur, auto);
        }

        void RunBackup(ServerSlot sl, bool auto)
        {
            if (sl.BackupRunning) { if (!auto) Msg("C'è già un backup in corso."); return; }
            if (!sl.Cfg.Installed) { if (!auto) Msg("Prima installa il server."); return; }
            sl.BackupRunning = true;
            sl.Add("[Backup] Avvio backup...");
            Task.Run(() =>
            {
                try
                {
                    string path = Backup.Run(sl.Cfg, sl.Proc, s => sl.Add("[Backup] " + s));
                    sl.Add("[Backup] Completato: " + Path.GetFileName(path) + " (" + FmtSize(new FileInfo(path).Length) + ")");
                    if (!auto) UI(() => Msg("Backup completato: " + Path.GetFileName(path)));
                }
                catch (Exception ex)
                {
                    sl.Add("[Backup] Errore: " + ex.Message);
                    if (!auto) UI(() => Msg("Backup non riuscito: " + ex.Message));
                }
                finally
                {
                    sl.BackupRunning = false;
                    UI(RefreshBackups);
                }
            });
        }

        void RestoreBackup()
        {
            var item = lbBackups.SelectedItem as string;
            if (item == null) { Msg("Seleziona un backup dall'elenco."); return; }
            if (server.IsRunning) { Msg("Ferma il server prima di ripristinare un backup."); return; }
            string name = item.Split(new[] { "   (" }, StringSplitOptions.None)[0];
            string path = Path.Combine(cfg.BackupDir, name);
            if (!Ask("Ripristino " + name + "?\n\nIl mondo attuale NON viene cancellato: viene rinominato in '..._prima_del_ripristino_...'.")) return;
            try
            {
                Backup.Restore(cfg, path);
                Msg("Ripristino completato. Ora puoi avviare il server.");
            }
            catch (Exception ex) { Msg("Ripristino non riuscito: " + ex.Message); }
        }

        // ================================================================== 6. SISTEMA

        int ServerPort()
        {
            return ServerTools.JavaPort(cfg);
        }

        /// <summary>Porte di tutti i server: ognuno ha la sua, servono per collegarsi senza playit.</summary>
        void RefreshIps()
        {
            if (lblIps == null) return;
            var sb = new StringBuilder();
            bool? fwOn = SystemTweaks.FirewallOn();
            foreach (var sl in slots)
            {
                var c = sl.Cfg;
                string line = (sl == cur ? "►  " : "     ") + c.DisplayName + ":   ";
                if (!c.Installed) line += "non ancora installato";
                else
                {
                    line += "porta " + ServerTools.JavaPort(c) + FwMark(ServerTools.JavaPort(c), true, fwOn);
                    if (c.Geyser) line += "   ·   Bedrock (telefono/console) porta " + ServerTools.BedrockPort(c) + FwMark(ServerTools.BedrockPort(c), false, fwOn);
                }
                sb.AppendLine(line);
            }
            if (fwOn == false) sb.AppendLine("(Il firewall di Windows è spento: le porte passano già, basta aprirle sul router.)");
            lblIps.Text = sb.ToString().TrimEnd();
            // il riquadro si allunga con il numero di server, la whitelist scende sotto
            lblLanHint.Top = lblIps.Bottom + 10;
            btnShowIp.Top = lblLanHint.Bottom + 8;
            btnFirewall.Top = btnShowIp.Top;
            btnFirewallAll.Top = btnShowIp.Top;
            gLan.Height = btnShowIp.Bottom + 12;
            gWhitelist.Top = gLan.Bottom + 8;
        }

        static string FwMark(int port, bool tcp, bool? fwOn)
        {
            if (fwOn != true) return "";
            return SystemTweaks.PortAllowed(port, tcp) ? "  (aperta nel firewall)" : "  (chiusa nel firewall)";
        }

        /// <summary>Apre nel firewall le porte dei server indicati (solo quelle). all = tutti i server (toglie anche le regole vecchie).</summary>
        void OpenFirewallPorts(IList<ServerSlot> which, bool ask, bool all)
        {
            var inst = which.Where(x => x.Cfg.Installed).ToList();
            if (inst.Count == 0) { Msg(all ? "Non c'è ancora nessun server installato." : "Prima installa questo server."); return; }
            var jports = inst.Select(x => ServerTools.JavaPort(x.Cfg)).Distinct().ToList();
            var bports = inst.Where(x => x.Cfg.Geyser).Select(x => ServerTools.BedrockPort(x.Cfg)).Distinct().ToList();
            string who = all ? "di tutti i server (" + inst.Count + ")" : "di \"" + inst[0].Cfg.DisplayName + "\"";
            if (ask && !Ask("Apro nel firewall di Windows le porte " + who + ":\n\n" +
                            "• Java (TCP): " + string.Join(", ", jports) +
                            (bports.Count > 0 ? "\n• Bedrock/Geyser (UDP): " + string.Join(", ", bports) : "") +
                            "\n\nWindows chiederà il permesso di amministratore. Le altre porte restano chiuse.\n" +
                            "Ricorda: da internet serve anche aprirle sul router, e tieni attiva la whitelist.")) return;
            Task.Run(() =>
            {
                string err = SystemTweaks.OpenFirewall(jports, bports, all);
                UI(() =>
                {
                    RefreshIps();
                    Msg(err == null ? "Porte aperte nel firewall: " + string.Join(", ", jports.Concat(bports)) + "." : "Non aperte: " + err);
                });
            });
        }

        void ApplyTweaks()
        {
            if (!chkPower.Checked && !chkFirewall.Checked) return;
            bool power = chkPower.Checked, fw = chkFirewall.Checked;
            var jports = slots.Where(x => x.Cfg.Installed).Select(x => ServerTools.JavaPort(x.Cfg)).ToList();
            var bports = slots.Where(x => x.Cfg.Installed && x.Cfg.Geyser).Select(x => ServerTools.BedrockPort(x.Cfg)).ToList();
            if (jports.Count == 0) jports.Add(25565);
            Task.Run(() =>
            {
                string err = SystemTweaks.ApplyElevated(power, fw, jports, bports);
                if (power) { powerNow = null; ApplyPowerPlan(); }
                UI(() => Msg(err == null ? "Ottimizzazioni applicate." : "Non applicate: " + err));
            });
        }

        void ApplyAutostart()
        {
            bool on = chkAutostartWin.Checked, admin = chkAutostartAdmin.Checked;
            Task.Run(() =>
            {
                string err = SystemTweaks.SetAutostart(on, admin);
                if (err != null) UI(() => Msg("Avvio automatico non impostato: " + err));
            });
        }

        void AutoLoginHelp()
        {
            Msg("Si aprirà la finestra 'Account utente'.\n\n" +
                "1. Togli la spunta da 'Per usare questo computer è necessario che l'utente immetta il nome e la password'.\n" +
                "2. Premi OK e inserisci la password del tuo account.\n\n" +
                "Se quella spunta non c'è: Impostazioni > Account > Opzioni di accesso > disattiva " +
                "'Per una maggiore sicurezza, consenti solo l'accesso a Windows Hello...', poi riprova.");
            try { Process.Start("netplwiz"); }
            catch (Exception ex) { Msg("Impossibile aprire netplwiz: " + ex.Message); }
        }

        // ================================================================== ANTEPRIMA (screenshot automatici)

        static void Pump(int ms)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(30);
            }
        }

        void Capture(string path)
        {
            using (var bmp = new Bitmap(Width, Height))
            {
                DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
        }

        /// <summary>Usato da GitHub Actions: apre ogni scheda con il server acceso e salva uno screenshot.</summary>
        public void ScreenshotTour(string outDir)
        {
            Directory.CreateDirectory(outDir);
            CpuTemp.DemoValue = 61;   // il PC virtuale di GitHub non ha sensori: valore d'esempio
            // un secondo server (solo negli screenshot su GitHub) per far vedere elenco e porte con più server
            if (slots.Count == 1)
            {
                var c2 = gcfg.AddServer("Creativa con le mod");
                c2.RamGB = 4;
                c2.Save();
                AddSlot(c2);
                RebuildCombo();
                RefreshServerList();
            }
            Pump(4000);
            if (cfg.Installed)
            {
                StartServer();
                var sw = Stopwatch.StartNew();
                while (sw.Elapsed.TotalSeconds < 180 && !txtLog.Text.Contains("Done ("))
                    Pump(500);
                Pump(3000);
                QuickCmd("list");
                RunBackup(true);
                Pump(6000);
            }
            string[] names = { "0-server", "1-installa", "2-console", "3-impostazioni", "4-mod-plugin", "5-backup-riavvii-pausa", "6-giocatori", "7-personalizza", "8-pc" };
            for (int i = 0; i < tabs.TabCount && i < names.Length; i++)
            {
                tabs.SelectedIndex = i;
                if (i == 7)
                {
                    // anteprima con le lettere magiche rosse (come su exaroton): alcuni fotogrammi per l'animazione
                    string old2 = txtMotd2.Text, oldTag = txtPauseTag.Text;
                    txtMotd2.Text = "&c&kxxxxxx&r verrà eliminato! &c&kxxxxxx";
                    Pump(800);
                    for (int f = 1; f <= 6; f++)
                    {
                        Pump(150);
                        Capture(Path.Combine(outDir, "7-personalizza-magico-" + f + ".png"));
                    }
                    chkPreviewPaused.Checked = true;
                    Pump(800);
                    Capture(Path.Combine(outDir, "7-personalizza-pausa.png"));
                    chkPreviewPaused.Checked = false;
                    txtMotd2.Text = old2;
                    txtPauseTag.Text = oldTag;
                }
                if (i == 4 && ModsUsable())
                {
                    txtSearch.Text = "chunky";
                    DoSearch();
                }
                Pump(3000);
                Capture(Path.Combine(outDir, names[i] + ".png"));
            }
            // due schede anche in modalità notte
            SetTheme("dark");
            foreach (int i in new[] { 0, 2, 7 })
            {
                tabs.SelectedIndex = i;
                Pump(2000);
                Capture(Path.Combine(outDir, names[i] + "-notte.png"));
            }
            SetTheme("auto");
            foreach (var sl in slots) if (sl.Proc.IsRunning) sl.Proc.Stop();
            Pump(1000);
            reallyExit = true;
            Close();
        }

        // ================================================================== AGGIORNAMENTI

        void OnUpdateClick()
        {
            if (pendingUpdate != null) AskAndUpdate(pendingUpdate);
            else CheckUpdates(false);
        }

        void CheckUpdates(bool silent)
        {
            if (updateBusy) return;
            updateBusy = true;
            lblUpdate.Text = "Controllo in corso...";
            Task.Run(() =>
            {
                UpdateInfo u = null;
                string err = null;
                try { u = Updater.CheckLatest(); }
                catch (System.Net.WebException ex)
                {
                    var r = ex.Response as System.Net.HttpWebResponse;
                    err = r != null && r.StatusCode == System.Net.HttpStatusCode.NotFound
                        ? "Non è ancora stata pubblicata nessuna versione."
                        : "Impossibile controllare: " + ex.Message;
                }
                catch (Exception ex) { err = "Impossibile controllare: " + ex.Message; }

                UI(() =>
                {
                    updateBusy = false;
                    if (err != null)
                    {
                        lblUpdate.Text = err;
                        if (!silent) Msg(err);
                        return;
                    }
                    if (!Updater.IsNewer(u.Version))
                    {
                        lblUpdate.Text = "Hai già l'ultima versione (" + AppInfo.Version + ").";
                        if (!silent) Msg("Hai già l'ultima versione.");
                        return;
                    }
                    pendingUpdate = u;
                    btnUpdate.Text = "Aggiorna alla " + u.Version;
                    btnUpdate.Font = new Font(Font, FontStyle.Bold);
                    lblUpdate.Text = "È disponibile la versione " + u.Version + ".";
                    if (silent)
                        tray.ShowBalloonTip(5000, "MineServer Manager", "È disponibile la versione " + u.Version +
                                                  ". Aggiorna dalla scheda 8. PC e programma.", ToolTipIcon.Info);
                    else AskAndUpdate(u);
                });
            });
        }

        void AskAndUpdate(UpdateInfo u)
        {
            if (updateBusy) return;
            if (u.ExeUrl == null && u.SetupUrl == null) { Msg("Questa versione non contiene ancora i file da scaricare. Riprova tra qualche minuto."); return; }
            string notes = (u.Notes ?? "").Trim();
            if (notes.Length > 900) notes = notes.Substring(0, 900) + "...";
            string q = "È disponibile la versione " + u.Version + " (tu hai la " + AppInfo.Version + ").\n\n" +
                       (notes.Length > 0 ? "Novità:\n" + notes + "\n\n" : "") + "Aggiorno adesso?";
            if (slots.Any(x => x.IsActive)) q += "\n\nI server accesi verranno fermati (salvando il mondo) e riaccesi da soli dopo l'aggiornamento.";
            if (Ask(q)) DoUpdate(u);
        }

        void DoUpdate(UpdateInfo u)
        {
            updateBusy = true;
            btnUpdate.Enabled = false;
            var active = slots.Where(x => x.IsActive).ToList();
            bool wasRunning = active.Count > 0;
            string resumeIds = string.Join(",", active.Select(x => x.Cfg.Id.ToString()));
            Action<int> prog = pc => UI(() => lblUpdate.Text = pc < 0 ? "Scarico..." : "Scarico... " + pc + "%");
            Task.Run(() =>
            {
                string err = null, setupPath = null;
                bool viaSetup = false;
                try
                {
                    string newExe = u.ExeUrl != null ? Updater.DownloadExe(u, prog) : null;
                    if (wasRunning)
                    {
                        foreach (var a in active)
                        {
                            a.Add("[Aggiornamento] Fermo il server prima di aggiornare...");
                            a.Sleeping = false;
                            a.Wake.Stop();
                            a.Proc.Stop();
                        }
                    }
                    if (newExe != null)
                    {
                        try { Updater.Swap(newExe); }
                        catch (UnauthorizedAccessException) { viaSetup = true; }
                        catch (IOException) { viaSetup = true; }
                    }
                    else viaSetup = true;

                    if (viaSetup)
                    {
                        if (u.SetupUrl == null) throw new Exception("La cartella del programma è protetta e la release non contiene l'installer.");
                        setupPath = Updater.DownloadSetup(u, prog);
                    }
                    Updater.SetStartServerFlag(resumeIds);
                }
                catch (Exception ex) { err = ex.Message; }

                UI(() =>
                {
                    if (err == null)
                    {
                        try
                        {
                            if (viaSetup) Updater.RunSetup(setupPath);
                            else Updater.StartNew();
                        }
                        catch (Exception ex) { err = ex.Message; }
                    }
                    if (err != null)
                    {
                        updateBusy = false;
                        btnUpdate.Enabled = true;
                        Updater.SetStartServerFlag(null);
                        lblUpdate.Text = "Aggiornamento non riuscito.";
                        Msg("Aggiornamento non riuscito:\n" + err);
                        foreach (var a in active) if (!a.Proc.IsRunning) StartSlot(a, true);
                        return;
                    }
                    lblUpdate.Text = "Riavvio con la nuova versione...";
                    reallyExit = true;
                    Close();
                });
            });
        }

        // ================================================================== 8. AMICI (playit.gg + whitelist)

        readonly PlayitAgent playit = new PlayitAgent();
        volatile bool playitBusy, playitCancel;
        TextBox txtAddress, txtFriend;
        Label lblPlayit, lblBedrockAddr, lblWl;
        Button btnPlayit, btnPlayitStop;

        /// <summary>Aggiunge i nomi della whitelist del server scelto alle whitelist di tutti gli altri server.</summary>
        void CopyWhitelistToAll()
        {
            if (!cfg.Installed) { Msg("Prima installa il server (scheda 1)."); return; }
            string src = Path.Combine(cfg.ServerDir, "whitelist.json");
            string srcJson = File.Exists(src) ? File.ReadAllText(src) : "";
            int count = (J.A(string.IsNullOrWhiteSpace(srcJson) ? null : Net.ParseJson(srcJson)) ?? new object[0]).Length;
            var others = slots.Where(x => x != cur && x.Cfg.Installed).ToList();
            if (count == 0) { Msg("La whitelist di \"" + cfg.DisplayName + "\" è vuota: aggiungi prima qualcuno."); return; }
            if (others.Count == 0) { Msg("Non ci sono altri server installati."); return; }
            if (!Ask("Copio i " + count + " nomi della whitelist di \"" + cfg.DisplayName + "\" su " + others.Count + " altri server?\n\n" +
                     "Chi è già nelle loro whitelist resta. Se in un server la whitelist è disattivata, i nomi vengono salvati ma entra comunque chiunque.")) return;
            var report = new StringBuilder();
            foreach (var o in others)
            {
                try
                {
                    string dst = Path.Combine(o.Cfg.ServerDir, "whitelist.json");
                    int added;
                    string merged = ServerTools.MergeWhitelist(srcJson, File.Exists(dst) ? File.ReadAllText(dst) : "", out added);
                    File.WriteAllText(dst, merged, new UTF8Encoding(false));
                    if (o.Proc.IsRunning) o.Proc.SendCommand("whitelist reload");
                    bool on = "true".Equals(Props.Get(o.Cfg.ServerDir, "white-list"), StringComparison.OrdinalIgnoreCase);
                    report.AppendLine("• " + o.Cfg.DisplayName + ": " + added + " aggiunti" + (on ? "" : "  (whitelist disattivata su questo server)"));
                    o.Add("[Whitelist] Copiati " + added + " nomi da \"" + cfg.DisplayName + "\".");
                }
                catch (Exception ex) { report.AppendLine("• " + o.Cfg.DisplayName + ": errore " + ex.Message); }
            }
            Msg("Fatto!\n\n" + report);
        }

        bool QuickCmdOk(string c)
        {
            if (!server.IsRunning) { Msg("Accendi prima il server (scheda 2. Console)."); return false; }
            QuickCmd(c);
            return true;
        }

        void Whitelist(string action)
        {
            string name = txtFriend.Text.Trim();
            if (!Regex.IsMatch(name, "^[A-Za-z0-9_]{3,16}$")) { Msg("Scrivi il nome Minecraft esatto (3-16 caratteri: lettere, numeri, _)."); return; }
            if (QuickCmdOk("whitelist " + action + " " + name))
            {
                lblWl.Text = action == "add" ? name + " aggiunto: ora può entrare." : name + " tolto dalla whitelist.";
                txtFriend.Clear();
            }
        }

        void RefreshFriends()
        {
            if (lblPlayit == null) return;
            string addr = PlayitAgent.SavedAddressFor(ServerPort());
            txtAddress.Text = addr ?? "";
            if (playitBusy) return;
            if (playit.IsRunning && addr != null) { lblPlayit.Text = "● Attivo: gli amici possono collegarsi."; lblPlayit.ForeColor = Color.ForestGreen; }
            else if (PlayitAgent.IsSetUp) { lblPlayit.Text = "● Spento: premi 'Attiva accesso da internet'."; lblPlayit.ForeColor = Color.Firebrick; }
            else { lblPlayit.Text = "Non ancora configurato."; lblPlayit.ForeColor = SystemColors.ControlText; }
            btnPlayit.Text = PlayitAgent.IsSetUp ? "Attiva accesso da internet" : "Configura e attiva (1 clic nel browser)";
            btnPlayitStop.Enabled = playit.IsRunning;
            string wl = cfg.Installed ? Props.Get(cfg.ServerDir, "white-list") : null;
            // la whitelist è di ogni singolo server: lo dico nel titolo del riquadro
            if (gWhitelist != null) gWhitelist.Text = "Chi può entrare in \"" + cfg.DisplayName + "\"  (whitelist di questo server)";
            if (lblWl.Text == "" || lblWl.Text.StartsWith("Whitelist:"))
                lblWl.Text = wl == "true" ? "Whitelist: ATTIVA (entrano solo i nomi aggiunti)" :
                             wl == "false" ? "Whitelist: disattivata (entra chiunque abbia l'indirizzo)" : "Whitelist: -";
        }

        void PlayitSetup()
        {
            if (playitBusy)
            {
                if (Ask("Sto aspettando l'approvazione nel browser. Vuoi annullare?")) playitCancel = true;
                return;
            }
            if (!cfg.Installed) { Msg("Prima installa il server (scheda 1)."); return; }
            playitBusy = true;
            playitCancel = false;
            btnPlayit.Text = "In corso... (clic per annullare)";
            lblPlayit.ForeColor = Color.DarkOrange;
            int port = ServerPort();
            bool bedrock = cfg.Geyser;
            int bport = ServerTools.BedrockPort(cfg);
            Action<string> status = s => UI(() => { if (lblPlayit != null) lblPlayit.Text = s; });
            var oldLog = playit.Log;
            playit.Log = s => { oldLog(s); status(s); };

            Task.Run(() =>
            {
                string err = null, addr = null, bed = null;
                try
                {
                    playit.EnsureBinary(pc => status(pc < 0 ? "Scarico playit..." : "Scarico playit... " + pc + "%"));
                    if (Secret_Missing()) playit.Claim(() => playitCancel);
                    status("Preparo il tunnel Minecraft...");
                    addr = playit.EnsureTunnels(port, bedrock, bport, gcfg.PlayitRegion, out bed);
                    playit.Start();
                }
                catch (Exception ex) { err = ex.Message; }
                playit.Log = oldLog;

                UI(() =>
                {
                    playitBusy = false;
                    if (err != null)
                    {
                        lblPlayit.Text = "Non riuscito: " + err;
                        lblPlayit.ForeColor = Color.Firebrick;
                        btnPlayit.Text = PlayitAgent.IsSetUp ? "Attiva accesso da internet" : "Configura e attiva (1 clic nel browser)";
                        if (!playitCancel) Msg("playit.gg non è stato attivato:\n\n" + err);
                        return;
                    }
                    gcfg.PlayitEnabled = true;
                    gcfg.Save();
                    lblBedrockAddr.Text = bed != null ? "Amici da telefono/console (Bedrock):  " + bed : "";
                    RefreshFriends();
                    Msg("Fatto! Manda questo indirizzo ai tuoi amici:\n\n" + addr +
                        "\n\nIn Minecraft: Multigiocatore > Aggiungi server > incollano l'indirizzo.\n" +
                        "Da ora playit si accende da solo insieme al programma." +
                        (playit.RegionRejected ? "\n\nNota: playit non ha accettato la regione scelta (serve playit Premium): il tunnel usa la rete globale gratuita." : ""));
                });
            });
        }

        /// <summary>Regione cambiata: se il server ha già un tunnel lo ricreo nella nuova regione (l'indirizzo può cambiare).</summary>
        void OnRegionChanged()
        {
            if (regionLoading) return;
            string region = PlayitAgent.RegionKeys[Math.Max(0, cbRegion.SelectedIndex)];
            if (region == gcfg.PlayitRegion) return;
            string old = gcfg.PlayitRegion;
            gcfg.PlayitRegion = region;
            gcfg.Save();
            bool hasTunnel = PlayitAgent.IsSetUp && PlayitAgent.SavedAddressFor(ServerPort()) != null;
            if (!hasTunnel)
            {
                Msg("Regione salvata: " + PlayitAgent.RegionLabels[cbRegion.SelectedIndex] + ".\nVerrà usata quando attivi l'accesso da internet.");
                return;
            }
            if (playitBusy) { Msg("Aspetta che finisca l'operazione di playit in corso."); return; }
            if (!Ask("Ricreo il tunnel di \"" + cfg.DisplayName + "\" nella regione \"" + PlayitAgent.RegionLabels[cbRegion.SelectedIndex] + "\"?\n\n" +
                     "ATTENZIONE: l'indirizzo per gli amici potrebbe cambiare (a meno che tu non abbia un dominio personalizzato su playit).\n" +
                     "Gli altri server cambiano regione quando li scegli in alto e ripeti questa scelta."))
            {
                regionLoading = true;
                gcfg.PlayitRegion = old;
                gcfg.Save();
                cbRegion.SelectedIndex = Math.Max(0, Array.IndexOf(PlayitAgent.RegionKeys, old));
                regionLoading = false;
                return;
            }
            playitBusy = true;
            lblPlayit.ForeColor = Color.DarkOrange;
            int port = ServerPort();
            bool bedrock = cfg.Geyser;
            int bport = ServerTools.BedrockPort(cfg);
            Action<string> status = s => UI(() => { if (lblPlayit != null) lblPlayit.Text = s; });
            var oldLog = playit.Log;
            playit.Log = s => { oldLog(s); status(s); };
            Task.Run(() =>
            {
                string err = null, addr = null, bed = null;
                try { addr = playit.ChangeRegion(port, bedrock, bport, region, out bed); }
                catch (Exception ex) { err = ex.Message; }
                playit.Log = oldLog;
                UI(() =>
                {
                    playitBusy = false;
                    RefreshFriends();
                    if (err != null) { Msg("Regione non cambiata:\n\n" + err); return; }
                    lblBedrockAddr.Text = bed != null ? "Amici da telefono/console (Bedrock):  " + bed : "";
                    Msg((playit.RegionRejected
                            ? "playit non ha accettato la regione (serve playit Premium): il tunnel usa la rete globale gratuita.\n\n"
                            : "Tunnel ricreato nella regione scelta.\n\n") +
                        "Indirizzo per gli amici:\n" + addr);
                });
            });
        }

        static bool Secret_Missing()
        {
            return !File.Exists(Path.Combine(PlayitAgent.Dir, "secret.txt"));
        }

        void PlayitDisable()
        {
            playit.Stop();
            gcfg.PlayitEnabled = false;
            gcfg.Save();
            RefreshFriends();
        }

        void PlayitReset()
        {
            if (!Ask("Scollego questo PC dal tuo account playit.gg?\nPer riattivarlo servirà di nuovo il clic nel browser.\n" +
                     "(Il tunnel resta sul tuo account: se vuoi lo cancelli dal sito playit.gg.)")) return;
            playit.Reset();
            gcfg.PlayitEnabled = false;
            gcfg.Save();
            lblBedrockAddr.Text = "";
            RefreshFriends();
        }

        // ================================================================== 7. PRESTAZIONI

        static readonly bool IsAdminNow = PriorityManager.IsAdmin();

        void OnPrioChanged()
        {
            if (suppress) return;
            string key = PriorityManager.ServerKeys[Math.Max(0, cbPrio.SelectedIndex)];
            if (key == "RealTime")
            {
                bool ok = Ask("Attenzione: con 'Tempo reale' il server passa davanti anche a mouse, tastiera, rete e desktop remoto.\n" +
                              "Se il server va sotto sforzo (es. pre-generazione del mondo) il PC può sembrare bloccato.\n\n" +
                              "Usalo solo se il mini PC fa SOLO da server. Continuare?");
                if (!ok)
                {
                    suppress = true;
                    int i = Array.IndexOf(PriorityManager.ServerKeys, gcfg.ServerPriority);
                    cbPrio.SelectedIndex = i < 0 ? 1 : i;
                    suppress = false;
                    return;
                }
                if (!IsAdminNow) Msg("Senza permessi di amministratore Windows trasforma 'Tempo reale' in 'Alta'.\nPremi 'Riavvia come amministratore' in questa scheda.");
            }
            gcfg.ServerPriority = key;
            gcfg.Save();
            Task.Run(() => ReapplyPriorityAll());
        }

        // ------------------------------------------------------------ pausa automatica

        /// <summary>
        /// Ogni 30 secondi, per ogni server acceso: legge quanti giocatori ci sono (per la scheda 0)
        /// e, se la pausa automatica è attiva e il server è vuoto da troppo, lo mette in pausa.
        /// </summary>
        void CheckIdle(ServerSlot s)
        {
            if (s.Sleeping || s.IdleQueryBusy || !s.Proc.IsRunning || s.Proc.StopRequested) return;
            if ((DateTime.Now - s.Proc.StartedAt).TotalMinutes < 1) return;            // sta ancora partendo
            int port = ServerTools.JavaPort(s.Cfg);
            s.IdleQueryBusy = true;
            Task.Run(() =>
            {
                int n = McProto.QueryPlayers(port, 5000);
                UI(() =>
                {
                    s.IdleQueryBusy = false;
                    if (n < 0 || !s.Proc.IsRunning || s.Sleeping) return;          // non risponde: non decido nulla
                    if (n != s.LastPlayers) { s.LastPlayers = n; RefreshServerList(); }
                    if (!s.Cfg.IdleSleep || busy || s.BackupRunning || updateBusy) { s.EmptySince = DateTime.MinValue; return; }
                    if ((DateTime.Now - s.Proc.StartedAt).TotalMinutes < 3) return;
                    if ((DateTime.Now - s.LastChunky).TotalMinutes < 5) { s.EmptySince = DateTime.MinValue; return; }   // pre-generazione
                    if (n > 0) { s.EmptySince = DateTime.MinValue; return; }
                    // il conto parte da quando è uscito l'ultimo giocatore (riga "left the game"), non dal controllo dopo
                    if (s.EmptySince == DateTime.MinValue)
                        s.EmptySince = s.LastLeave > s.Proc.StartedAt && s.LastLeave < DateTime.Now ? s.LastLeave : DateTime.Now;
                    if ((DateTime.Now - s.EmptySince).TotalSeconds >= s.Cfg.IdleMinutes * 60 - 10) GoToSleep(s);
                });
            });
        }

        void GoToSleep(ServerSlot s)
        {
            s.Sleeping = true;
            s.EmptySince = DateTime.MinValue;
            s.Add("[Pausa] Nessun giocatore da " + s.Cfg.IdleMinutes + " minuti: spengo il server (salvando il mondo). Si riaccenderà appena qualcuno prova a entrare.");
            if (s == cur)
            {
                lblState.Text = "● Pausa in corso...";
                lblState.ForeColor = Color.DarkOrange;
            }
            Task.Run(() =>
            {
                s.Proc.Stop();
                UI(() =>
                {
                    StartWakeListener(s);
                    // backup a server spento: chi entra intanto aspetta la fine (vedi WakeUp)
                    if (s.Cfg.BackupOnPause && s.Sleeping && !s.Proc.IsRunning)
                    {
                        s.Add("[Pausa] Backup del mondo prima di restare in pausa.");
                        RunBackup(s, true);
                    }
                });
            });
        }

        bool checkingWake;

        /// <summary>Server in pausa: ogni minuto controllo che la porta risponda davvero. Se l'ascolto si è fermato
        /// (rete che si riavvia, errore di Windows...) lo rimetto su, altrimenti chi entra trova "Connection refused".</summary>
        void CheckWakeListeners()
        {
            if (checkingWake) return;
            var list = slots.Where(x => x.Sleeping && !x.Proc.IsRunning && !x.Wake.Woken).ToList();
            if (list.Count == 0) return;
            checkingWake = true;
            Task.Run(() =>
            {
                try
                {
                    foreach (var s in list)
                    {
                        if (s.Wake.Answers()) continue;
                        var sl = s;
                        UI(() =>
                        {
                            if (!sl.Sleeping || sl.Proc.IsRunning) return;
                            sl.Add("[Pausa] La porta " + ServerTools.JavaPort(sl.Cfg) + " non rispondeva più: rimetto in ascolto la pausa.");
                            try { sl.Wake.Stop(); } catch { }
                            StartWakeListener(sl);
                        });
                    }
                }
                finally { checkingWake = false; }
            });
        }

        void StartWakeListener(ServerSlot s)
        {
            if (!s.Sleeping || s.Proc.IsRunning) return;
            int port = ServerTools.JavaPort(s.Cfg);
            try
            {
                ApplyWakeTexts(s);
                s.Wake.Start(port, s.Cfg.Geyser ? ServerTools.BedrockPort(s.Cfg) : 0);
                s.Add("[Pausa] Server in pausa: in attesa di giocatori sulla porta " + port + ".");
                Task.Run(() => ApplyPowerPlan());   // in pausa: Risparmio di energia
            }
            catch (Exception ex)
            {
                s.Add("[Pausa] " + ex.Message + " Riaccendo il server.");
                s.Sleeping = false;
                StartSlot(s, true);
            }
            if (s == cur) UpdateState();
            RefreshServerList();
        }

        void WakeUp(ServerSlot s, string who)
        {
            if (!s.Sleeping) return;
            s.Add("[Pausa] " + who + " vuole entrare: riaccendo il server.");
            if (tray != null) tray.ShowBalloonTip(4000, "MineServer Manager", who + " vuole entrare in '" + s.Cfg.DisplayName + "': lo riaccendo.", ToolTipIcon.Info);
            s.Wake.Stop();
            Task.Run(() =>
            {
                System.Threading.Thread.Sleep(1500);   // lascio a Windows il tempo di liberare la porta
                if (s.BackupRunning) s.Add("[Pausa] Aspetto che finisca il backup, poi riaccendo.");
                for (int i = 0; i < 1200 && s.BackupRunning; i++) System.Threading.Thread.Sleep(500);   // max 10 minuti
                UI(() => { if (s.Sleeping) StartSlot(s, true); });
            });
        }

        /// <summary>Con la whitelist attiva, solo chi è nella whitelist può svegliare il server.</summary>
        static bool CanWake(AppConfig c, string name)
        {
            try
            {
                if (!"true".Equals(Props.Get(c.ServerDir, "white-list"), StringComparison.OrdinalIgnoreCase)) return true;
                if (string.IsNullOrEmpty(name)) return false;
                string f = Path.Combine(c.ServerDir, "whitelist.json");
                if (!File.Exists(f)) return false;
                var arr = J.A(new System.Web.Script.Serialization.JavaScriptSerializer().DeserializeObject(File.ReadAllText(f)));
                if (arr == null) return false;
                foreach (var o in arr)
                    if (name.Equals(J.S(J.P(o, "name")), StringComparison.OrdinalIgnoreCase)) return true;
                return false;
            }
            catch { return true; }
        }

        // ------------------------------------------------------------ piani energetici

        /// <summary>Il piano energetico automatico funziona solo se è attiva anche la modalità server dedicato.</summary>
        bool PowerAutoActive
        {
            get { return gcfg.AutoPowerPlan && gcfg.BoostEnabled; }
        }

        void TogglePowerAuto()
        {
            gcfg.AutoPowerPlan = chkPowerAuto.Checked;
            gcfg.Save();
            UpdatePowerControls();
            SyncPowerPlan();
        }

        /// <summary>Attiva o toglie il piano automatico secondo le due spunte (rimette quello di prima quando si spegne).</summary>
        void SyncPowerPlan()
        {
            Task.Run(() =>
            {
                if (PowerAutoActive)
                {
                    RememberOriginalPlan();
                    powerNow = null;
                    ApplyPowerPlan();
                }
                else RestoreOriginalPlan();
            });
        }

        void UpdatePowerControls()
        {
            if (chkPowerAuto == null) return;
            chkPowerAuto.Enabled = gcfg.BoostEnabled;
            chkSaverPause.Enabled = gcfg.BoostEnabled && chkPowerAuto.Checked;
            if (cbPerfPlan != null) cbPerfPlan.Enabled = chkSaverPause.Enabled;
            lblPowerNeedsBoost.Visible = !gcfg.BoostEnabled;
        }

        void RememberOriginalPlan()
        {
            if (!string.IsNullOrEmpty(gcfg.PowerOriginalGuid)) return;
            string a = PowerPlan.Active();
            if (a == null || a == gcfg.PowerPerfGuid || a == gcfg.PowerSaverGuid) return;
            gcfg.PowerOriginalGuid = a;
            gcfg.Save();
        }

        void RestoreOriginalPlan()
        {
            lock (powerLock)
            {
                string g = gcfg.PowerOriginalGuid;
                if (string.IsNullOrEmpty(g)) return;
                if (PowerPlan.Exists(g) && PowerPlan.SetActive(g))
                    Log("[Energia] Rimesso il piano energetico di prima: " + PowerPlan.NameOf(g) + ".");
                gcfg.PowerOriginalGuid = "";
                gcfg.Save();
                powerNow = null;
            }
        }

        /// <summary>
        /// Ogni 2 minuti: se qualcun altro (Windows, ReviOS, un altro programma) ha cambiato il piano energetico,
        /// rimetto quello giusto.
        /// </summary>
        void CheckPowerPlan()
        {
            if (!PowerAutoActive || powerNow == null) return;
            Task.Run(() =>
            {
                try
                {
                    string a = PowerPlan.Active();
                    if (a == null || a == powerNow) return;
                    Log("[Energia] Il piano energetico era stato cambiato da fuori: lo rimetto.");
                    powerNow = null;
                    ApplyPowerPlan();
                }
                catch { }
            });
        }

        /// <summary>Server acceso: Prestazioni eccellenti. Spento o in pausa: Risparmio di energia.</summary>
        void ApplyPowerPlan()
        {
            if (!PowerAutoActive) return;
            lock (powerLock)
            {
                try
                {
                    bool running = slots.Any(x => x.Proc.IsRunning);
                    bool paused = !running && slots.Any(x => x.Sleeping);
                    // in pausa: Risparmio di energia (salvo se l'utente ha tolto la spunta)
                    bool on = running || (paused && !gcfg.SaverWhenPaused);
                    string why = running ? " (server acceso)" : paused ? " (server in pausa)" : " (server spento)";
                    Action<string> log = s => Log("[Energia] " + s);
                    string g = on ? PowerPlan.EnsurePerformance(gcfg, log) : PowerPlan.EnsureSaver(gcfg, log);
                    if (g == null) { log("Nessun piano energetico adatto trovato."); return; }
                    if (g == powerNow) return;
                    if (PowerPlan.SetActive(g))
                    {
                        powerNow = g;
                        log("Piano energetico: " + PowerPlan.NameOf(g) + why);
                    }
                    else log("Windows non ha permesso di cambiare il piano energetico.");
                }
                catch (Exception ex) { Log("[Energia] " + ex.Message); }
            }
        }

        // ================================================================== 0. I MIEI SERVER (più server)

        Panel serverBar;
        Button btnTheme;
        ComboBox cbTheme;
        readonly ToolTip themeTip = new ToolTip();
        bool themeLoading;
        ComboBox cbServer;
        ListView lvServers;
        ProgressBar pbRam;
        Label lblRam, lblAutoHint;
        CheckBox chkStagger;
        bool syncingCombo, refreshingList;

        ServerSlot AddSlot(AppConfig c)
        {
            var sl = new ServerSlot(c);
            sl.Proc.Output += line =>
            {
                sl.Add(line);
                if (line.IndexOf("Done (", StringComparison.Ordinal) >= 0 && line.IndexOf("For help", StringComparison.Ordinal) > 0) sl.Ready = true;
                if (line.IndexOf("[Chunky]", StringComparison.OrdinalIgnoreCase) >= 0) sl.LastChunky = DateTime.Now;
                if (line.IndexOf(" the game", StringComparison.Ordinal) > 0)
                {
                    string clean = Ansi.Replace(line, "");
                    var m = JoinRx.Match(clean);
                    if (m.Success) OnPlayerEvent(sl, m.Groups[1].Value, true);
                    else if ((m = LeftRx.Match(clean)).Success) { sl.LastLeave = DateTime.Now; OnPlayerEvent(sl, m.Groups[1].Value, false); }
                }
            };
            sl.Proc.StateChanged += () => UI(() =>
            {
                if (sl == cur) UpdateState();
                RefreshServerList();
                // chiuso da solo (non fermato da noi) nei primi 10 minuti: forse una mod solo client
                if (!sl.Proc.IsRunning && !sl.Proc.StopRequested && !sl.Sleeping && (DateTime.Now - sl.Proc.StartedAt).TotalMinutes < 10)
                    CheckCrashForClientMods(sl);
            });
            sl.Proc.StateChanged += () => Task.Run(() => ApplyPowerPlan());
            sl.Proc.StateChanged += () => { if (!sl.Proc.IsRunning) sl.Ready = false; };
            sl.Proc.Started += pid => { sl.Ready = false; OnServerStarted(sl, pid); };
            sl.Proc.MissingMods += ids => UI(() => OfferMissingMods(sl, ids));
            sl.Wake.Log = m => sl.Add("[Pausa] " + m);
            sl.Wake.CanWake = n => CanWake(sl.Cfg, n);
            sl.Wake.WakeRequested = who => UI(() => WakeUp(sl, who));
            sl.Wake.ServerReady = () => sl.Ready && sl.Proc.IsRunning;
            sl.Wake.AutoJoin = () => sl.Cfg.AutoJoin;
            sl.Wake.MaxPlayers = () =>
            {
                int n;
                return int.TryParse(Props.Get(sl.Cfg.ServerDir, "max-players"), out n) ? n : 20;
            };
            ApplyWakeTexts(sl);
            slots.Add(sl);
            return sl;
        }

        void BuildServerBar()
        {
            serverBar = new Panel();
            serverBar.Dock = DockStyle.Top;
            serverBar.Height = 42;
            serverBar.BackColor = Color.FromArgb(233, 238, 244);
            Controls.Add(serverBar);

            var l = Lbl(serverBar, "Server:", 10, 10);
            l.Font = new Font(Font, FontStyle.Bold);
            cbServer = new ComboBox();
            cbServer.DropDownStyle = ComboBoxStyle.DropDownList;
            cbServer.DrawMode = DrawMode.OwnerDrawFixed;
            cbServer.ItemHeight = 20;
            cbServer.Font = new Font("Segoe UI", 10F);
            Put(serverBar, cbServer, 68, 8, 290, 0);
            cbServer.DrawItem += DrawServerItem;
            cbServer.SelectedIndexChanged += (s, e) =>
            {
                if (syncingCombo) return;
                SwitchTo(cbServer.SelectedItem as ServerSlot);
            };
            Btn(serverBar, "+ Nuovo server", 368, 7, 120, (s, e) => NewServer());
            Btn(serverBar, "Aggiungi server esistente...", 494, 7, 178, (s, e) => AddExistingServer());
            Btn(serverBar, "Rinomina", 678, 7, 80, (s, e) => RenameServer());
            Btn(serverBar, "Elimina", 764, 7, 72, (s, e) => DeleteServer());
            btnTheme = Btn(serverBar, "Notte", 842, 7, 86, (s, e) => SetTheme(Theme.Dark ? "light" : "dark"));
            themeTip.SetToolTip(btnTheme, "Modalità notte (si sceglie anche \"Automatica\" nella scheda 8. PC e programma)");
            RebuildCombo();
        }

        static Color StateColor(ServerSlot s)
        {
            if (s.Proc.IsRunning) return Color.FromArgb(46, 158, 68);
            if (s.Sleeping) return Color.SteelBlue;
            return s.Cfg.Installed ? Color.FromArgb(179, 58, 58) : Color.Gray;
        }

        void DrawServerItem(object sender, DrawItemEventArgs e)
        {
            e.DrawBackground();
            if (e.Index < 0 || e.Index >= cbServer.Items.Count) return;
            var sl = cbServer.Items[e.Index] as ServerSlot;
            if (sl == null) return;
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(StateColor(sl)))
                g.FillEllipse(b, e.Bounds.X + 4, e.Bounds.Y + (e.Bounds.Height - 10) / 2, 10, 10);
            bool sel = (e.State & DrawItemState.Selected) != 0;
            string txt = sl.Cfg.DisplayName + "   (" + sl.StateText().ToLowerInvariant() + ")";
            TextRenderer.DrawText(g, txt, e.Font, new Rectangle(e.Bounds.X + 20, e.Bounds.Y, e.Bounds.Width - 20, e.Bounds.Height),
                e.ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            e.DrawFocusRectangle();
        }

        void RebuildCombo()
        {
            if (cbServer == null) return;
            syncingCombo = true;
            try
            {
                cbServer.Items.Clear();
                foreach (var sl in slots) cbServer.Items.Add(sl);
                cbServer.SelectedItem = cur;
            }
            finally { syncingCombo = false; }
        }

        void SyncCombo()
        {
            if (cbServer == null) return;
            syncingCombo = true;
            try { cbServer.SelectedItem = cur; }
            finally { syncingCombo = false; }
            cbServer.Invalidate();
        }

        void UpdateServerBarState()
        {
            if (cbServer != null) cbServer.Invalidate();
        }

        void BuildServersTab()
        {
            var p = NewTab("0. I miei server");

            var g1 = new GroupBox();
            g1.Text = "Tutti i tuoi server  (spunta = si accende da solo all'accensione del PC)";
            Put(p, g1, 12, 10, 800, 290);
            lvServers = new ListView();
            lvServers.View = View.Details;
            lvServers.CheckBoxes = true;
            lvServers.FullRowSelect = true;
            lvServers.HideSelection = false;
            lvServers.MultiSelect = false;
            lvServers.Columns.Add("Nome", 200);
            lvServers.Columns.Add("Tipo", 120);
            lvServers.Columns.Add("Stato", 150);
            lvServers.Columns.Add("Porta", 60);
            lvServers.Columns.Add("RAM", 55);
            lvServers.Columns.Add("Indirizzo per gli amici", 190);
            Put(g1, lvServers, 15, 24, 770, 210);
            lvServers.ItemChecked += (s, e) =>
            {
                if (refreshingList) return;
                var sl = e.Item.Tag as ServerSlot;
                if (sl == null) return;
                sl.Cfg.AutoStart = e.Item.Checked;
                sl.Cfg.Save();
                UpdateAutostartHint();
            };
            lvServers.DoubleClick += (s, e) =>
            {
                var sl = SelectedListSlot();
                if (sl == null) return;
                SwitchTo(sl);
                tabs.SelectedIndex = sl.Cfg.Installed ? 2 : 1;
            };
            var bStart = Btn(g1, "Avvia", 15, 244, 90, (s, e) => { var sl = SelectedListSlot(); if (sl != null) StartSlot(sl, false); });
            var bStop = Btn(g1, "Ferma", 111, 244, 90, (s, e) => { var sl = SelectedListSlot(); if (sl != null) StopSlot(sl); });
            var bOpen = Btn(g1, "Apri nelle altre schede", 207, 244, 170, (s, e) =>
            {
                var sl = SelectedListSlot();
                if (sl == null) return;
                SwitchTo(sl);
                tabs.SelectedIndex = sl.Cfg.Installed ? 2 : 1;
            });
            var hint = Lbl(g1, "Doppio clic su una riga = la apri. Porte e cartelle le sceglie il programma, diverse per ogni server.", 385, 249);
            hint.ForeColor = Color.DimGray;

            var g2 = new GroupBox();
            g2.Text = "Memoria (RAM) del PC";
            Put(p, g2, 12, 310, 395, 120);
            pbRam = Put(g2, new ProgressBar(), 15, 28, 360, 18);
            lblRam = Lbl(g2, "", 15, 54);
            var ramHint = Lbl(g2, "La RAM di ogni server si cambia nella scheda 3. Impostazioni.\nSe non basta per accenderne un altro, te lo dico prima.", 15, 78);
            ramHint.ForeColor = Color.DimGray;

            var g3 = new GroupBox();
            g3.Text = "Accensione del PC";
            Put(p, g3, 417, 310, 395, 120);
            Lbl(g3, "Si accendono da soli i server con la spunta nell'elenco qui sopra.", 15, 24);
            chkStagger = Chk(g3, "Uno alla volta, a 1 minuto di distanza (il mini PC non si blocca)", 15, 48, gcfg.StaggerStart);
            chkStagger.CheckedChanged += (s, e) => { gcfg.StaggerStart = chkStagger.Checked; gcfg.Save(); };
            lblAutoHint = Lbl(g3, "", 15, 76);
            lblAutoHint.ForeColor = Color.DarkOrange;

            RegisterLayout(p, () =>
            {
                int w = p.ClientSize.Width;
                if (w < 300) return;
                g1.Width = w - 24;
                lvServers.Width = g1.Width - 30;
                // l'ultima colonna riempie tutto lo spazio (niente riquadro vuoto a destra nell'intestazione)
                int rest = lvServers.ClientSize.Width - 200 - 120 - 150 - 60 - 55;
                lvServers.Columns[5].Width = Math.Max(150, rest);
                int half = (w - 34) / 2;
                g2.Width = half;
                g3.Left = 12 + half + 10;
                g3.Width = half;
                pbRam.Width = half - 30;
            });
        }

        ServerSlot SelectedListSlot()
        {
            if (lvServers.SelectedItems.Count == 0)
            {
                Msg("Seleziona prima un server nell'elenco.");
                return null;
            }
            return lvServers.SelectedItems[0].Tag as ServerSlot;
        }

        void UpdateAutostartHint()
        {
            if (lblAutoHint == null) return;
            bool any = slots.Any(x => x.Cfg.AutoStart);
            lblAutoHint.Text = any && !SystemTweaks.IsAutostart()
                ? "Attenzione: attiva anche \"Apri il programma all'accensione del PC\" (scheda 8)."
                : "";
        }

        void RefreshServerList()
        {
            if (lvServers == null || IsDisposed) return;
            if (InvokeRequired) { UI(RefreshServerList); return; }
            refreshingList = true;
            try
            {
                lvServers.BeginUpdate();
                if (lvServers.Items.Count != slots.Count)
                {
                    lvServers.Items.Clear();
                    foreach (var sl in slots) lvServers.Items.Add(new ListViewItem(new[] { "", "", "", "", "", "" }));
                }
                for (int i = 0; i < slots.Count; i++)
                {
                    var sl = slots[i];
                    var it = lvServers.Items[i];
                    it.Tag = sl;
                    int port = ServerTools.JavaPort(sl.Cfg);
                    string addr = sl.Cfg.Installed ? PlayitAgent.SavedAddressFor(port) : null;
                    it.Text = sl.Cfg.DisplayName + (sl == cur ? "   ◄" : "");
                    it.SubItems[1].Text = sl.Cfg.TypeLabel;
                    it.SubItems[2].Text = "● " + sl.StateText();
                    it.SubItems[3].Text = sl.Cfg.Installed ? port.ToString() : "-";
                    it.SubItems[4].Text = sl.Cfg.RamGB + " GB";
                    it.SubItems[5].Text = addr ?? "— (non attivato)";
                    it.UseItemStyleForSubItems = false;
                    it.SubItems[2].ForeColor = Theme.Readable(StateColor(sl));
                    if (it.Checked != sl.Cfg.AutoStart) it.Checked = sl.Cfg.AutoStart;
                }
                lvServers.EndUpdate();

                int total = ServerTools.TotalRamGB();
                int used = slots.Where(x => x.IsActive).Sum(x => x.Cfg.RamGB);
                pbRam.Maximum = Math.Max(1, total);
                pbRam.Value = Math.Max(0, Math.Min(pbRam.Maximum, used));
                lblRam.Text = total > 0
                    ? "Server accesi o in pausa: " + used + " GB su " + total + " GB   ·   restano " + Math.Max(0, total - used) + " GB a Windows"
                    : "Server accesi o in pausa: " + used + " GB";
                lblRam.ForeColor = total > 0 && used > total - 2 ? Color.Firebrick : SystemColors.ControlText;
            }
            finally { refreshingList = false; }
            UpdateServerBarState();
            if (tabs.SelectedIndex == 6) RefreshIps();   // elenco delle porte nella scheda Giocatori
        }

        /// <summary>Passa a un altro server: tutte le schede mostrano i suoi dati.</summary>
        void SwitchTo(ServerSlot s)
        {
            if (s == null || s == cur) { SyncCombo(); return; }
            if (busy) { Msg("Aspetta che finisca l'installazione in corso."); SyncCombo(); return; }
            cur = s;
            gcfg.CurrentId = s.Cfg.Id;
            gcfg.Save();
            LoadCurrentServer();
        }

        void LoadCurrentServer()
        {
            loadingServer = true;
            try
            {
                txtLog.Text = cur.HistoryText();
                cur.DropPending();
                txtLog.SelectionStart = txtLog.TextLength;
                txtLog.ScrollToCaret();
                chkAutoRestart.Checked = cfg.AutoRestart;
                txtJvmArgs.Text = cfg.JvmArgs;
                chkAikar.Checked = cfg.AikarFlags;
                UpdateJvmInfo();
                chkBackup.Checked = cfg.BackupEnabled;
                dtBackup.Value = TimeOf(cfg.BackupTime);
                numKeep.Value = Math.Max(numKeep.Minimum, Math.Min(numKeep.Maximum, cfg.BackupKeep));
                chkRestart.Checked = cfg.DailyRestart;
                dtRestart.Value = TimeOf(cfg.RestartTime);
                chkIdle.Checked = cfg.IdleSleep;
                chkBackupPause.Checked = cfg.BackupOnPause;
                chkAutoJoin.Checked = cfg.AutoJoin;
                numIdle.Value = Math.Max(numIdle.Minimum, Math.Min(numIdle.Maximum, cfg.IdleMinutes));
                int ti = Array.IndexOf(Installer.Types, cfg.ServerType);
                cbType.SelectedIndex = ti < 0 ? 1 : ti;
                if (cfg.Installed && cfg.ServerDir != "")
                {
                    txtDir.Text = cfg.ServerDir;
                    lastDefaultDir = "";
                }
                else
                {
                    txtDir.Text = DefaultDir(SelType());
                    lastDefaultDir = txtDir.Text;
                }
                if (chkGeyser.Enabled) chkGeyser.Checked = cfg.Geyser;
                grid.Rows.Clear();
                personalizeLoaded = false;
                RefreshAll();
            }
            finally { loadingServer = false; }
            LoadVersions();
            if (tabs.SelectedIndex == 7) LoadPersonalize();
            lblWl.Text = "";
            RefreshFriends();
            UpdateState();
            UpdateStats();
            RefreshServerList();
            SyncCombo();
            Text = "MineServer Manager " + AppInfo.Version + "  -  " + cfg.DisplayName;
        }

        string Prompt(string title, string text, string def)
        {
            using (var f = new Form())
            {
                f.Text = title;
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.StartPosition = FormStartPosition.CenterParent;
                f.MinimizeBox = false;
                f.MaximizeBox = false;
                f.ShowInTaskbar = false;
                f.Font = Font;
                f.ClientSize = new Size(420, 140);
                var l = new Label();
                l.Text = text;
                l.SetBounds(12, 12, 396, 44);
                var t = new TextBox();
                t.Text = def ?? "";
                t.SetBounds(12, 62, 396, 24);
                var ok = new Button();
                ok.Text = "OK";
                ok.DialogResult = DialogResult.OK;
                ok.SetBounds(232, 100, 85, 28);
                var no = new Button();
                no.Text = "Annulla";
                no.DialogResult = DialogResult.Cancel;
                no.SetBounds(323, 100, 85, 28);
                f.Controls.AddRange(new Control[] { l, t, ok, no });
                if (Theme.Dark) Theme.Apply(f, true);
                f.AcceptButton = ok;
                f.CancelButton = no;
                return f.ShowDialog(this) == DialogResult.OK ? t.Text.Trim() : null;
            }
        }

        void NewServer()
        {
            if (busy) { Msg("Aspetta che finisca l'installazione in corso."); return; }
            string name = Prompt("Nuovo server", "Come vuoi chiamare il nuovo server?\n(es. \"Creativa\", \"Mondo con le mod\")", "Server " + (slots.Count + 1));
            if (name == null) return;
            if (name == "") name = "Server " + (slots.Count + 1);
            var c = gcfg.AddServer(name);
            if (slots.Any(x => x.Cfg.Installed)) c.RamGB = 4;   // c'è già un altro server: RAM più bassa
            c.Save();
            var sl = AddSlot(c);
            RebuildCombo();
            SwitchTo(sl);
            tabs.SelectedIndex = 1;
            Msg("Creato \"" + name + "\".\n\nOra scegli tipo e versione e premi \"Installa server\".\n" +
                "Cartella e porta vengono scelte da sole, diverse da quelle degli altri server.");
        }

        void AddExistingServer()
        {
            if (busy) { Msg("Aspetta che finisca l'installazione in corso."); return; }
            string dir;
            using (var d = new FolderBrowserDialog())
            {
                d.Description = "Scegli la cartella del server già esistente (quella con server.jar, mods, world...)";
                d.SelectedPath = AppConfig.BaseDir;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                dir = d.SelectedPath;
            }
            if (gcfg.Servers.Any(c => c.Installed && string.Equals(ServerTools.Full(c.ServerDir), ServerTools.Full(dir), StringComparison.OrdinalIgnoreCase)))
            {
                Msg("Questo server è già nell'elenco.");
                return;
            }
            var det = ServerTools.Detect(dir);
            if (det.Error != null) { Msg(det.Error); return; }
            string ver = det.Version;
            if (string.IsNullOrEmpty(ver))
            {
                ver = Prompt("Versione di Minecraft", "Ho trovato un server " + det.Type + ", ma non capisco la versione.\nScrivila tu (es. 1.21.10):", "");
                if (string.IsNullOrEmpty(ver)) return;
            }
            string name = Prompt("Aggiungi server esistente", "Ho trovato un server " + det.Type + " " + ver + ".\nCome lo chiamo?", Path.GetFileName(dir));
            if (name == null) return;
            if (name == "") name = det.Type + " " + ver;

            tabs.SelectedIndex = 1;
            SetBusy(true, "Preparo Java...");
            AppendInstallLog("=== Aggiungo il server esistente " + det.Type + " " + ver + " (" + dir + ") ===");
            var inst = new Installer();
            inst.Log = s => UI(() => AppendInstallLog(s));
            inst.Progress = pc => UI(() =>
            {
                if (pc < 0) progress.Style = ProgressBarStyle.Marquee;
                else { progress.Style = ProgressBarStyle.Blocks; progress.Value = Math.Max(0, Math.Min(100, pc)); }
            });
            Task.Run(() =>
            {
                string err = null, java = null;
                try { java = inst.EnsureJava(Installer.JavaMajorFor(ver)); }
                catch (Exception ex) { err = ex.Message; }
                UI(() =>
                {
                    SetBusy(false, err == null ? "Fatto!" : "Errore");
                    if (err != null) { Msg("Non riesco a preparare Java per questo server:\n" + err); return; }
                    var c = gcfg.AddServer(name);
                    c.ServerType = det.Type;
                    c.McVersion = ver;
                    c.ServerDir = dir;
                    c.JavaPath = java;
                    c.LaunchMode = det.Mode;
                    c.LaunchTarget = det.Target;
                    c.LoaderVersion = det.LoaderVersion ?? "";
                    c.Geyser = det.Geyser;
                    c.Installed = true;
                    if (slots.Any(x => x.Cfg.Installed)) c.RamGB = 4;
                    c.Save();
                    var sl = AddSlot(c);
                    string portNote = EnsureUniquePort(sl);
                    RebuildCombo();
                    SwitchTo(sl);
                    AppendInstallLog("=== Server aggiunto ===");
                    Msg("Aggiunto \"" + name + "\" (" + det.Type + " " + ver + ").\n\nIl mondo, le mod e le impostazioni sono quelli che c'erano." +
                        (portNote != null ? "\n\n" + portNote : ""));
                    tabs.SelectedIndex = 0;
                });
            });
        }

        /// <summary>Se la porta del server è già usata da un altro server dell'elenco, ne sceglie una libera. Ritorna una nota o null.</summary>
        string EnsureUniquePort(ServerSlot sl)
        {
            var c = sl.Cfg;
            if (!c.Installed) return null;
            int mine = ServerTools.JavaPort(c);
            bool clash = gcfg.Servers.Any(o => o != c && o.Installed && ServerTools.JavaPort(o) == mine);
            if (!clash) return null;
            int p = ServerTools.NextFreePort(gcfg.Servers, c);
            try
            {
                McText.SetProp(c.ServerDir, "server-port", p.ToString());
                string note = "Porta impostata a " + p + " (la " + mine + " è già usata da un altro server).";
                sl.Add("[Manager] " + note);
                return note;
            }
            catch (Exception ex)
            {
                sl.Add("[Manager] Non riesco a cambiare la porta: " + ex.Message);
                return "Attenzione: questo server usa la stessa porta (" + mine + ") di un altro. Cambiala nella scheda Impostazioni.";
            }
        }

        void RenameServer()
        {
            string name = Prompt("Rinomina server", "Nuovo nome per \"" + cfg.DisplayName + "\":", cfg.DisplayName);
            if (string.IsNullOrEmpty(name)) return;
            cfg.Name = name;
            cfg.Save();
            RefreshServerList();
            SyncCombo();
            Text = "MineServer Manager " + AppInfo.Version + "  -  " + cfg.DisplayName;
        }

        void DeleteServer()
        {
            if (busy) { Msg("Aspetta che finisca l'installazione in corso."); return; }
            var sl = cur;
            if (slots.Count == 1) { Msg("È l'unico server dell'elenco: non si può eliminare."); return; }
            if (sl.IsActive) { Msg("Prima ferma \"" + sl.Cfg.DisplayName + "\" (scheda 2. Console)."); return; }
            string dir = sl.Cfg.ServerDir;
            bool hasFiles = sl.Cfg.Installed && Directory.Exists(dir);
            DialogResult r;
            if (hasFiles)
            {
                r = MessageBox.Show(this,
                    "Eliminare \"" + sl.Cfg.DisplayName + "\"?\n\n" +
                    "Sì = toglilo dall'elenco E CANCELLA la sua cartella (mondo, mod, tutto):\n      " + dir + "\n\n" +
                    "No = toglilo solo dall'elenco: i file restano sul disco e puoi riaggiungerlo con \"Aggiungi server esistente\".\n\n" +
                    "Annulla = non fare niente",
                    "Elimina server", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
                if (r == DialogResult.Cancel) return;
            }
            else
            {
                if (!Ask("Togliere \"" + sl.Cfg.DisplayName + "\" dall'elenco?")) return;
                r = DialogResult.No;
            }
            if (r == DialogResult.Yes)
            {
                string full = ServerTools.Full(dir);
                bool looksLikeServer = File.Exists(Path.Combine(full, "server.properties")) || Directory.Exists(Path.Combine(full, "world"));
                bool safe = full.Length > 3 && full.Split('\\', '/').Length >= 3 &&
                            !string.Equals(full, ServerTools.Full(AppConfig.BaseDir), StringComparison.OrdinalIgnoreCase) &&
                            looksLikeServer;
                if (!safe) { Msg("Per sicurezza non cancello questa cartella:\n" + dir + "\n\nTolgo solo il server dall'elenco."); r = DialogResult.No; }
                else if (Ask("Faccio prima un backup del mondo? (Consigliato: finisce nella cartella \"" + Path.GetFileName(sl.Cfg.BackupDir) + "\".)"))
                {
                    try
                    {
                        string zip = Backup.Run(sl.Cfg, sl.Proc, s => { });
                        Msg("Backup fatto: " + Path.GetFileName(zip));
                    }
                    catch (Exception ex)
                    {
                        if (!Ask("Backup non riuscito (" + ex.Message + ").\nCancello lo stesso?")) return;
                    }
                }
            }
            if (r == DialogResult.Yes)
            {
                try { Directory.Delete(dir, true); }
                catch (Exception ex) { Msg("Non sono riuscito a cancellare tutto (" + ex.Message + ").\nPuoi finire a mano: " + dir); }
            }
            slots.Remove(sl);
            gcfg.RemoveServer(sl.Cfg);
            cur = slots.FirstOrDefault(x => x.Cfg.Id == gcfg.CurrentId) ?? slots[0];
            gcfg.CurrentId = cur.Cfg.Id;
            gcfg.Save();
            RebuildCombo();
            LoadCurrentServer();
            tabs.SelectedIndex = 0;
        }

        // ------------------------------------------------------------ accensione scaglionata

        void QueueStart(List<ServerSlot> list)
        {
            foreach (var s in list)
                if (s != null && s.Cfg.Installed && !startQueue.Contains(s)) startQueue.Add(s);
            nextQueuedStart = DateTime.MinValue;
            ProcessStartQueue();
        }

        void ProcessStartQueue()
        {
            if (startQueue.Count == 0 || DateTime.Now < nextQueuedStart) return;
            var s = startQueue[0];
            startQueue.RemoveAt(0);
            if (!s.Proc.IsRunning) StartSlot(s, true);
            if (startQueue.Count > 0)
            {
                int wait = gcfg.StaggerStart ? 60 : 5;
                nextQueuedStart = DateTime.Now.AddSeconds(wait);
                s.Add("[Manager] Il prossimo server (" + startQueue[0].Cfg.DisplayName + ") parte tra " + wait + " secondi.");
            }
        }

        // ================================================================== MODPACK, MOD SOLO CLIENT, SPARK, OTTIMIZZA

        /// <summary>Finestra con un elenco da spuntare. Restituisce gli indici scelti, null se annullato.</summary>
        /// <summary>Testo della finestra delle mod solo client: spuntate solo quelle sicure.</summary>
        static string ClientText(List<ModInfo> client, int total)
        {
            int sure = client.Count(m => m.Sure);
            string t = (total > 0 ? "Su " + total + " mod, " : "") + client.Count + " servono solo a chi gioca.\n";
            if (sure > 0) t += "Spuntate: le " + sure + " che lo dichiarano loro stesse (sicuro). ";
            if (sure < client.Count) t += "Non spuntate: le " + (client.Count - sure) + " \"probabili\" (lo dice Modrinth o il mio elenco): toglile solo se sei sicuro.\n";
            return t + "Vanno in \"" + ModCheck.DisabledFolder + "\": non vengono cancellate e si possono rimettere con \"Mod disattivate...\".";
        }

        List<int> ChooseItems(string title, string text, IList<string> items, bool allChecked, string okText)
        {
            return ChooseItems(title, text, items, i => allChecked, okText);
        }

        List<int> ChooseItems(string title, string text, IList<string> items, Func<int, bool> isChecked, string okText)
        {
            using (var f = new Form())
            {
                f.Text = title;
                f.StartPosition = FormStartPosition.CenterParent;
                f.MinimizeBox = false;
                f.ShowInTaskbar = false;
                f.Font = Font;
                f.ClientSize = new Size(760, 480);
                f.MinimumSize = new Size(520, 320);
                var l = new Label();
                l.Text = text;
                l.SetBounds(12, 10, 736, 72);
                l.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
                var list = new CheckedListBox();
                list.CheckOnClick = true;
                list.IntegralHeight = false;
                list.HorizontalScrollbar = true;
                list.SetBounds(12, 86, 736, 344);
                list.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
                for (int i = 0; i < items.Count; i++) list.Items.Add(items[i], isChecked(i));
                var all = new Button();
                all.Text = "Tutte / nessuna";
                all.SetBounds(12, 440, 130, 28);
                all.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
                all.Click += (s, e) =>
                {
                    bool any = list.CheckedItems.Count < list.Items.Count;
                    for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, any);
                };
                var ok = new Button();
                ok.Text = okText;
                ok.DialogResult = DialogResult.OK;
                ok.SetBounds(468, 440, 180, 28);
                ok.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
                var no = new Button();
                no.Text = "Annulla";
                no.DialogResult = DialogResult.Cancel;
                no.SetBounds(654, 440, 94, 28);
                no.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
                f.Controls.AddRange(new Control[] { l, list, all, ok, no });
                f.AcceptButton = ok;
                f.CancelButton = no;
                if (Theme.Dark) Theme.Apply(f, true);
                if (f.ShowDialog(this) != DialogResult.OK) return null;
                var res = new List<int>();
                foreach (int i in list.CheckedIndices) res.Add(i);
                return res;
            }
        }

        /// <summary>Tre (o più) scelte con un pulsante ciascuna. -1 = annullato.</summary>
        int ChooseOne(string title, string text, string[] options)
        {
            using (var f = new Form())
            {
                f.Text = title;
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.StartPosition = FormStartPosition.CenterParent;
                f.MinimizeBox = false;
                f.MaximizeBox = false;
                f.ShowInTaskbar = false;
                f.Font = Font;
                f.ClientSize = new Size(520, 70 + options.Length * 44 + 40);
                var l = new Label();
                l.Text = text;
                l.SetBounds(12, 12, 496, 50);
                f.Controls.Add(l);
                int chosen = -1;
                for (int i = 0; i < options.Length; i++)
                {
                    int k = i;
                    var b = new Button();
                    b.Text = options[i];
                    b.TextAlign = ContentAlignment.MiddleLeft;
                    b.SetBounds(12, 66 + i * 44, 496, 38);
                    b.Click += (s, e) => { chosen = k; f.DialogResult = DialogResult.OK; };
                    f.Controls.Add(b);
                }
                var no = new Button();
                no.Text = "Annulla";
                no.DialogResult = DialogResult.Cancel;
                no.SetBounds(414, 66 + options.Length * 44 + 4, 94, 28);
                f.Controls.Add(no);
                f.CancelButton = no;
                if (Theme.Dark) Theme.Apply(f, true);
                return f.ShowDialog(this) == DialogResult.OK ? chosen : -1;
            }
        }

        static string Slug(string s)
        {
            var sb = new StringBuilder();
            foreach (char ch in (s ?? "").ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(ch) && ch < 128) sb.Append(ch);
                else if (sb.Length > 0 && sb[sb.Length - 1] != '-') sb.Append('-');
            }
            string r = sb.ToString().Trim('-');
            if (r.Length > 30) r = r.Substring(0, 30).Trim('-');
            return r.Length > 0 ? r : "modpack";
        }

        // ------------------------------------------------------------ importa modpack

        void ImportModpack()
        {
            if (busy) { Msg("Aspetta che finisca l'operazione in corso."); return; }
            int src = ChooseOne("Importa modpack", "Da dove arriva il modpack?\nIl programma installa il loader giusto, le mod per il server e le configurazioni.",
                new[]
                {
                    "Cerca su Modrinth  (tutto automatico)",
                    "File .mrpack o .zip  (Modrinth, CurseForge, \"Server Pack\" di CurseForge)",
                    "Cartella del modpack nell'app CurseForge  (usa le mod già scaricate)"
                });
            if (src < 0) return;
            Func<ModpackImporter, string> fetch;
            if (src == 0)
            {
                var v = PickModrinthModpack();
                if (v == null) return;
                fetch = imp => imp.DownloadMrpack(v);
            }
            else if (src == 1)
            {
                string file;
                using (var d = new OpenFileDialog())
                {
                    d.Title = "Scegli il modpack";
                    d.Filter = "Modpack (*.mrpack;*.zip)|*.mrpack;*.zip|Tutti i file|*.*";
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    file = d.FileName;
                }
                fetch = imp => file;
            }
            else
            {
                string folder;
                using (var d = new FolderBrowserDialog())
                {
                    d.Description = "Scegli la cartella del modpack nell'app CurseForge\n(di solito: Documenti\\curseforge\\minecraft\\Instances\\<nome del modpack>)";
                    string guess = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "curseforge", "minecraft", "Instances");
                    if (Directory.Exists(guess)) d.SelectedPath = guess;
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    folder = d.SelectedPath;
                }
                fetch = imp => folder;
            }

            tabs.SelectedIndex = 1;
            SetBusy(true, "Preparo il modpack...");
            var importer = NewImporter();
            Task.Run(() =>
            {
                string path = null, err = null;
                ModpackPlan plan = null;
                try
                {
                    path = fetch(importer);
                    plan = ModpackImporter.Inspect(path);
                }
                catch (Exception ex) { err = ex.Message; }
                UI(() =>
                {
                    SetBusy(false, "");
                    if (err != null) { Msg("Non riesco a leggere il modpack:\n" + err); return; }
                    if (plan.Error != null) { Msg(plan.Error); return; }
                    if (string.IsNullOrEmpty(plan.Mc))
                    {
                        plan.Mc = Prompt("Versione di Minecraft", "Non trovo la versione di Minecraft del modpack (" + plan.Type + ").\nScrivila tu (es. 1.20.1):", "");
                        if (string.IsNullOrEmpty(plan.Mc)) return;
                    }
                    string what = plan.Name + "\n" + plan.KindLabel + "  —  " + plan.Type + " " + (plan.LoaderVersion ?? "(versione consigliata)") +
                                  "  per Minecraft " + plan.Mc;
                    bool newServer = cfg.Installed;
                    if (!Ask("Ho trovato:\n\n" + what + "\n\n" + (newServer
                            ? "Lo installo come NUOVO server (quello attuale non viene toccato)?"
                            : "Lo installo in \"" + cfg.DisplayName + "\"?"))) return;
                    StartModpackInstall(importer, path, plan, newServer);
                });
            });
        }

        /// <summary>Copia un mondo esistente nel server scelto (cartella level-name). Il mondo di prima viene solo rinominato.</summary>
        void ImportWorld()
        {
            if (busy) { Msg("Aspetta che finisca l'operazione in corso."); return; }
            var sl = cur;
            var c = sl.Cfg;
            if (!c.Installed) { Msg("Prima installa il server (qui sopra), poi importa il mondo. Non serve avviarlo."); return; }
            if (sl.IsActive) { Msg("Prima ferma \"" + c.DisplayName + "\" (scheda 2. Console)."); return; }
            string chosen;
            using (var d = new FolderBrowserDialog())
            {
                d.Description = "Scegli la cartella del mondo (quella che contiene il file level.dat).\n" +
                                "Single player: %APPDATA%\\.minecraft\\saves\\NomeMondo";
                string saves = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft", "saves");
                if (Directory.Exists(saves)) d.SelectedPath = saves;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                chosen = d.SelectedPath;
            }
            string folder = WorldImport.FindWorldFolder(chosen);
            if (folder == null) { Msg("In questa cartella non c'è un mondo (manca il file level.dat):\n" + chosen); return; }
            var w = WorldImport.Read(folder);
            string server = c.McVersion ?? "";
            int? cmp = WorldImport.Compare(w.Version, server);
            if (cmp == 1)
            {
                Msg("Il mondo \"" + w.Name + "\" è della versione " + w.Version + ", il server è " + c.ServerType + " " + server + ".\n\n" +
                    "Non lo importo: un mondo aperto con una versione PIÙ VECCHIA si può rovinare.\n" +
                    "Installa il server alla versione " + w.Version + " (o più nuova) e riprova.");
                return;
            }
            bool modded = c.ServerType == "Forge" || c.ServerType == "NeoForge" || c.ServerType == "Fabric";
            var sb = new StringBuilder();
            sb.AppendLine("Mondo: " + w.Name + (w.Version.Length > 0 ? "  (Minecraft " + w.Version + ")" : ""));
            sb.AppendLine("Server: " + c.DisplayName + "  (" + c.ServerType + " " + server + ")");
            sb.AppendLine();
            if (cmp == -1) sb.AppendLine("• Il mondo è di una versione più vecchia: al primo avvio verrà aggiornato (non si potrà più riaprire con la " + w.Version + ").");
            if (cmp == null && w.Version.Length > 0) sb.AppendLine("• Non riesco a confrontare le versioni (" + w.Version + " / " + server + "): assicurati che il server non sia più vecchio del mondo.");
            if (w.Forge && c.ServerType != "Forge" && c.ServerType != "NeoForge")
                sb.AppendLine("• Il mondo è stato creato con Forge/NeoForge: senza le stesse mod i blocchi delle mod spariscono.");
            else if (modded) sb.AppendLine("• Se il mondo usava delle mod, sul server servono le stesse mod.");
            string level = Props.Get(c.ServerDir, "level-name");
            if (string.IsNullOrEmpty(level)) level = "world";
            if (Directory.Exists(Path.Combine(c.ServerDir, level)))
                sb.AppendLine("• Il mondo che c'è adesso nel server non viene cancellato: lo rinomino in \"" + level + "-vecchio-…\".");
            sb.AppendLine("• Il mondo originale non viene toccato: ne faccio una copia.");
            sb.AppendLine();
            sb.Append("Procedo?");
            if (!Ask(sb.ToString())) return;
            SetBusy(true, "Copio il mondo...");
            string dir = c.ServerDir;
            bool paper = c.ServerType == "Paper";
            Task.Run(() =>
            {
                string err = null;
                try { WorldImport.Install(w, dir, level, paper, s => UI(() => { AppendInstallLog(s); sl.Add("[Mondo] " + s); })); }
                catch (Exception ex) { err = ex.Message; }
                UI(() =>
                {
                    SetBusy(false, err == null ? "Fatto!" : "Errore");
                    if (err != null) { Msg("Mondo non importato:\n\n" + err); return; }
                    Msg("Mondo \"" + w.Name + "\" importato in \"" + c.DisplayName + "\".\n\nVai nella scheda 2. Console e premi Avvia." +
                        (cmp == -1 ? "\nIl primo avvio è più lento perché aggiorna il mondo." : ""));
                });
            });
        }

        ModpackImporter NewImporter()
        {
            var imp = new ModpackImporter();
            imp.Log = s => UI(() => AppendInstallLog(s));
            imp.Progress = pc => UI(() =>
            {
                if (pc < 0) progress.Style = ProgressBarStyle.Marquee;
                else { progress.Style = ProgressBarStyle.Blocks; progress.Value = Math.Max(0, Math.Min(100, pc)); }
            });
            return imp;
        }

        void StartModpackInstall(ModpackImporter importer, string path, ModpackPlan plan, bool newServer)
        {
            ServerSlot target = cur;
            if (newServer)
            {
                var c = gcfg.AddServer(plan.Name);
                c.Save();
                target = AddSlot(c);
                RebuildCombo();
                SwitchTo(target);
            }
            else if (string.IsNullOrEmpty(cfg.Name)) { cfg.Name = plan.Name; cfg.Save(); }
            string dir = ServerTools.DefaultDir(Slug(plan.Name), gcfg.Servers, target.Cfg);
            tabs.SelectedIndex = 1;
            SetBusy(true, "Installo il modpack...");
            AppendInstallLog("=== Importo il modpack " + plan.Name + " (" + plan.Type + " " + plan.Mc + ") in " + dir + " ===");
            var inst = new Installer();
            inst.Log = importer.Log;
            inst.Progress = importer.Progress;
            Task.Run(() =>
            {
                string err = null;
                List<ModInfo> client = new List<ModInfo>();
                try
                {
                    importer.Install(path, plan, target.Cfg, dir, inst);
                    if (plan.Kind != "mrpack")   // Modrinth separa già client e server; per CurseForge controllo io
                    {
                        UI(() => AppendInstallLog("Controllo quali mod servono solo al gioco (client)..."));
                        client = ModCheck.Scan(Path.Combine(dir, "mods"), true, s => UI(() => AppendInstallLog("  " + s))).Where(m => m.ClientOnly).ToList();
                    }
                }
                catch (Exception ex) { err = ex.Message; }
                UI(() =>
                {
                    SetBusy(false, err == null ? "Fatto!" : "Errore");
                    if (err != null)
                    {
                        AppendInstallLog("ERRORE: " + err);
                        Msg("Importazione non completata:\n\n" + err);
                        RefreshAll();
                        RefreshServerList();
                        return;
                    }
                    var c = target.Cfg;
                    int moved = 0;
                    if (client.Count > 0)
                    {
                        var pick = ChooseItems("Mod solo per il gioco", ClientText(client, -1),
                            client.Select(m => m.Label).ToList(), i => client[i].Sure, "Sposta le selezionate");
                        if (pick != null) moved = ModCheck.Disable(c.ServerDir, pick.Select(i => client[i].File));
                    }
                    string portNote = EnsureUniquePort(target);
                    int mods = Optimizer.CountMods(c);
                    string ramNote = null;
                    if (mods >= 50 && c.RamGB < 6)
                    {
                        c.RamGB = mods >= 150 ? 8 : 6;
                        c.Save();
                        ramNote = "RAM del server impostata a " + c.RamGB + " GB (con " + mods + " mod sotto i 6 GB non parte). Puoi cambiarla nella scheda 3.";
                    }
                    var sb = new StringBuilder();
                    sb.AppendLine("Modpack importato: " + plan.Name + "  (" + plan.Type + " " + plan.Mc + ", " + mods + " mod).");
                    if (importer.SkippedClientFiles > 0) sb.AppendLine("Saltati " + importer.SkippedClientFiles + " file che servono solo al gioco.");
                    if (moved > 0) sb.AppendLine("Spostate " + moved + " mod solo client in \"" + ModCheck.DisabledFolder + "\".");
                    if (portNote != null) sb.AppendLine(portNote);
                    if (ramNote != null) sb.AppendLine(ramNote);
                    if (importer.ManualDownloads.Count > 0)
                    {
                        string listFile = Path.Combine(c.ServerDir, "mod-da-scaricare-a-mano.txt");
                        try { File.WriteAllLines(listFile, importer.ManualDownloads); } catch { }
                        sb.AppendLine();
                        sb.AppendLine(importer.ManualDownloads.Count + " mod NON scaricate da CurseForge nemmeno riprovando (lo vieta l'autore o CurseForge ha rifiutato).");
                        sb.AppendLine("ATTENZIONE: senza queste il server potrebbe non partire.");
                        sb.AppendLine("Scaricale dal sito e mettile nella cartella mods: l'elenco è in " + listFile + ".");
                        sb.AppendLine("In alternativa usa il \"Server Pack\" del modpack o la cartella dell'app CurseForge.");
                    }
                    sb.AppendLine();
                    sb.AppendLine("Consiglio: scheda 3 → \"Ottimizza automaticamente\" (profilo Modpack pesante), poi accendi il server.");
                    AppendInstallLog("=== Modpack pronto ===");
                    RefreshAll();
                    RefreshServerList();
                    SyncCombo();
                    Msg(sb.ToString());
                    OfferTickOptimizer(c);
                });
            });
        }

        ModpackVersion PickModrinthModpack()
        {
            using (var f = new Form())
            {
                f.Text = "Cerca modpack su Modrinth";
                f.StartPosition = FormStartPosition.CenterParent;
                f.MinimizeBox = false;
                f.ShowInTaskbar = false;
                f.Font = Font;
                f.ClientSize = new Size(820, 520);
                f.MinimumSize = new Size(600, 400);
                var q = new TextBox();
                q.SetBounds(12, 12, 560, 24);
                q.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
                var bSearch = new Button();
                bSearch.Text = "Cerca";
                bSearch.SetBounds(580, 10, 100, 28);
                bSearch.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                var lv = new ListView();
                lv.View = View.Details;
                lv.FullRowSelect = true;
                lv.MultiSelect = false;
                lv.HideSelection = false;
                lv.Columns.Add("Modpack", 220);
                lv.Columns.Add("Download", 90);
                lv.Columns.Add("Descrizione", 470);
                lv.SetBounds(12, 46, 796, 300);
                lv.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
                var lVer = new Label();
                lVer.Text = "Versione del modpack:";
                lVer.AutoSize = true;
                lVer.Location = new Point(12, 360);
                lVer.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
                var cbVer = new ComboBox();
                cbVer.DropDownStyle = ComboBoxStyle.DropDownList;
                cbVer.SetBounds(150, 356, 658, 24);
                cbVer.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
                var status = new Label();
                status.AutoSize = true;
                status.Location = new Point(12, 392);
                status.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
                var ok = new Button();
                ok.Text = "Installa questo modpack";
                ok.SetBounds(530, 480, 180, 30);
                ok.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
                ok.Enabled = false;
                var no = new Button();
                no.Text = "Annulla";
                no.DialogResult = DialogResult.Cancel;
                no.SetBounds(716, 480, 92, 30);
                no.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
                f.Controls.AddRange(new Control[] { q, bSearch, lv, lVer, cbVer, status, ok, no });
                f.CancelButton = no;
                f.AcceptButton = bSearch;

                List<ModpackVersion> vers = null;
                ModpackVersion result = null;
                Action search = () =>
                {
                    status.Text = "Cerco...";
                    string text = q.Text.Trim();
                    Task.Run(() =>
                    {
                        List<ModpackHit> hits = null;
                        string e2 = null;
                        try { hits = ModpackImporter.SearchModrinth(text); } catch (Exception ex) { e2 = ex.Message; }
                        if (f.IsDisposed) return;
                        f.BeginInvoke((Action)(() =>
                        {
                            lv.Items.Clear();
                            if (e2 != null) { status.Text = "Errore: " + e2; return; }
                            foreach (var h in hits)
                            {
                                var it = new ListViewItem(new[] { h.Title, h.Downloads.ToString("N0"), h.Description });
                                it.Tag = h;
                                lv.Items.Add(it);
                            }
                            status.Text = hits.Count + " modpack trovati. Selezionane uno.";
                        }));
                    });
                };
                bSearch.Click += (s, e) => search();
                lv.SelectedIndexChanged += (s, e) =>
                {
                    if (lv.SelectedItems.Count == 0) return;
                    var h = (ModpackHit)lv.SelectedItems[0].Tag;
                    cbVer.Items.Clear();
                    ok.Enabled = false;
                    status.Text = "Leggo le versioni di " + h.Title + "...";
                    Task.Run(() =>
                    {
                        List<ModpackVersion> v = null;
                        string e2 = null;
                        try { v = ModpackImporter.ModrinthVersions(h.Id); } catch (Exception ex) { e2 = ex.Message; }
                        if (f.IsDisposed) return;
                        f.BeginInvoke((Action)(() =>
                        {
                            if (e2 != null) { status.Text = "Errore: " + e2; return; }
                            vers = v;
                            foreach (var x in v) cbVer.Items.Add(x.Label);
                            if (cbVer.Items.Count > 0) { cbVer.SelectedIndex = 0; ok.Enabled = true; }
                            status.Text = v.Count == 0 ? "Nessuna versione per Fabric/Forge/NeoForge." : "La prima versione è la più recente.";
                        }));
                    });
                };
                ok.Click += (s, e) =>
                {
                    if (vers == null || cbVer.SelectedIndex < 0) return;
                    result = vers[cbVer.SelectedIndex];
                    f.DialogResult = DialogResult.OK;
                };
                if (Theme.Dark) Theme.Apply(f, true);
                f.Shown += (s, e) => search();
                return f.ShowDialog(this) == DialogResult.OK ? result : null;
            }
        }

        // ------------------------------------------------------------ mod solo client

        void CheckClientMods()
        {
            if (!cfg.Installed || cfg.ServerType == "Vanilla" || cfg.ServerType == "Paper")
            {
                Msg("Il controllo serve per i server con mod (Fabric, Forge, NeoForge).");
                return;
            }
            if (server.IsRunning && !Ask("Il server è acceso: le mod spostate verranno tolte al prossimo riavvio. Continuare?")) return;
            string mods = Path.Combine(cfg.ServerDir, "mods");
            var sl = cur;
            lblAddon.Text = "Controllo le mod (metadati e Modrinth)...";
            Task.Run(() =>
            {
                List<ModInfo> all = null;
                string err = null;
                try { all = ModCheck.Scan(mods, true, s => sl.Add("[Mod] " + s)); }
                catch (Exception ex) { err = ex.Message; }
                UI(() =>
                {
                    RefreshMods();
                    if (err != null) { Msg("Controllo non riuscito: " + err); return; }
                    var client = all.Where(m => m.ClientOnly).ToList();
                    int unknown = all.Count(m => !m.ClientOnly && !m.ServerOk);
                    if (client.Count == 0)
                    {
                        Msg("Nessuna mod solo client trovata (" + all.Count + " mod controllate)." +
                            (unknown > 0 ? "\n\n" + unknown + " mod non si possono verificare (non sono su Modrinth e non lo dichiarano). " +
                                           "Se il server crasha all'avvio per colpa di una di queste, te lo dico io e ti propongo di toglierla." : ""));
                        return;
                    }
                    foreach (var m in all.Where(x => x.Note.Length > 0)) sl.Add("[Mod] " + (m.Name.Length > 0 ? m.Name : m.File) + ": " + m.Note);
                    var pick = ChooseItems("Mod solo per il gioco", ClientText(client, all.Count),
                        client.Select(m => m.Label).ToList(), i => client[i].Sure, "Sposta le selezionate");
                    if (pick == null || pick.Count == 0) return;
                    int n = ModCheck.Disable(cfg.ServerDir, pick.Select(i => client[i].File));
                    sl.Add("[Mod] Spostate " + n + " mod solo client in " + ModCheck.DisabledFolder + ".");
                    RefreshMods();
                    Msg("Spostate " + n + " mod." + (server.IsRunning ? "\nRiavvia il server per applicare." : ""));
                });
            });
        }

        void ShowDisabledMods()
        {
            if (!cfg.Installed) return;
            var files = ModCheck.DisabledFiles(cfg.ServerDir);
            if (files.Length == 0) { Msg("Non ci sono mod disattivate."); return; }
            var pick = ChooseItems("Mod disattivate", "Mod spostate in \"" + ModCheck.DisabledFolder + "\". Spunta quelle da rimettere nel server.",
                files, false, "Rimetti le selezionate");
            if (pick == null || pick.Count == 0) return;
            int n = ModCheck.Enable(cfg.ServerDir, pick.Select(i => files[i]));
            RefreshMods();
            Msg("Rimesse " + n + " mod." + (server.IsRunning ? "\nRiavvia il server per applicare." : ""));
        }

        /// <summary>Dopo un crash all'avvio: se la colpa è di mod solo client, propone di toglierle e riaccende.</summary>
        void CheckCrashForClientMods(ServerSlot sl)
        {
            var c = sl.Cfg;
            if (c.ServerType == "Vanilla" || c.ServerType == "Paper") return;
            var lines = sl.RecentLines(600);
            Task.Run(() =>
            {
                List<string> sus;
                try { sus = ModCheck.SuspectsFromCrash(lines, c.ServerDir); } catch { return; }
                if (sus.Count == 0) return;
                sl.Proc.StopRequested = true;   // niente riavvio automatico: prima chiedo
                UI(() =>
                {
                    sl.Add("[Mod] Il server si è chiuso per colpa di mod solo client: " + string.Join(", ", sus));
                    if (!Ask("\"" + c.DisplayName + "\" si è chiuso all'avvio: il log dice che queste mod funzionano solo nel gioco (client):\n\n• " +
                             string.Join("\n• ", sus) + "\n\nLe sposto in \"" + ModCheck.DisabledFolder + "\" e riaccendo il server?")) return;
                    ModCheck.Disable(c.ServerDir, sus);
                    if (sl == cur) RefreshMods();
                    StartSlot(sl, false);
                });
            });
        }

        /// <summary>
        /// Il server non parte perché mancano mod richieste da altre: se sono in mods-disattivate propongo di rimetterle,
        /// altrimenti spiego dove prenderle.
        /// </summary>
        void OfferMissingMods(ServerSlot sl, List<string> ids)
        {
            var c = sl.Cfg;
            var back = new List<string>();
            try
            {
                foreach (var f in ModCheck.DisabledFiles(c.ServerDir))
                {
                    string jar = Path.Combine(c.ServerDir, ModCheck.DisabledFolder, f);
                    string id = "";
                    try { id = ModCheck.Read(jar).Id; } catch { }
                    if (ids.Any(x => x.Equals(id, StringComparison.OrdinalIgnoreCase))) back.Add(f);
                }
            }
            catch { }
            if (back.Count > 0)
            {
                if (Ask("\"" + c.DisplayName + "\" non parte perché mancano delle mod che servono ad altre.\n\n" +
                        "Queste sono in \"" + ModCheck.DisabledFolder + "\" (spostate prima):\n• " + string.Join("\n• ", back) +
                        "\n\nLe rimetto nel server e lo riaccendo?"))
                {
                    ModCheck.Enable(c.ServerDir, back);
                    if (sl == cur) RefreshMods();
                    StartSlot(sl, false);
                    return;
                }
            }
            string manual = Path.Combine(c.ServerDir, "mod-da-scaricare-a-mano.txt");
            Msg("\"" + c.DisplayName + "\" non parte perché nella cartella mods del server mancano queste mod (servono ad altre mod):\n\n• " +
                string.Join("\n• ", ids) + "\n\n" +
                "Come rimediare:\n" +
                "1. Sul PC dove giochi, nell'app CurseForge apri il modpack, clicca i tre puntini e \"Apri cartella\".\n" +
                "2. Copia i file .jar di queste mod dalla cartella \"mods\" alla cartella \"mods\" del server (scheda 3, \"Apri cartella server\").\n" +
                "   Oppure copia tutta la cartella mods: il programma poi toglie da solo quelle solo client.\n" +
                "3. Riaccendi il server." +
                (File.Exists(manual) ? "\n\nNella cartella del server c'è anche \"mod-da-scaricare-a-mano.txt\": sono le mod che CurseForge non ha lasciato scaricare in automatico." : ""));
        }

        // ------------------------------------------------------------ spark

        void FindLag()
        {
            var sl = cur;
            var c = sl.Cfg;
            if (!c.Installed || c.ServerType == "Vanilla") { Msg("spark si usa con Paper, Fabric, Forge o NeoForge."); return; }
            if (!sl.Proc.IsRunning) { Msg("Accendi prima il server e fai entrare qualcuno: spark osserva il server mentre si gioca."); return; }
            bool builtIn = c.ServerType == "Paper" && new VersionComparer().Compare(c.McVersion, "1.21") >= 0;
            if (!builtIn && !HasAddon("spark"))
            {
                if (!Ask("Serve spark (gratuito, molto usato). Lo installo adesso?\nPoi il server va riavviato una volta.")) return;
                string t = c.ServerType, v = c.McVersion, dir = c.ServerDir;
                sl.Add("[spark] Installo spark...");
                Task.Run(() =>
                {
                    string err = null;
                    bool ok = false;
                    try
                    {
                        var inst = new Installer();
                        inst.Log = s => sl.Add("[spark] " + s);
                        ok = inst.InstallFromModrinth("spark", t, v, dir, null);
                    }
                    catch (Exception ex) { err = ex.Message; }
                    UI(() =>
                    {
                        RefreshMods();
                        if (!ok) { Msg("spark non installato" + (err != null ? ": " + err : " (nessuna versione per " + t + " " + v + ").")); return; }
                        if (Ask("spark installato. Riavvio il server adesso? Poi premi di nuovo \"Trova cosa fa lag\".")) RestartSlot(sl);
                    });
                });
                return;
            }
            Msg("Per 60 secondi spark osserva il server: intanto giocate normalmente (meglio se nel momento in cui c'è lag).\n\n" +
                "Alla fine ti do un link con la classifica di cosa pesa di più.");
            var rx = new Regex(@"https://spark\.lucko\.me/[A-Za-z0-9]+");
            bool done = false;
            Action<string> h = null;
            h = line =>
            {
                var m = rx.Match(line);
                if (!m.Success || done) return;
                done = true;
                sl.Proc.Output -= h;
                string url = m.Value;
                UI(() =>
                {
                    sl.Add("[spark] Risultato: " + url);
                    try { Clipboard.SetText(url); } catch { }
                    if (Ask("spark ha finito! Il risultato è qui (link già copiato):\n\n" + url +
                            "\n\nIn alto trovi le mod/plugin che pesano di più. Apro il link?"))
                        try { Process.Start(url); } catch { }
                });
            };
            sl.Proc.Output += h;
            sl.Proc.SendCommand("spark profiler start --timeout 60");
            sl.Add("> spark profiler start --timeout 60");
            Task.Run(() =>
            {
                System.Threading.Thread.Sleep(240000);
                if (done) return;
                done = true;
                sl.Proc.Output -= h;
                UI(() => sl.Add("[spark] Nessun risultato dopo 4 minuti: controlla la console (serve internet per caricare il risultato)."));
            });
        }

        // ------------------------------------------------------------ ottimizza

        void OptimizeDialog()
        {
            if (!cfg.Installed) { Msg("Prima installa il server."); return; }
            int cpus = Environment.ProcessorCount, ram = ServerTools.TotalRamGB(), mods = Optimizer.CountMods(cfg);
            string rec = Optimizer.Recommend(cfg, cpus);
            int recIdx = Array.IndexOf(Optimizer.Keys, rec);
            var labels = Optimizer.Labels.Select((l, i) => l + (i == recIdx ? "    ← consigliato per questo PC" : "")).ToArray();
            int pick = ChooseOne("Ottimizza automaticamente",
                "PC: " + cpus + " thread, " + (ram > 0 ? ram + " GB di RAM" : "RAM ?") + "   ·   server: " + cfg.ServerType + " " + cfg.McVersion +
                (mods > 0 ? ", " + mods + " mod" : "") + "\nScegli il profilo (prima salvo una copia delle impostazioni attuali):", labels);
            if (pick < 0) return;
            string summary;
            try { summary = Optimizer.Apply(cfg, Optimizer.Keys[pick]); }
            catch (Exception ex) { Msg("Non applicato: " + ex.Message); return; }
            LoadProps();
            numIdle.Value = Math.Max(numIdle.Minimum, Math.Min(numIdle.Maximum, cfg.IdleMinutes));
            ApplyWakeTexts(cur);
            personalizeLoaded = false;
            Log("[Ottimizza] " + summary.Replace("\r\n", " ").Replace("\n", " "));
            if (server.IsRunning)
            {
                if (Ask(summary + "\nPer applicarle bisogna riavviare il server. Lo riavvio adesso?")) RestartServer();
            }
            else Msg(summary + "\nValgono dalla prossima accensione.");
        }

        void RestoreOptimize()
        {
            if (!cfg.Installed) return;
            if (!Optimizer.HasBackup(cfg)) { Msg("Non c'è niente da ripristinare (\"Ottimizza\" non è ancora stato usato su questo server)."); return; }
            if (!Ask("Rimetto le impostazioni com'erano prima della prima ottimizzazione?")) return;
            int n = Optimizer.Restore(cfg);
            LoadProps();
            Msg("Ripristinati " + n + " file." + (server.IsRunning ? "\nRiavvia il server per applicare." : ""));
        }

        /// <summary>Etichetta che va a capo entro maxWidth (si aggiorna quando cambia la larghezza della finestra).</summary>
        static Label LblW(Control p, string text, int x, int y, int maxWidth)
        {
            var l = Lbl(p, text, x, y);
            l.MaximumSize = new Size(Math.Max(100, maxWidth), 0);
            return l;
        }

        // ================================================================== 5. AUTOMATICO (backup, riavvii, pausa)

        void BuildAutoTab()
        {
            var p = NewTab("5. Backup, riavvii e pausa");
            p.AutoScroll = true;

            var g1 = new GroupBox();
            g1.Text = "Riavvii";
            Put(p, g1, 12, 10, 800, 84);
            chkRestart = Chk(g1, "Riavvio programmato ogni giorno alle", 15, 24, cfg.DailyRestart);
            dtRestart = Put(g1, TimePicker(TimeOf(cfg.RestartTime)), 265, 22, 70, 0);
            var lr = Lbl(g1, "i giocatori vengono avvisati 5 minuti prima; libera la RAM", 345, 24);
            lr.ForeColor = Color.DimGray;
            chkAutoRestart = Chk(g1, "Riavvia da solo se crasha", 15, 54, cfg.AutoRestart);
            chkAutoRestart.CheckedChanged += (s, e) => { if (loadingServer) return; cfg.AutoRestart = chkAutoRestart.Checked; cfg.Save(); };

            var g2 = new GroupBox();
            g2.Text = "Pausa automatica quando il server è vuoto";
            Put(p, g2, 12, 102, 800, 140);
            chkIdle = Chk(g2, "Metti in pausa il server quando è vuoto da", 15, 24, cfg.IdleSleep);
            numIdle = new NumericUpDown();
            numIdle.Minimum = 1;
            numIdle.Maximum = 240;
            numIdle.Value = Math.Max(1, Math.Min(240, cfg.IdleMinutes));
            Put(g2, numIdle, 300, 24, 55, 0);
            Lbl(g2, "minuti", 360, 24);
            lblIdle = LblW(g2, "Chi prova a entrare lo riaccende da solo (circa un minuto). I testi si cambiano nella scheda 7. Personalizza, " +
                               "il piano energetico nella scheda 8. PC e programma.", 15, 106, 770);
            chkAutoJoin = Chk(g2, "Fai entrare da solo chi lo riaccende, appena il server è pronto (resta su \"Accesso in corso...\")", 15, 78, cfg.AutoJoin);
            chkAutoJoin.AutoSize = true;
            chkAutoJoin.CheckedChanged += (s, e) => { if (loadingServer) return; cfg.AutoJoin = chkAutoJoin.Checked; cfg.Save(); };
            chkBackupPause = Chk(g2, "Fai un backup del mondo ogni volta che il server va in pausa", 15, 52, cfg.BackupOnPause);
            chkBackupPause.AutoSize = true;
            var lbp = Lbl(g2, "a server già spento: nessun lag", 400, 54);
            lbp.ForeColor = Color.DimGray;
            chkBackupPause.CheckedChanged += (s, e) => { if (loadingServer) return; cfg.BackupOnPause = chkBackupPause.Checked; cfg.Save(); };
            lblIdle.ForeColor = Color.DimGray;
            chkIdle.CheckedChanged += (s, e) =>
            {
                if (loadingServer) return;
                cfg.IdleSleep = chkIdle.Checked;
                cfg.Save();
                cur.EmptySince = DateTime.MinValue;
                if (!cfg.IdleSleep && cur.Sleeping) StopServer();
            };
            numIdle.ValueChanged += (s, e) => { if (loadingServer) return; cfg.IdleMinutes = (int)numIdle.Value; cfg.Save(); };

            var gA = new GroupBox();
            gA.Text = "Tutti i server insieme  (vale per ogni server dell'elenco, anche se è acceso)";
            Put(p, gA, 12, 250, 800, 214);
            var lAll = Lbl(gA, "", 15, 190);
            lAll.ForeColor = Color.DimGray;
            Action showAll = null;
            // una casella di orari per ogni giorno: più orari separati da virgola, vuota = quel giorno no
            Func<int, Func<string>, Action<string>, TextBox[]> week = (y, get, set) =>
            {
                var boxes = new TextBox[7];
                for (int i = 0; i < 7; i++)
                {
                    int d = i;
                    var l = Lbl(gA, DayFull[i], 15 + i * 110, y);
                    l.ForeColor = Color.DimGray;
                    var t = Put(gA, new TextBox(), 15 + i * 110, y + 18, 102, 0);
                    t.Text = GlobalConfig.DayTimes(get(), i);
                    boxes[i] = t;
                    t.Leave += (s, e) =>
                    {
                        var times = ParseTimes(t.Text);
                        t.Text = string.Join(", ", times);
                        set(GlobalConfig.SetDay(get(), d, t.Text));
                        gcfg.Save();
                        showAll();
                    };
                    t.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; gA.Focus(); } };
                }
                return boxes;
            };
            Action<TextBox[], Func<string>, Action<string>> copyMonday = (boxes, get, set) =>
            {
                string t = string.Join(", ", ParseTimes(boxes[0].Text));
                for (int i = 0; i < 7; i++) { boxes[i].Text = t; set(GlobalConfig.SetDay(get(), i, t)); }
                gcfg.Save();
                showAll();
            };

            var chkSaveAll = Chk(gA, "Salva il mondo di tutti i server accesi (veloce, senza copia)", 15, 24, gcfg.SaveAllEnabled);
            chkSaveAll.AutoSize = true;
            var saveBoxes = week(48, () => gcfg.SaveAllWeek, v => gcfg.SaveAllWeek = v);
            Btn(gA, "Copia il lunedì su tutti", 615, 20, 170, (s, e) => copyMonday(saveBoxes, () => gcfg.SaveAllWeek, v => gcfg.SaveAllWeek = v));

            var chkBackupAll = Chk(gA, "Backup di tutti i server (accesi, in pausa o spenti, uno alla volta)", 15, 104, gcfg.BackupAllEnabled);
            chkBackupAll.AutoSize = true;
            var backupBoxes = week(128, () => gcfg.BackupAllWeek, v => gcfg.BackupAllWeek = v);
            Btn(gA, "Copia il lunedì su tutti", 615, 100, 170, (s, e) => copyMonday(backupBoxes, () => gcfg.BackupAllWeek, v => gcfg.BackupAllWeek = v));
            var hint = Lbl(gA, "In ogni giorno scrivi uno o più orari separati da virgola (es. 08:00, 20:00). Casella vuota = quel giorno niente.", 15, 172);
            hint.ForeColor = Color.DimGray;

            showAll = () =>
            {
                lAll.Text = (gcfg.SaveAllEnabled ? "Salvataggio: " + WeekText(gcfg.SaveAllWeek) + ".   " : "") +
                            (gcfg.BackupAllEnabled ? "Backup: " + WeekText(gcfg.BackupAllWeek) + "." : "");
            };
            showAll();
            chkSaveAll.CheckedChanged += (s, e) => { gcfg.SaveAllEnabled = chkSaveAll.Checked; gcfg.Save(); showAll(); };
            chkBackupAll.CheckedChanged += (s, e) => { gcfg.BackupAllEnabled = chkBackupAll.Checked; gcfg.Save(); showAll(); };

            var g3 = new GroupBox();
            g3.Text = "Backup del mondo  (solo il server scelto in alto)";
            Put(p, g3, 12, 472, 800, 300);
            chkBackup = Chk(g3, "Backup automatico ogni giorno alle", 15, 24, cfg.BackupEnabled);
            dtBackup = Put(g3, TimePicker(TimeOf(cfg.BackupTime)), 265, 22, 70, 0);
            Lbl(g3, "conserva gli ultimi", 345, 24);
            numKeep = new NumericUpDown();
            numKeep.Minimum = 1;
            numKeep.Maximum = 60;
            numKeep.Value = Math.Max(1, Math.Min(60, cfg.BackupKeep));
            Put(g3, numKeep, 460, 24, 55, 0);
            Lbl(g3, "backup", 522, 24);
            Btn(g3, "Fai un backup adesso", 15, 56, 170, (s, e) => RunBackup(false));
            Btn(g3, "Ripristina selezionato", 191, 56, 170, (s, e) => RestoreBackup());
            Btn(g3, "Apri cartella backup", 367, 56, 160, (s, e) => OpenFolder(cfg.BackupDir));
            lbBackups = new ListBox();
            lbBackups.IntegralHeight = false;
            Put(g3, lbBackups, 15, 94, 770, 190);

            EventHandler save = (s, e) =>
            {
                if (loadingServer) return;
                cfg.BackupEnabled = chkBackup.Checked;
                cfg.BackupTime = dtBackup.Value.ToString("HH:mm");
                cfg.BackupKeep = (int)numKeep.Value;
                cfg.DailyRestart = chkRestart.Checked;
                cfg.RestartTime = dtRestart.Value.ToString("HH:mm");
                cfg.Save();
            };
            chkBackup.CheckedChanged += save;
            dtBackup.ValueChanged += save;
            numKeep.ValueChanged += save;
            chkRestart.CheckedChanged += save;
            dtRestart.ValueChanged += save;

            RegisterLayout(p, () =>
            {
                int w = p.ClientSize.Width, h = p.ClientSize.Height;
                if (w < 300 || h < 300) return;
                g1.Width = w - 24; g2.Width = w - 24; g3.Width = w - 24; gA.Width = w - 24;
                lblIdle.MaximumSize = new Size(Math.Max(200, g2.Width - 30), 0);
                g3.Height = Math.Max(180, h - 472 - 12);
                lbBackups.Size = new Size(g3.Width - 30, g3.Height - 94 - 14);
            });
        }

        // ================================================================== 6. GIOCATORI (playit, in casa, whitelist)

        void BuildPlayersTab()
        {
            var p = NewTab("6. Giocatori");
            p.AutoScroll = true;
            playit.Log = s => Log("[playit] " + s);

            var g1 = new GroupBox();
            g1.Text = "Da fuori casa (internet)  —  playit.gg: gratis, senza toccare il router";
            Put(p, g1, 12, 10, 800, 250);
            Lbl(g1, "Premi il pulsante e il programma prepara tutto da solo.\n" +
                    "Solo la prima volta si apre il browser: accedi a playit.gg (o crea un account gratuito) e premi Approva.", 15, 22);
            btnPlayit = Btn(g1, "Attiva accesso da internet", 15, 62, 260, (s, e) => PlayitSetup());
            btnPlayit.Height = 36;
            btnPlayit.Font = new Font(Font, FontStyle.Bold);
            btnPlayitStop = Btn(g1, "Disattiva", 285, 66, 110, (s, e) => PlayitDisable());
            Btn(g1, "Scollega account playit", 405, 66, 180, (s, e) => PlayitReset());
            lblRegion = Lbl(g1, "Regione:", 600, 70);
            cbRegion = new ComboBox();
            cbRegion.DropDownStyle = ComboBoxStyle.DropDownList;
            cbRegion.Items.AddRange(PlayitAgent.RegionLabels);
            Put(g1, cbRegion, 660, 67, 230, 0);
            cbRegion.SelectedIndex = Math.Max(0, Array.IndexOf(PlayitAgent.RegionKeys, gcfg.PlayitRegion));
            cbRegion.SelectedIndexChanged += (s, e) => OnRegionChanged();
            new ToolTip().SetToolTip(cbRegion, "Da dove passano i giocatori per arrivare al server. Scegliere la regione richiede playit Premium;\n" +
                                               "dall'Italia la più vicina è di solito Europa/Germania. Senza Premium resta \"Globale (gratis)\".");

            Lbl(g1, "Indirizzo da mandare agli amici  (Multigiocatore > Aggiungi server):", 15, 112);
            txtAddress = new TextBox();
            txtAddress.ReadOnly = true;
            txtAddress.Font = new Font("Segoe UI", 14F, FontStyle.Bold);
            txtAddress.BackColor = Color.White;
            Put(g1, txtAddress, 15, 136, 440, 0);
            Btn(g1, "Copia indirizzo", 465, 138, 140, (s, e) =>
            {
                if (txtAddress.Text.Contains(".")) { Clipboard.SetText(txtAddress.Text); lblPlayit.Text = "Indirizzo copiato: incollalo nella chat con i tuoi amici."; }
            });
            lblBedrockAddr = Lbl(g1, "", 15, 180);
            lblPlayit = Lbl(g1, "", 15, 206);
            lblPlayit.Font = new Font(Font, FontStyle.Bold);

            var g2 = new GroupBox();
            g2.Text = "Senza playit (rete di casa, oppure da internet con la porta aperta sul router / No-IP)";
            Put(p, g2, 12, 268, 800, 96);
            lblIps = Lbl(g2, "", 15, 22);
            lblIps.Font = new Font("Consolas", 9.5F);
            lblLanHint = Lbl(g2, "Nel gioco scrivono l'indirizzo IPv4 del PC del server seguito da \":porta\" (es. 192.168.1.20:25566).\n" +
                                 "Per la porta 25565 basta l'indirizzo. Per trovarlo: tasto Windows, scrivi cmd, Invio, poi scrivi ipconfig e Invio:\n" +
                                 "è la riga \"Indirizzo IPv4\" della scheda di rete collegata (di solito inizia con 192.168.).", 15, 70);
            lblLanHint.ForeColor = Color.DimGray;
            btnShowIp = Btn(g2, "Mostra ipconfig adesso", 15, 120, 190, (s, e) =>
            {
                // apre il prompt dei comandi con ipconfig già eseguito (resta aperto per leggere)
                try { Process.Start("cmd.exe", "/k title Indirizzo del PC && echo Cerca la riga \"Indirizzo IPv4\" (o \"IPv4 Address\"): && echo. && ipconfig"); }
                catch (Exception ex) { Msg("Non riesco ad aprire il prompt dei comandi: " + ex.Message); }
            });
            btnFirewall = Btn(g2, "Apri la porta di questo server", 215, 120, 220, (s, e) => OpenFirewallPorts(new[] { cur }, true, false));
            btnFirewallAll = Btn(g2, "Apri le porte di tutti", 445, 120, 170, (s, e) => OpenFirewallPorts(slots, true, true));
            themeTip.SetToolTip(btnFirewall, "Apre nel firewall di Windows solo la porta del server scelto in alto (►).");
            themeTip.SetToolTip(btnFirewallAll, "Apre nel firewall di Windows le porte di tutti i server dell'elenco, in un colpo solo.");
            gLan = g2;

            var g3 = new GroupBox();
            g3.Text = "Chi può entrare (whitelist)";
            Put(p, g3, 12, 372, 800, 172);
            gWhitelist = g3;
            lblWl = Lbl(g3, "", 15, 22);
            lblWl.Font = new Font(Font, FontStyle.Bold);
            Lbl(g3, "Nome Minecraft dell'amico:", 15, 52);
            txtFriend = Put(g3, new TextBox(), 180, 52, 200, 0);
            Btn(g3, "Aggiungi", 390, 50, 90, (s, e) => Whitelist("add"));
            Btn(g3, "Togli", 485, 50, 80, (s, e) => Whitelist("remove"));
            Btn(g3, "Mostra elenco", 570, 50, 120, (s, e) => QuickCmd("whitelist list"));
            Btn(g3, "Attiva whitelist", 15, 88, 150, (s, e) => { if (QuickCmdOk("whitelist on")) lblWl.Text = "Whitelist ATTIVA: entrano solo i nomi aggiunti."; });
            Btn(g3, "Disattiva whitelist", 170, 88, 150, (s, e) => { if (QuickCmdOk("whitelist off")) lblWl.Text = "Whitelist disattivata: entra chiunque abbia l'indirizzo."; });
            Btn(g3, "Copia su tutti i server", 330, 88, 180, (s, e) => CopyWhitelistToAll());
            var hint = Lbl(g3, "Vale solo per il server scelto in alto (ogni server ha la sua whitelist) e il server deve essere acceso.\n" +
                               "Con il server su internet la whitelist attiva è il modo più sicuro.", 15, 122);
            hint.ForeColor = Color.DimGray;

            RegisterLayout(p, () =>
            {
                int w = p.ClientSize.Width;
                if (w < 200) return;
                g1.Width = w - 24; g2.Width = w - 24; g3.Width = w - 24;
                cbRegion.Left = Math.Max(600, g1.Width - cbRegion.Width - 15);   // il menu della regione resta dentro il riquadro
                lblRegion.Left = cbRegion.Left - 60;
            });
        }

        // ================================================================== 8. PC E PROGRAMMA (valgono per tutti i server)

        void BuildPcTab()
        {
            var p = NewTab("8. PC e programma");
            p.AutoScroll = true;
            var wraps = new List<KeyValuePair<Label, GroupBox>>();
            Func<GroupBox, string, int, int, Label> W = (g, t, x, y) =>
            {
                var l = LblW(g, t, x, y, 400);
                wraps.Add(new KeyValuePair<Label, GroupBox>(l, g));
                return l;
            };

            // ---------------- colonna sinistra: priorità e prestazioni
            var gA = new GroupBox();
            gA.Text = "Permessi";
            Put(p, gA, 12, 10, 440, 86);
            lblAdmin = W(gA, IsAdminNow
                ? "✔ Il programma è amministratore: tutte le funzioni sono disponibili."
                : "✖ Il programma NON è amministratore: 'Tempo reale' diventa 'Alta' e alcuni programmi non si possono abbassare.", 15, 20);
            lblAdmin.ForeColor = IsAdminNow ? Color.DarkGreen : Color.DarkOrange;
            btnElevate = Btn(gA, "Riavvia come amministratore", 15, 50, 210, (s, e) => RelaunchAsAdmin());
            btnElevate.Visible = !IsAdminNow;

            var gB = new GroupBox();
            gB.Text = "Priorità CPU dei server";
            Put(p, gB, 12, 104, 440, 92);
            cbPrio = new ComboBox();
            cbPrio.DropDownStyle = ComboBoxStyle.DropDownList;
            cbPrio.Items.AddRange(PriorityManager.ServerLabels);
            Put(gB, cbPrio, 15, 24, 200, 0);
            int pi = Array.IndexOf(PriorityManager.ServerKeys, gcfg.ServerPriority);
            cbPrio.SelectedIndex = pi < 0 ? 1 : pi;
            cbPrio.SelectedIndexChanged += (s, e) => OnPrioChanged();
            lblPrioNow = Lbl(gB, "", 225, 27);
            var lp = W(gB, "'Alta' è il compromesso migliore. 'Tempo reale' può bloccare mouse e tastiera quando il server è sotto sforzo.", 15, 54);
            lp.ForeColor = Color.DimGray;

            var gC = new GroupBox();
            gC.Text = "Modalità server dedicato";
            Put(p, gC, 12, 204, 440, 280);
            chkBoost = Chk(gC, "ATTIVA: la precedenza va solo ai server", 15, 24, gcfg.BoostEnabled);
            chkBoost.Font = new Font(Font, FontStyle.Bold);
            Lbl(gC, "Intensità:", 15, 56);
            cbLevel = new ComboBox();
            cbLevel.DropDownStyle = ComboBoxStyle.DropDownList;
            cbLevel.Items.Add("Moderata  —  gli altri programmi restano usabili");
            cbLevel.Items.Add("Massima  —  gli altri lavorano solo a CPU libera");
            Put(gC, cbLevel, 85, 53, 330, 0);
            cbLevel.SelectedIndex = gcfg.BoostAggressive ? 1 : 0;
            chkTrim = Chk(gC, "Quando la attivi, libera anche la RAM degli altri programmi", 15, 86, gcfg.BoostTrim);
            var chkServices = Chk(gC, "Abbassa anche i servizi di Windows (più effetto, più rischio)", 15, 112, gcfg.BoostServices);
            chkServices.AutoSize = true;
            lblBoost = W(gC, "", 15, 142);
            lblBoost.Font = new Font(Font, FontStyle.Bold);
            var lb = W(gC, "Abbassa CPU, disco e RAM degli altri programmi (i servizi di Windows solo con la spunta sopra) e dà ai server la precedenza. " +
                           "Si riapplica ogni 30 secondi ai programmi nuovi; non tocca mai i processi vitali di Windows né Gestione attività. " +
                           "Spegnendola tutto torna com'era.", 15, 188);
            lb.ForeColor = Color.DimGray;
            chkBoost.CheckedChanged += (s, e) => ToggleBoost();
            cbLevel.SelectedIndexChanged += (s, e) =>
            {
                gcfg.BoostAggressive = cbLevel.SelectedIndex == 1;
                gcfg.Save();
                if (gcfg.BoostEnabled) ReapplyBoost();
            };
            chkTrim.CheckedChanged += (s, e) => { gcfg.BoostTrim = chkTrim.Checked; gcfg.Save(); };
            chkServices.CheckedChanged += (s, e) =>
            {
                if (chkServices.Checked && !gcfg.BoostServices &&
                    !Ask("Con questa opzione la modalità dedicata abbassa anche i servizi di Windows (svchost, stampa, audio, driver video...).\n\n" +
                         "Il server va un po' più veloce, ma su alcuni PC Windows può diventare instabile.\n" +
                         "I processi critici di Windows restano comunque esclusi.\n\nSe compare una schermata blu o nera, togli questa spunta.\n\nAttivo?"))
                {
                    chkServices.Checked = false;
                    return;
                }
                gcfg.BoostServices = chkServices.Checked;
                gcfg.Save();
                if (gcfg.BoostEnabled) ReapplyBoost();
            };


            // ---------------- colonna destra: energia, Windows, avvio, programma
            var gD = new GroupBox();
            gD.Text = "Energia";
            Put(p, gD, 464, 10, 440, 148);
            chkPowerAuto = Chk(gD, "Piano energetico automatico", 15, 22, gcfg.AutoPowerPlan);
            lblPowerNeedsBoost = Lbl(gD, "(serve la Modalità server dedicato)", 210, 22);
            lblPowerNeedsBoost.ForeColor = Color.DarkOrange;
            Lbl(gD, "Server acceso:", 35, 48);
            cbPerfPlan = new ComboBox();
            cbPerfPlan.DropDownStyle = ComboBoxStyle.DropDownList;
            cbPerfPlan.Items.Add("Prestazioni eccellenti");
            cbPerfPlan.Items.Add("Prestazioni elevate");
            Put(gD, cbPerfPlan, 140, 45, 180, 0);
            cbPerfPlan.SelectedIndex = gcfg.PerfPlanKind == "high" ? 1 : 0;
            var le = Lbl(gD, "tutti spenti: Risparmio", 328, 48);
            le.ForeColor = Color.DimGray;
            cbPerfPlan.SelectedIndexChanged += (s, e) =>
            {
                string kind = cbPerfPlan.SelectedIndex == 1 ? "high" : "ultimate";
                if (kind == gcfg.PerfPlanKind) return;
                gcfg.PerfPlanKind = kind;
                gcfg.PowerPerfGuid = "";   // il piano si ritrova (o si crea) con la nuova scelta
                gcfg.Save();
                powerNow = null;
                Task.Run(() => ApplyPowerPlan());
            };
            chkSaverPause = Chk(gD, "'Risparmio di energia' anche quando i server sono in pausa", 35, 80, gcfg.SaverWhenPaused);
            var lpb = W(gD, "Si usa solo insieme alla Modalità server dedicato (colonna a sinistra): spegnendola torna il piano di prima.", 15, 104);
            lpb.ForeColor = Color.DimGray;
            chkPowerAuto.CheckedChanged += (s, e) => TogglePowerAuto();
            chkSaverPause.CheckedChanged += (s, e) =>
            {
                gcfg.SaverWhenPaused = chkSaverPause.Checked;
                gcfg.Save();
                powerNow = null;
                Task.Run(() => ApplyPowerPlan());
            };

            var gE = new GroupBox();
            gE.Text = "Windows  (una volta sola, chiede i permessi di amministratore)";
            Put(p, gE, 464, 166, 440, 132);
            chkPower = Chk(gE, "Niente sospensione né ibernazione (il PC resta raggiungibile)", 15, 22, true);
            chkFirewall = Chk(gE, "Apri nel firewall le porte di tutti i server", 15, 46, true);
            Btn(gE, "Applica", 15, 70, 120, (s, e) => ApplyTweaks());
            chkKeepAwake = Chk(gE, "Non far sospendere il PC finché un server è acceso o in pausa", 15, 104, gcfg.KeepAwake);
            chkKeepAwake.CheckedChanged += (s, e) => { gcfg.KeepAwake = chkKeepAwake.Checked; gcfg.Save(); UpdateKeepAwake(); };
            themeTip.SetToolTip(chkKeepAwake, "Vale anche senza 'Applica' e senza permessi di amministratore. Quando tutti i server sono spenti, il PC può di nuovo sospendersi.");

            var gF = new GroupBox();
            gF.Text = "Avvio con Windows";
            Put(p, gF, 464, 306, 440, 132);
            chkAutostartWin = Chk(gF, "Apri il programma all'accensione del PC (nascosto)", 15, 22, SystemTweaks.IsAutostart());
            var la = W(gF, "Accende da solo i server con la spunta nella scheda 0. I miei server.", 35, 44);
            la.ForeColor = Color.DimGray;
            chkAutostartAdmin = Chk(gF, "...come amministratore (per 'Tempo reale' e la modalità dedicata)", 35, 66, gcfg.AutostartAdmin);
            chkAutostartWin.CheckedChanged += (s, e) => ApplyAutostart();
            chkAutostartAdmin.CheckedChanged += (s, e) =>
            {
                gcfg.AutostartAdmin = chkAutostartAdmin.Checked;
                gcfg.Save();
                if (chkAutostartWin.Checked) ApplyAutostart();
            };
            Btn(gF, "Accesso automatico a Windows...", 15, 94, 230, (s, e) => AutoLoginHelp());
            themeTip.SetToolTip(gF, "L'accesso automatico serve perché dopo un riavvio (es. aggiornamenti) il PC entri da solo in Windows.");

            var gG = new GroupBox();
            gG.Text = "Programma";
            Put(p, gG, 464, 446, 440, 124);
            Lbl(gG, "Versione " + AppInfo.Version, 15, 24);
            btnUpdate = Btn(gG, "Cerca aggiornamenti", 120, 20, 170, (s, e) => OnUpdateClick());
            chkAutoUpdate = Chk(gG, "Controlla all'avvio", 300, 24, gcfg.CheckUpdates);
            chkAutoUpdate.CheckedChanged += (s, e) => { gcfg.CheckUpdates = chkAutoUpdate.Checked; gcfg.Save(); };
            lblUpdate = Lbl(gG, "", 15, 52);
            Lbl(gG, "Modalità notte:", 15, 88);
            cbTheme = new ComboBox();
            cbTheme.DropDownStyle = ComboBoxStyle.DropDownList;
            cbTheme.Items.AddRange(new object[] { "Automatica (come Windows)", "Chiara", "Scura (notte)" });
            Put(gG, cbTheme, 120, 85, 200, 0);
            cbTheme.SelectedIndex = gcfg.ThemeMode == "light" ? 1 : gcfg.ThemeMode == "dark" ? 2 : 0;
            cbTheme.SelectedIndexChanged += (s, e) =>
            {
                if (themeLoading) return;
                SetTheme(cbTheme.SelectedIndex == 1 ? "light" : cbTheme.SelectedIndex == 2 ? "dark" : "auto");
            };
            var lnk = new LinkLabel();
            lnk.Text = "novità su GitHub";
            lnk.AutoSize = true;
            lnk.LinkClicked += (s, e) => { try { Process.Start(AppInfo.RepoUrl + "/releases"); } catch { } };
            Put(gG, lnk, 330, 88, 0, 0);

            UpdatePowerControls();
            var left = new[] { gA, gB, gC };
            var right = new[] { gD, gE, gF, gG };
            RegisterLayout(p, () =>
            {
                int w = p.ClientSize.Width;
                if (w < 400) return;
                int cw = (w - 36) / 2;
                foreach (var g in left) { g.Left = 12; g.Width = cw; }
                foreach (var g in right) { g.Left = 24 + cw; g.Width = cw; }
                foreach (var kv in wraps) kv.Key.MaximumSize = new Size(Math.Max(150, kv.Value.Width - kv.Key.Left - 12), 0);
                cbLevel.Width = Math.Max(200, cw - 100);
            });
        }

        // ================================================================== 7. PERSONALIZZA

        void BuildCustomizeTab()
        {
            var p = NewTab("7. Personalizza");
            p.AutoScroll = true;
            var mono = new Font("Consolas", 10F);
            var tip = new ToolTip();

            // ---------------- barra dei colori: vale per qualsiasi casella di testo qui sotto
            Lbl(p, "Colori:", 12, 14);
            for (int i = 0; i < 16; i++)
            {
                var b = new Button();
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderColor = Color.DimGray;
                b.BackColor = McText.Colors[i];
                b.Tag = "keep";
                b.TabStop = false;
                string code = "&" + McText.ColorCodes[i];
                b.Click += (s, e) => InsertCode(code);
                tip.SetToolTip(b, McText.ColorLabels[i] + "  (" + code + ")");
                Put(p, b, 62 + i * 22, 12, 20, 20);
            }
            string[] fmtText = { "G", "C", "S", "B", "Magico", "Normale" };
            string[] fmtCode = { "&l", "&o", "&n", "&m", "&k", "&r" };
            string[] fmtTip = { "Grassetto", "Corsivo", "Sottolineato", "Barrato",
                                "Magico: lettere che si rimescolano di continuo (es. &c&kxxxxx&r = lettere rosse in movimento)",
                                "Normale: toglie colore ed effetti (solo sulla parte selezionata, oppure dal cursore in poi)" };
            FontStyle[] fmtStyle = { FontStyle.Bold, FontStyle.Bold | FontStyle.Italic, FontStyle.Bold | FontStyle.Underline, FontStyle.Bold | FontStyle.Strikeout, FontStyle.Regular, FontStyle.Regular };
            int fx = 424;
            for (int i = 0; i < fmtText.Length; i++)
            {
                var b = new Button();
                b.Text = fmtText[i];
                b.Font = new Font("Segoe UI", 8.5F, fmtStyle[i]);
                b.TabStop = false;
                string code = fmtCode[i];
                b.Click += (s, e) => InsertCode(code);
                tip.SetToolTip(b, fmtTip[i] + "  (" + code + ")");
                int bw = fmtText[i].Length > 2 ? TextRenderer.MeasureText(fmtText[i], b.Font).Width + 18 : 26;   // la larghezza segue il testo
                Put(p, b, fx, 10, bw, 24);
                fx += bw + 2;
            }
            var lc = Lbl(p, "seleziona e clicca: vale solo lì", fx + 10, 14);
            lc.ForeColor = Color.DimGray;

            // ---------------- lista Multigiocatore
            var g1 = new GroupBox();
            g1.Text = "Come appare nella lista Multigiocatore";
            Put(p, g1, 12, 44, 800, 232);
            picIcon = new PictureBox();
            picIcon.SizeMode = PictureBoxSizeMode.Zoom;
            picIcon.BorderStyle = BorderStyle.FixedSingle;
            picIcon.BackColor = Color.FromArgb(70, 70, 70);
            Put(g1, picIcon, 15, 24, 80, 80);
            Btn(g1, "Cambia logo...", 15, 112, 100, (s, e) => ChooseIcon());
            tip.SetToolTip(picIcon, "Qualsiasi immagine: la rimpicciolisco io a 64x64.");
            var lnkNoIcon = new LinkLabel();
            lnkNoIcon.Text = "Togli logo";
            lnkNoIcon.AutoSize = true;
            lnkNoIcon.LinkClicked += (s, e) => { DisposePending(); removeIcon = true; SetIconPreview(null); };
            Put(g1, lnkNoIcon, 15, 146, 0, 0);

            Lbl(g1, "Riga 1:", 125, 26);
            txtMotd1 = Put(g1, new TextBox(), 180, 24, 600, 0);
            Lbl(g1, "Riga 2:", 125, 56);
            txtMotd2 = Put(g1, new TextBox(), 180, 54, 600, 0);
            listPreview = Put(g1, new ServerListPreview(), 125, 90, 655, 128);
            chkPreviewPaused = Chk(g1, "Vedi in pausa", 15, 172, false);
            chkPreviewPaused.CheckedChanged += (s, e) => UpdatePreviews();
            tip.SetToolTip(chkPreviewPaused, "Mostra come appare il server nella lista mentre è in pausa (pausa automatica, scheda 5).");

            // ---------------- messaggi (chat e pausa) con un'unica anteprima
            var g2 = new GroupBox();
            g2.Text = "Messaggi  (vuoto = nessun messaggio)";
            Put(p, g2, 12, 284, 800, 238);
            string[] labels = { "Benvenuto:", "Quando esce:", "Server acceso:", "In pausa:", "Scritta in pausa:", "Si sta accendendo:" };
            string[] tips =
            {
                "In chat a chi entra.",
                "In chat a tutti quando qualcuno esce.",
                "In chat al primo che entra dopo un'accensione.",
                "Nella lista Multigiocatore mentre il server è in pausa (pausa automatica, scheda 5).",
                "Nella lista, a destra al posto dei giocatori mentre è in pausa (come \"Sleeping\" su exaroton). Vuoto = 0/0.",
                "A chi prova a entrare mentre il server è in pausa: intanto si riaccende."
            };
            var boxes = new TextBox[6];
            for (int i = 0; i < 6; i++)
            {
                var l = Lbl(g2, labels[i], 15, 24 + i * 30);
                boxes[i] = Put(g2, new TextBox(), 135, 22 + i * 30, 330, 0);
                tip.SetToolTip(l, tips[i]);
                tip.SetToolTip(boxes[i], tips[i]);
            }
            txtWelcome = boxes[0]; txtLeave = boxes[1]; txtStartMsg = boxes[2]; txtPauseMotd = boxes[3]; txtPauseTag = boxes[4]; txtWakeMsg = boxes[5];
            var lv = Lbl(g2, "{giocatore} = nome   ·   {online} = quanti sono dentro   ·   {max} = posti", 15, 208);
            lv.ForeColor = Color.DimGray;
            chatPreview = Put(g2, new ChatPreview(), 475, 22, 310, 200);

            var bSave = Btn(p, "Salva e applica", 12, 530, 150, (s, e) => SavePersonalize());
            bSave.Font = new Font(Font, FontStyle.Bold);
            var bDef = Btn(p, "Ripristina predefiniti", 170, 530, 170, (s, e) => DefaultPersonalize());
            lblPersInfo = Lbl(p, "Logo e descrizione si vedono dopo un riavvio del server: te lo chiedo io quando salvi.", 350, 536);
            lblPersInfo.ForeColor = Color.DimGray;

            foreach (var t in new[] { txtMotd1, txtMotd2, txtWelcome, txtLeave, txtStartMsg, txtPauseMotd, txtPauseTag, txtWakeMsg })
            {
                var tb = t;
                tb.Font = mono;
                tb.Enter += (s, e) => lastTextFocus = tb;
                tb.TextChanged += (s, e) => UpdatePreviews();
            }
            lastTextFocus = txtMotd1;

            RegisterLayout(p, () =>
            {
                int w = p.ClientSize.Width;
                if (w < 300) return;
                int gw = w - 24;
                g1.Width = gw; g2.Width = gw;
                txtMotd1.Width = gw - 180 - 15;
                txtMotd2.Width = gw - 180 - 15;
                listPreview.Width = gw - 125 - 15;
                int half = (gw - 135 - 30) / 2;
                foreach (var t in boxes) t.Width = half;
                chatPreview.Left = 135 + half + 12;
                chatPreview.Width = gw - chatPreview.Left - 15;
            });
        }

        /// <summary>
        /// Con una parte selezionata: l'effetto vale solo su quella (dopo torna lo stile di prima).
        /// Senza selezione: il codice si inserisce dal cursore in poi.
        /// </summary>
        void InsertCode(string code)
        {
            var t = lastTextFocus ?? txtMotd1;
            if (t.SelectionLength > 0)
            {
                int ss, sl;
                t.Text = McText.Wrap(t.Text, t.SelectionStart, t.SelectionLength, code, out ss, out sl);
                t.Focus();
                t.SelectionStart = ss;
                t.SelectionLength = sl;   // resta selezionata: si possono aggiungere altri effetti
                return;
            }
            int pos = t.SelectionStart;
            t.SelectedText = code;
            t.Focus();
            t.SelectionStart = pos + code.Length;
            t.SelectionLength = 0;
        }

        void UpdatePreviews()
        {
            if (listPreview == null) return;
            bool paused = chkPreviewPaused != null && chkPreviewPaused.Checked;
            listPreview.Paused = paused;
            listPreview.PauseTag = txtPauseTag.Text;
            listPreview.Line1 = paused ? txtPauseMotd.Text : txtMotd1.Text;
            listPreview.Line2 = paused ? "" : txtMotd2.Text;
            listPreview.Players = "3/" + maxPlayers;
            listPreview.Invalidate();
            string max = maxPlayers.ToString();
            chatPreview.Lines = new[]
            {
                McText.Fill(txtWelcome.Text, "Marco_07", "3", max),
                McText.Fill(txtLeave.Text, "Giulia", "2", max),
                McText.Fill(txtStartMsg.Text, "Marco_07", "3", max),
                txtPauseMotd.Text,
                txtPauseTag.Text,
                txtWakeMsg.Text
            };
            chatPreview.Invalidate();
        }

        void DisposePending()
        {
            if (pendingIcon != null) { pendingIcon.Dispose(); pendingIcon = null; }
        }

        void SetIconPreview(Image img)
        {
            var old = picIcon.Image;
            picIcon.Image = img != null ? new Bitmap(img) : null;
            listPreview.Icon = picIcon.Image;
            listPreview.Invalidate();
            if (old != null) old.Dispose();
        }

        void LoadPersonalize()
        {
            personalizeLoaded = true;
            removeIcon = false;
            DisposePending();
            string l1 = "", l2 = "";
            int max = 20;
            Bitmap icon = null;
            if (cfg.Installed)
            {
                try
                {
                    McText.GetMotd(cfg.ServerDir, out l1, out l2);
                    int m;
                    if (int.TryParse(Props.Get(cfg.ServerDir, "max-players"), out m)) max = m;
                    string ip = McText.IconPath(cfg.ServerDir);
                    if (File.Exists(ip)) icon = McText.LoadImage(ip);
                }
                catch (Exception ex) { Log("[Personalizza] " + ex.Message); }
            }
            txtMotd1.Text = l1;
            txtMotd2.Text = l2;
            maxPlayers = max;
            txtWelcome.Text = cfg.WelcomeMsg;
            txtLeave.Text = cfg.LeaveMsg;
            txtStartMsg.Text = cfg.StartMsg;
            txtPauseMotd.Text = cfg.PauseMotd;
            txtPauseTag.Text = cfg.PauseTag;
            txtWakeMsg.Text = cfg.WakeMsg;
            SetIconPreview(icon);
            if (icon != null) icon.Dispose();
            UpdatePreviews();
        }

        void DefaultPersonalize()
        {
            if (!Ask("Rimetto i testi di esempio? (Il logo resta com'è. Niente viene salvato finché non premi \"Salva e applica\".)")) return;
            txtMotd1.Text = "&6&lServer di casa &r&7| &aSurvival";
            txtMotd2.Text = "&bEntra anche tu!";
            txtWelcome.Text = AppConfig.DefWelcome;
            txtLeave.Text = "";
            txtStartMsg.Text = "";
            txtPauseMotd.Text = AppConfig.DefPause;
            txtPauseTag.Text = AppConfig.DefPauseTag;
            txtWakeMsg.Text = AppConfig.DefWake;
        }

        void ChooseIcon()
        {
            using (var d = new OpenFileDialog())
            {
                d.Title = "Scegli il logo del server";
                d.Filter = "Immagini|*.png;*.jpg;*.jpeg;*.bmp;*.gif|Tutti i file|*.*";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    using (var src = McText.LoadImage(d.FileName))
                    {
                        DisposePending();
                        pendingIcon = McText.MakeIcon(src);
                    }
                    removeIcon = false;
                    SetIconPreview(pendingIcon);
                }
                catch (Exception ex) { Msg("Non riesco ad aprire questa immagine:\n" + ex.Message); }
            }
        }

        void SavePersonalize()
        {
            cfg.WelcomeMsg = txtWelcome.Text.Trim();
            cfg.LeaveMsg = txtLeave.Text.Trim();
            cfg.StartMsg = txtStartMsg.Text.Trim();
            cfg.PauseMotd = txtPauseMotd.Text.Trim().Length > 0 ? txtPauseMotd.Text.Trim() : AppConfig.DefPause;
            cfg.WakeMsg = txtWakeMsg.Text.Trim().Length > 0 ? txtWakeMsg.Text.Trim() : AppConfig.DefWake;
            cfg.PauseTag = txtPauseTag.Text.Trim();   // vuoto = nella lista si vedono i giocatori (0/0)
            cfg.Save();
            ApplyWakeTexts();

            if (!cfg.Installed)
            {
                Msg("Messaggi salvati. Logo e descrizione si potranno salvare dopo aver installato il server (scheda 1).");
                return;
            }
            try
            {
                McText.SetMotd(cfg.ServerDir, txtMotd1.Text, txtMotd2.Text);
                string ip = McText.IconPath(cfg.ServerDir);
                if (pendingIcon != null)
                {
                    pendingIcon.Save(ip, System.Drawing.Imaging.ImageFormat.Png);
                    DisposePending();
                }
                else if (removeIcon && File.Exists(ip)) File.Delete(ip);
                removeIcon = false;
            }
            catch (Exception ex)
            {
                Msg("Non salvato:\n" + ex.Message);
                return;
            }
            LoadProps();   // aggiorna anche la scheda Impostazioni
            if (server.IsRunning)
            {
                if (Ask("Salvato! I messaggi in chat valgono già da subito.\n\nPer far vedere logo e descrizione nuovi bisogna riavviare il server " +
                        "(circa un minuto, il mondo viene salvato). Lo riavvio adesso?"))
                    RestartServer();
            }
            else Msg(cur.Sleeping ? "Salvato! Il messaggio di pausa è già attivo; logo e descrizione si vedranno alla prossima accensione."
                              : "Salvato! Logo e descrizione si vedranno alla prossima accensione del server.");
        }

        void ApplyWakeTexts()
        {
            ApplyWakeTexts(cur);
        }

        static void ApplyWakeTexts(ServerSlot s)
        {
            s.Wake.PauseText = McText.ToSection(string.IsNullOrEmpty(s.Cfg.PauseMotd) ? AppConfig.DefPause : s.Cfg.PauseMotd);
            s.Wake.WakeText = McText.ToSection(string.IsNullOrEmpty(s.Cfg.WakeMsg) ? AppConfig.DefWake : s.Cfg.WakeMsg);
            s.Wake.PauseVersion = McText.ToSection(s.Cfg.PauseTag ?? "");
        }

        /// <summary>Un giocatore è entrato o uscito: manda i messaggi in chat scelti nella scheda Personalizza.</summary>
        void OnPlayerEvent(ServerSlot sl, string name, bool joined)
        {
            var c = sl.Cfg;
            string msg = joined ? c.WelcomeMsg : c.LeaveMsg;
            string startMsg = "";
            if (joined && sl.GreetStart)
            {
                sl.GreetStart = false;
                startMsg = c.StartMsg;
            }
            if (string.IsNullOrEmpty(msg) && string.IsNullOrEmpty(startMsg)) return;
            Task.Run(() =>
            {
                try
                {
                    System.Threading.Thread.Sleep(joined ? 1500 : 300);   // il giocatore deve essere già dentro
                    string max = Props.Get(c.ServerDir, "max-players") ?? "?";
                    string online = "?";
                    if ((msg + startMsg).Contains("{online}"))
                    {
                        int n = McProto.QueryPlayers(ServerTools.JavaPort(c), 3000);
                        if (n >= 0) online = n.ToString();
                    }
                    if (!string.IsNullOrEmpty(msg))
                        sl.Proc.SendCommand("tellraw " + (joined ? name : "@a") + " " + McText.ToComponent(McText.Fill(msg, name, online, max)));
                    if (!string.IsNullOrEmpty(startMsg))
                        sl.Proc.SendCommand("tellraw " + name + " " + McText.ToComponent(McText.Fill(startMsg, name, online, max)));
                }
                catch (Exception ex) { sl.Add("[Personalizza] " + ex.Message); }
            });
        }

        /// <summary>Chiamato a ogni avvio del server (anche dopo crash o riavvio programmato).</summary>
        void OnServerStarted(ServerSlot sl, int pid)
        {
            // disco e PCIe sempre attivi nel piano in uso mentre il server gira (una volta per sessione e piano)
            Task.Run(() =>
            {
                try
                {
                    string g = PowerPlan.Active();
                    if (g != null && !PowerPlan.IsDiskSafeDone(g)) { PowerPlan.DiskSafe(g); PowerPlan.SetActive(g); }
                }
                catch { }
            });
            // sicurezza: se il server riparte (es. riavvio automatico) mentre è segnato "in pausa", la pausa lascia la porta
            if (sl.Sleeping)
                UI(() =>
                {
                    if (!sl.Sleeping) return;
                    sl.Sleeping = false;
                    try { sl.Wake.Stop(); } catch { }
                    sl.Add("[Pausa] Il server si è acceso: pausa terminata.");
                    if (sl == cur) UpdateState();
                    RefreshServerList();
                });
            sl.GreetStart = true;
            ApplyPriority(sl, pid);
        }

        void ApplyPriority(ServerSlot sl, int pid)
        {
            prio.Forget(pid);
            string warn = PriorityManager.ApplyToServer(pid, gcfg.ServerPriority, gcfg.BoostEnabled);
            if (warn != null) sl.Add("[Prestazioni] " + warn);
            else sl.Add("[Prestazioni] Priorità del server: " + PriorityManager.CurrentClassName(pid) +
                        (gcfg.BoostEnabled ? "  +  disco e RAM prioritari" : ""));
        }

        /// <summary>Riapplica la priorità a tutti i server accesi.</summary>
        void ReapplyPriorityAll()
        {
            foreach (var sl in slots.ToList())
            {
                int pid = sl.Proc.Pid;
                if (pid > 0) ApplyPriority(sl, pid);
            }
        }

        bool IsServerPid(int pid)
        {
            foreach (var sl in slots) if (sl.Proc.Pid == pid) return true;
            return false;
        }

        void ToggleBoost()
        {
            gcfg.BoostEnabled = chkBoost.Checked;
            gcfg.Save();
            if (chkBoost.Checked)
            {
                prio.Enabled = true;
                if (!IsAdminNow)
                    Msg("Senza permessi di amministratore alcuni programmi non si possono abbassare.\n" +
                        "Per l'effetto completo premi 'Riavvia come amministratore'.\n\n(I servizi di Windows non vengono mai toccati, per sicurezza.)");
                RunBoostPass(gcfg.BoostTrim);
                Log("[Prestazioni] Modalità server dedicato ATTIVA.");
            }
            else
            {
                prio.Enabled = false;
                lblBoost.Text = "Ripristino delle priorità originali...";
                Task.Run(() =>
                {
                    prio.RestoreAll();
                    UI(UpdateBoostLabel);
                });
                Log("[Prestazioni] Modalità server dedicato disattivata: priorità ripristinate.");
            }
            Task.Run(() => ReapplyPriorityAll());
            // il piano energetico automatico segue la modalità server dedicato
            UpdatePowerControls();
            if (gcfg.AutoPowerPlan) SyncPowerPlan();
        }

        void ReapplyBoost()
        {
            Task.Run(() =>
            {
                prio.RestoreAll();
                prio.Aggressive = gcfg.BoostAggressive;
                prio.IncludeServices = gcfg.BoostServices;
                prio.ApplyAll(IsServerPid, false);
                UI(UpdateBoostLabel);
            });
        }

        void RunBoostPass(bool trim)
        {
            if (boostRunning || !prio.Enabled) return;
            boostRunning = true;
            prio.Aggressive = gcfg.BoostAggressive;
            prio.IncludeServices = gcfg.BoostServices;
            Task.Run(() =>
            {
                try { prio.ApplyAll(IsServerPid, trim); }
                catch (Exception ex) { Log("[Prestazioni] Errore: " + ex.Message); }
                finally
                {
                    boostRunning = false;
                    UI(UpdateBoostLabel);
                }
            });
        }

        void UpdateBoostLabel()
        {
            if (lblBoost == null) return;
            if (gcfg.BoostEnabled)
            {
                lblBoost.Text = "Stato: ATTIVA   —   processi abbassati: " + prio.LoweredCount +
                                "   ·   non modificabili: " + prio.SkippedCount + (IsAdminNow ? "" : "  (senza permessi admin)");
                lblBoost.ForeColor = Color.DarkGreen;
            }
            else
            {
                lblBoost.Text = "Stato: disattivata";
                lblBoost.ForeColor = SystemColors.ControlText;
            }
        }

        void RelaunchAsAdmin()
        {
            var active = slots.Where(x => x.IsActive).ToList();
            bool wasRunning = active.Count > 0;
            if (wasRunning && !Ask("I server accesi verranno fermati (salvando il mondo) e riaccesi subito dopo con i permessi di amministratore. Continuare?")) return;
            Enabled = false;
            Text = "MineServer Manager - riavvio come amministratore...";
            Task.Run(() =>
            {
                foreach (var a in active) { a.Sleeping = false; a.Wake.Stop(); a.Proc.Stop(); }
                Updater.SetStartServerFlag(string.Join(",", active.Select(x => x.Cfg.Id.ToString())));
                UI(() =>
                {
                    try
                    {
                        var psi = new ProcessStartInfo(Application.ExecutablePath, "--wait");
                        psi.Verb = "runas";
                        psi.UseShellExecute = true;
                        Process.Start(psi);
                    }
                    catch (Exception)
                    {
                        Enabled = true;
                        Text = "MineServer Manager";
                        Msg("Permessi di amministratore negati.");
                        Updater.SetStartServerFlag(null);
                        foreach (var a in active) StartSlot(a, true);
                        return;
                    }
                    reallyExit = true;
                    Close();
                });
            });
        }

        // ================================================================== tray, timer, chiusura

        void BuildTray()
        {
            tray = new NotifyIcon();
            tray.Icon = Icon;
            tray.Text = "MineServer Manager";
            tray.Visible = true;
            var menu = new ContextMenuStrip();
            // il menu si ricostruisce ogni volta: una voce per server, con Avvia / Ferma
            menu.Opening += (s, e) =>
            {
                menu.Items.Clear();
                menu.Items.Add("Apri", null, (a, b) => ShowFromTray());
                menu.Items.Add(new ToolStripSeparator());
                foreach (var sl in slots.ToList())
                {
                    var x = sl;
                    var item = new ToolStripMenuItem(x.Cfg.DisplayName + "  (" + x.StateText().ToLowerInvariant() + ")");
                    item.DropDownItems.Add("Avvia", null, (a, b) => StartSlot(x, false)).Enabled = x.Cfg.Installed && !x.Proc.IsRunning;
                    item.DropDownItems.Add("Ferma", null, (a, b) => StopSlot(x)).Enabled = x.IsActive;
                    menu.Items.Add(item);
                }
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("Esci", null, (a, b) => { ShowFromTray(); Close(); });
                e.Cancel = false;
            };
            menu.Items.Add("Apri", null, (s, e) => ShowFromTray());
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += (s, e) => ShowFromTray();
        }

        void ShowFromTray()
        {
            Show();
            ShowInTaskbar = true;
            WindowState = FormWindowState.Normal;
            Activate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (tray != null && WindowState == FormWindowState.Minimized)
            {
                Hide();
                if (!trayTipShown && !autostartMode)
                {
                    tray.ShowBalloonTip(3000, "MineServer Manager", "Sono qui vicino all'orologio: il server continua a funzionare.", ToolTipIcon.Info);
                    trayTipShown = true;
                }
            }
        }

        void RefreshAll()
        {
            UpdateInstalledLabel();
            LoadProps();
            RefreshMods();
            RefreshBackups();
            RefreshIps();
            UpdateState();
            numRam.Value = Math.Max(2, Math.Min(14, cfg.RamGB));
        }

        void OnTabChanged()
        {
            var p = tabs.SelectedTab;
            Action a;
            if (p != null && layouts.TryGetValue(p, out a)) a();
            switch (tabs.SelectedIndex)
            {
                case 0: RefreshServerList(); UpdateAutostartHint(); break;
                case 3: if (grid.Rows.Count == 0) LoadProps(); break;
                case 4: RefreshMods(); break;
                case 5: RefreshBackups(); break;
                case 6: RefreshFriends(); RefreshIps(); break;
                case 8: UpdateBoostLabel(); break;
                case 7:
                    if (!personalizeLoaded) LoadPersonalize();
                    tabs.SelectedTab.Focus();                                   // niente cursore in una casella in basso
                    tabs.SelectedTab.AutoScrollPosition = new Point(0, 0);      // si parte sempre dall'alto
                    break;
            }
        }

        // ================================================================== modalità notte

        /// <summary>Cambia tema: "auto" (come Windows), "light", "dark". Si applica subito, senza riavviare.</summary>
        public void SetTheme(string mode)
        {
            gcfg.ThemeMode = mode;
            gcfg.Save();
            ApplyTheme();
        }

        void ApplyTheme()
        {
            bool dark = Theme.Resolve(gcfg.ThemeMode);
            if (dark || Theme.Dark) Theme.Apply(this, dark);   // all'avvio in chiaro non serve toccare niente
            if (btnTheme != null) btnTheme.Text = dark ? "Giorno" : "Notte";
            if (cbTheme != null)
            {
                themeLoading = true;
                cbTheme.SelectedIndex = gcfg.ThemeMode == "light" ? 1 : gcfg.ThemeMode == "dark" ? 2 : 0;
                themeLoading = false;
            }
            RefreshServerList();
        }

        void OnWindowsThemeChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
        {
            if (gcfg.ThemeMode == "auto" && Theme.Resolve("auto") != Theme.Dark) UI(ApplyTheme);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            ApplyTheme();
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnWindowsThemeChanged;
            Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;
            RefreshAll();
            LayoutAll();
            LoadVersions();
            tabs.SelectedIndex = cfg.Installed ? 2 : (gcfg.Servers.Count > 1 ? 0 : 1);
            if (gcfg.BoostEnabled) { prio.Enabled = true; RunBoostPass(false); }
            if (PowerAutoActive) Task.Run(() => { RememberOriginalPlan(); ApplyPowerPlan(); });
            if (gcfg.PlayitEnabled && PlayitAgent.IsSetUp)
            {
                try { playit.Start(); } catch (Exception ex) { Log("[playit] " + ex.Message); }
            }
            RefreshFriends();
            Task.Run(() => Updater.CleanupOld());
            if (autostartMode)
            {
                ShowInTaskbar = false;
                WindowState = FormWindowState.Minimized;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            LayoutAll();
            if (autostartMode) Hide();
            string resume = Updater.ConsumeStartServerFlag();
            var toStart = new List<ServerSlot>();
            if (resume == "*") toStart.Add(slots.FirstOrDefault(x => x.Cfg.Installed) ?? cur);   // da una versione vecchia
            else if (resume != null)
            {
                foreach (var part in resume.Split(','))
                {
                    int id;
                    var sl = int.TryParse(part, out id) ? slots.FirstOrDefault(x => x.Cfg.Id == id) : null;
                    if (sl != null) toStart.Add(sl);
                }
            }
            else if (autostartMode) toStart.AddRange(slots.Where(x => x.Cfg.AutoStart && x.Cfg.Installed));
            else if (startServerFlag) toStart.Add(cur);
            QueueStart(toStart);
            if (Updater.JustUpdated)
            {
                lblUpdate.Text = "Aggiornato alla versione " + AppInfo.Version + ".";
                tray.ShowBalloonTip(4000, "MineServer Manager", "Aggiornato alla versione " + AppInfo.Version, ToolTipIcon.Info);
            }
            else if (gcfg.CheckUpdates)
            {
                var t = new Timer();
                t.Interval = 15000;
                t.Tick += (s, ev) => { t.Stop(); t.Dispose(); CheckUpdates(true); };
                t.Start();
            }
        }

        // ------------------------------------------------------------ sospensione del PC

        /// <summary>Finché un server è acceso o in pausa, chiede a Windows di non sospendere il PC
        /// (altrimenti gli amici non lo trovano e la pausa non può riaccenderlo). Non cambia le impostazioni di Windows.</summary>
        void UpdateKeepAwake()
        {
            bool need = gcfg.KeepAwake && slots.Any(x => x.IsRunning || x.Sleeping);
            NativeAwake.Set(need);
        }

        /// <summary>Dopo una sospensione: i server in pausa si rimettono in ascolto, così chi entra li riaccende.</summary>
        void OnPowerModeChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
        {
            if (e.Mode != Microsoft.Win32.PowerModes.Resume) return;
            Task.Run(() =>
            {
                System.Threading.Thread.Sleep(8000);   // la rete torna su dopo qualche secondo
                UI(() =>
                {
                    foreach (var s in slots.ToList())
                    {
                        if (s.Sleeping && !s.Proc.IsRunning)
                        {
                            try { s.Wake.Stop(); } catch { }
                            s.Add("[Pausa] PC riattivato dopo la sospensione: il server resta in pausa e si riaccende appena qualcuno entra.");
                            StartWakeListener(s);
                        }
                        else if (s.Proc.IsRunning)
                            s.Add("[Manager] PC riattivato dopo la sospensione: il server è rimasto acceso.");
                    }
                    UpdateState();
                    RefreshServerList();
                });
            });
        }

        void OnTick()
        {
            FlushLog();
            tickCount++;
            if (tickCount % 4 != 0) return;
            UpdateStats();
            UpdateKeepAwake();
            if (gcfg.BoostEnabled && tickCount % 120 == 0) RunBoostPass(false);
            if (tickCount % 120 == 0) foreach (var sl in slots.ToList()) CheckIdle(sl);   // ogni 30 secondi
            if (tickCount % 240 == 60) CheckWakeListeners();                                  // ogni minuto
            if (tickCount % 480 == 0) CheckPowerPlan();
            ProcessStartQueue();
            string hm = DateTime.Now.ToString("HH:mm");
            if (hm == lastMinute) return;
            lastMinute = hm;
            foreach (var sl in slots.ToList()) Schedule(sl, hm);
            ScheduleAll(hm);
        }

        static string MinusMinutes(string hhmm, int min)
        {
            var t = TimeOf(hhmm).AddMinutes(-min);
            return t.ToString("HH:mm");
        }

        /// <summary>"8:00, 14:00 e 20" -> ["08:00", "14:00", "20:00"] (orari validi, senza doppioni, in ordine).</summary>
        internal static List<string> ParseTimes(string text)
        {
            var res = new List<string>();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text ?? "", @"(\d{1,2})(?:[:.](\d{2}))?"))
            {
                int h = int.Parse(m.Groups[1].Value), mi = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0;
                if (h > 23 || mi > 59) continue;
                string t = h.ToString("00") + ":" + mi.ToString("00");
                if (!res.Contains(t)) res.Add(t);
            }
            res.Sort(StringComparer.Ordinal);
            return res;
        }

        static readonly string[] DayNames = { "Lun", "Mar", "Mer", "Gio", "Ven", "Sab", "Dom" };
        static readonly string[] DayFull = { "Lunedì", "Martedì", "Mercoledì", "Giovedì", "Venerdì", "Sabato", "Domenica" };

        /// <summary>Orari di oggi nella settimana salvata (lunedì..domenica separati da "|").</summary>
        internal static List<string> TimesToday(string week, DateTime when)
        {
            return ParseTimes(GlobalConfig.DayTimes(week, GlobalConfig.DayIndex(when)));
        }

        static string WeekText(string week)
        {
            var l = new List<string>();
            for (int i = 0; i < 7; i++)
            {
                var t = ParseTimes(GlobalConfig.DayTimes(week, i));
                if (t.Count > 0) l.Add(DayNames[i].ToLower() + " " + string.Join(", ", t));
            }
            return l.Count == 0 ? "nessun orario (scrivine almeno uno)" : string.Join("; ", l);
        }

        /// <summary>Orari validi per tutti i server: salvataggio del mondo e backup di tutti.</summary>
        void ScheduleAll(string hm)
        {
            if (gcfg.SaveAllEnabled && TimesToday(gcfg.SaveAllWeek, DateTime.Now).Contains(hm))
                foreach (var sl in slots.Where(x => x.Proc.IsRunning && !x.Proc.StopRequested && !x.BackupRunning))
                {
                    sl.Proc.SendCommand("save-all");
                    sl.Add("[Manager] Salvataggio programmato del mondo (save-all).");
                }
            if (gcfg.BackupAllEnabled && TimesToday(gcfg.BackupAllWeek, DateTime.Now).Contains(hm)) RunBackupAll();
        }

        /// <summary>Backup .zip di tutti i server installati, uno alla volta (così il PC non si siede).</summary>
        void RunBackupAll()
        {
            var list = slots.Where(x => x.Cfg.Installed).ToList();
            Task.Run(() =>
            {
                foreach (var sl in list)
                {
                    if (sl.BackupRunning) continue;
                    sl.BackupRunning = true;
                    sl.Add("[Backup] Backup programmato di tutti i server: tocca a questo.");
                    try
                    {
                        string path = Backup.Run(sl.Cfg, sl.Proc, s => sl.Add("[Backup] " + s));
                        sl.Add("[Backup] Completato: " + Path.GetFileName(path) + " (" + FmtSize(new FileInfo(path).Length) + ")");
                    }
                    catch (Exception ex) { sl.Add("[Backup] Errore: " + ex.Message); }
                    finally { sl.BackupRunning = false; }
                }
                UI(RefreshBackups);
            });
        }

        void Schedule(ServerSlot sl, string hm)
        {
            var c = sl.Cfg;
            if (!c.Installed) return;
            bool allNow = gcfg.BackupAllEnabled && TimesToday(gcfg.BackupAllWeek, DateTime.Now).Contains(hm);   // lo fa già il backup di tutti
            if (c.BackupEnabled && hm == c.BackupTime && !allNow) RunBackup(sl, true);
            if (c.DailyRestart && sl.Proc.IsRunning)
            {
                if (hm == MinusMinutes(c.RestartTime, 5)) sl.Proc.SendCommand("say Il server si riavvierà tra 5 minuti.");
                if (hm == MinusMinutes(c.RestartTime, 1)) sl.Proc.SendCommand("say Il server si riavvierà tra 1 minuto!");
                if (hm == c.RestartTime && !sl.BackupRunning)
                {
                    sl.Add("[Manager] Riavvio programmato.");
                    RestartSlot(sl);
                }
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            var running = slots.Where(x => x.Proc.IsRunning).ToList();
            if (!reallyExit && running.Count > 0)
            {
                if (e.CloseReason == CloseReason.WindowsShutDown || e.CloseReason == CloseReason.TaskManagerClosing)
                {
                    // Spegnimento di Windows: salva i mondi il più in fretta possibile (tutti insieme)
                    foreach (var r in running) { r.Proc.StopRequested = true; r.Proc.SendCommand("stop"); }
                    var sw = Stopwatch.StartNew();
                    foreach (var r in running) r.Proc.WaitForExit(Math.Max(1000, 25000 - (int)sw.ElapsedMilliseconds));
                }
                else
                {
                    string what = running.Count == 1 ? "Il server '" + running[0].Cfg.DisplayName + "' è acceso." : running.Count + " server sono accesi.";
                    var r = MessageBox.Show(this,
                        what + "\n\nSì = ferma i server (salvando i mondi) ed esci\n" +
                        "No = nascondi la finestra, i server restano accesi\nAnnulla = torna indietro",
                        "MineServer Manager", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                    e.Cancel = true;
                    if (r == DialogResult.No) { WindowState = FormWindowState.Minimized; return; }
                    if (r == DialogResult.Cancel) return;
                    Enabled = false;
                    Text = "MineServer Manager - arresto dei server in corso...";
                    Task.Run(() =>
                    {
                        foreach (var x in running) x.Proc.Stop();
                        UI(() => { reallyExit = true; Close(); });
                    });
                    return;
                }
            }
            timer.Stop();
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnWindowsThemeChanged;
            Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            NativeAwake.Release();
            foreach (var sl in slots)
            {
                sl.Sleeping = false;
                try { sl.Wake.Stop(); } catch { }
            }
            try { playit.Stop(); } catch { }
            try { RestoreOriginalPlan(); } catch { }   // non fa niente se il piano non era stato cambiato
            if (e.CloseReason != CloseReason.WindowsShutDown && prio.LoweredCount > 0)
            {
                prio.Enabled = false;
                try { prio.RestoreAll(); } catch { }
            }
            tray.Visible = false;
            tray.Dispose();
            base.OnFormClosing(e);
        }
    }
}
