# MineServer Manager — note per Claude

Programma Windows (C# WinForms, .NET Framework 4.8) che trasforma un PC poco potente in un server Minecraft.
Utente: italiano, non sviluppatore. Due mini PC, entrambi Windows 11 LTSC + ReviOS (niente VBS, niente Defender):
Intel N95 / 16 GB / SSD SATA e Ryzen 5 5600H / 16 GB DDR4-3200 / NVMe 512 GB. Gestisce la RAM da sé.
Uso previsto: modpack fino a ~300 mod (CurseForge e Modrinth), max 3 giocatori.
Rispondi in italiano, semplice e conciso.

## Vincoli tecnici (importanti)
- Si compila con il `csc.exe` di .NET Framework (`COMPILA.bat`): **solo C# 5**. Niente `$"..."`, `?.`, `nameof`,
  `out var`, membri `=>`, inizializzatori di auto-property, `catch ... when`.
- Sorgenti in UTF-8 compilati con `/codepage:65001`. Fine riga CRLF (`.gitattributes`).
- Nessuna dipendenza esterna: JSON con `JavaScriptSerializer` (helper `J` in `Net.cs`), zip con `System.IO.Compression`.
- Il programma salva tutto accanto all'exe (`AppConfig.BaseDir`): config.ini (impostazioni globali, `GlobalConfig`),
  servers/<id>.ini (un file per server, `AppConfig`), server-*/, runtime/ (Java), backup/ (server 1) e backup-<id>/, playit/.
- Installato in `C:\MineServerManager` (cartella con permessi users-modify, così l'aggiornamento non chiede UAC).

## Struttura (src/)
- `MainForm.cs` interfaccia: barra "Server:" in alto + 9 schede (1.6): 0 I miei server, 1 Installa, 2 Console, 3 Impostazioni,
  4 Mod/Plugin, 5 Backup, riavvii e pausa (backup, riavvio programmato, riavvio se crasha, pausa automatica), 6 Giocatori (playit, porte di tutti i server senza IP, whitelist),
  7 Personalizza (barra colori unica, lista server, 5 messaggi con un'anteprima), 8 PC e programma (due colonne: priorità,
  modalità dedicata | energia, Windows, avvio, aggiornamenti, tema). Indice scheda = numero nel titolo. 1-7 = server scelto,
  8 = PC. Impostazioni: righe "tecniche" nascoste (checkbox), motd in sola lettura (si cambia in Personalizza).
  Più server (1.4): `slots` (uno `ServerSlot` per server) e `cur`; `cfg`/`server` sono proprietà = server scelto.
  Codice che lavora su un server preciso usa lo slot (StartSlot/StopSlot/CheckIdle(s)/Schedule(s)/RunBackup(s)...).
  `loadingServer` blocca i salvataggi mentre `LoadCurrentServer()` riempie le schede col server scelto.
- `Installer.cs` versioni e installazione Vanilla/Paper(Fill API v3)/Fabric/Forge/NeoForge, Java Temurin automatico, Modrinth, Geyser.
  NeoForge: build da maven.neoforged.net (API JSON, riserva maven-metadata.xml), `NeoForgeMc` 21.1.x -> 1.21.1, 26.1.0.x -> 26.1;
  solo MC con build stabili. `InstallServer(..., loaderVersion)` per versioni esatte dei modpack.
- `ServerProcess.cs` avvio/arresto, flag di Aikar, riavvio dopo crash, evento `Started` (pid).
  Argomenti di avvio per server (scheda 3, come exaroton): `AppConfig.JvmArgs` + `AikarFlags`. `BuildJvmArgs`: -Xms/-Xmx
  dell'utente sostituiscono la RAM; un altro GC (-XX:+UseZGC...) toglie i flag di Aikar; `CheckArgs` blocca -jar/-cp e token
  senza trattino. Forge/NeoForge: un argomento per riga in user_jvm_args.txt. L'e2e Vanilla parte con argomenti personalizzati.
- `Backup.cs` backup coerenti (save-off/save-all flush/save-on), ripristino; `Props` legge server.properties in condivisione
  (Paper lo tiene aperto).
- `PriorityManager.cs` priorità server (fino a Tempo reale), modalità server dedicato (CPU/IO/memoria di tutti gli altri
  processi abbassate e poi ripristinate), privilegi admin.
- `SystemTweaks.cs` powercfg/firewall/avvio automatico (firewall: `FirewallScript`/`OpenFirewall`, `FirewallOn`/`PortAllowed` leggono
  FirewallPolicy dal registro senza admin; Java solo TCP, UDP solo porte Geyser) (chiave Run o attività pianificata se admin).
- `PlayitAgent.cs` playit.gg: scarica `playitd-windows-x86_64.exe`, claim con un clic nel browser (api.playit.gg
  `/claim/setup` + `/claim/exchange`, agent_type self-managed), crea il tunnel `minecraft-java` (e bedrock) con
  `/tunnels/create`, avvia `playitd --secret ... --socket-path \\.\pipe\mineserver-playitd`.
  La creazione del tunnel dopo l'approvazione NON è testabile in CI (serve un clic umano).
  Regione (Premium, `GlobalConfig.PlayitRegion`, menu nella scheda 6): `alloc = {type:region, data:{region}}` in /tunnels/create;
  "auto" usa /query/region; regione rifiutata (non Premium) -> riprova senza regione (`RegionRejected`). Cambio regione =
  /tunnels/delete + ricrea (l'indirizzo può cambiare). Whitelist per server; "Copia su tutti i server" = `MergeWhitelist`.
  Prima di `/tunnels/create` l'agent va ACCESO: playit.gg conosce la versione dell'agent solo dopo il primo collegamento,
  altrimenti risponde `AgentVersionTooOld` (successo all'utente con la 1.2.0). Claim con version "playit x.y.z".
- `IdleSleep.cs` pausa automatica: `McProto.QueryPlayers` (Server List Ping su 127.0.0.1) conta i giocatori ogni 30 secondi (vuoto da `LastLeave` se c'è);
  vuoto per N minuti → `server.Stop()` e `WakeListener` ascolta su porta Java (stato "in pausa", al login risponde Disconnect
  e sveglia) e su UDP 19132 se Geyser (Pong RakNet, sveglia su Open Connection Request 1). Con white-list solo chi è in
  whitelist.json sveglia. Logica in MainForm: `CheckIdle`/`GoToSleep`/`WakeUp`, flag `sleeping`. Niente pausa se Chunky ha
  scritto nel log negli ultimi 5 minuti.
- `PowerPlan.cs` powercfg: acceso → Prestazioni eccellenti (duplicatescheme e9a42b02..., fallback Prestazioni elevate),
  spento/pausa → Risparmio di energia (ricreato se il sistema modificato l'ha tolto, fallback Bilanciato). GUID salvati in config.ini,
  sospensione/ibernazione a 0 su entrambi, piano originale rimesso alla chiusura (`PowerOriginalGuid`).
  Pausa = Risparmio di energia se `SaverWhenPaused` (opzione nella scheda 8, predefinita sì). `CheckPowerPlan` ogni 2 min
  rimette il piano giusto se qualcuno lo ha cambiato. Ora l'utente NON usa playit (lag senza Premium): usa il suo IP con No-IP (DDNS) + porta aperta sul router.
  Il piano automatico vale SOLO con la Modalità server dedicato attiva (`PowerAutoActive` = AutoPowerPlan && BoostEnabled):
  la casella è grigia senza; spegnendo la modalità dedicata si rimette il piano di prima (richiesta dell'utente).
- `Customize.cs` scheda Personalizza: `McText` (codici "&" → "§" o componenti JSON per tellraw, accettati anche dalle
  26.x), motd in server.properties con escape \uXXXX e \n, logo `server-icon.png` 64x64, anteprime `ServerListPreview`/
  `ChatPreview`. Benvenuto/uscita: MainForm intercetta "<nome> joined/left the game" nel log e manda `tellraw`.
  Messaggi in servers/<id>.ini (WelcomeMsg, LeaveMsg, StartMsg, PauseMotd, PauseTag, WakeMsg); i testi della pausa vanno a
  `WakeListener`. PauseTag ("&9● In pausa") = nome della versione con protocol -1: il gioco lo mostra al posto dei giocatori
  con la X rossa (come "Sleeping" di exaroton); vuoto = 0/0. Pulsante "Magico" (&k); anteprime animate (timer 90 ms).
  Con testo selezionato i pulsanti usano `McText.Wrap`: effetto solo sulla selezione, poi "&r"+stile di prima (`StateAt`).
  La checkbox "Anteprima: com'è in pausa" mostra la voce della lista in pausa.
- `Config.cs` `GlobalConfig` (config.ini + elenco server) e `AppConfig` (profilo). Migrazione: se servers/ è vuota, il vecchio
  config.ini diventa servers/1.ini (`FromLegacy`, AutoStart = StartServerOnLaunch). Id 0 = profilo di prova non salvato.
- `Servers.cs` `ServerSlot` (processo, WakeListener, pausa, cronologia console) e `ServerTools`: porte (25565+, Bedrock
  19132+ stesso scarto), conflitti di porta, porta di Geyser nel suo config.yml all'avvio, `Detect` dei server esistenti,
  RAM del PC. playit: un tunnel per porta locale, indirizzi in playit/indirizzo.txt (25565) e indirizzo-<porta>.txt.
  Updater: il flag di riavvio contiene gli id ("ids:1,3"); un flag delle versioni vecchie vale "*" (primo server).
- `Theme.cs` modalità notte (`GlobalConfig.ThemeMode` auto/light/dark, pulsante "Notte"/"Giorno" nella barra e scheda 8): colora
  ricorsivamente i controlli salvando i colori originali (si torna al chiaro senza riavvio), barra del titolo scura (DWM),
  scrollbar DarkMode_Explorer, `ThemedTabControl` disegna le linguette, intestazioni ListView disegnate a mano.
  `Tag = "keep"` = non toccare (console, anteprime, quadratini colore). `Theme.Readable` schiarisce i colori scuri.
- `Modpacks.cs` import modpack: Modrinth .mrpack (anche cercato dal programma; file con env.server=unsupported saltati,
  overrides + server-overrides), CurseForge server pack (.zip estratto, loader da variables.txt/installer/librerie/mod),
  cartella dell'app CurseForge (minecraftinstance.json, copia mods/config/kubejs...), zip esportato (manifest.json: download
  da www.curseforge.com/api/v1/mods/{p}/files/{f}/download, i bloccati finiscono in mod-da-scaricare-a-mano.txt).
- `ModCheck.cs` mod solo client: metadati (fabric/quilt environment=client, mods.toml clientSideOnly=true), Modrinth per
  SHA-1 (server_side=unsupported), elenco `KnownClient`. Spuntate solo le `Sure` (dichiarate dalla mod); contenuti
  (data/recipes, blockstates...) o entrypoint server = mai proposte (`Note`). Mai cancellate: spostate in mods-disattivate (si rimettono).
  `SuspectsFromCrash`: crash nei primi 10 min con classi client sul server -> propone di toglierle e riaccende.
- `Optimizer.cs` "Ottimizza automaticamente" (scheda 3): profili leggero/bilanciato/qualita/modpack su server.properties e,
  per Paper, paper-world-defaults.yml/spigot.yml/bukkit.yml (`YamlSet` cambia solo chiavi esistenti). Copia degli originali
  in <server>/mineserver-originali (la prima volta), "Ripristina originali". Modpack: pausa 30 min e messaggio 3-4 minuti.
- spark (Console, "Trova cosa fa lag"): integrato in Paper 1.21+, altrimenti installato da Modrinth; `spark profiler start
  --timeout 60`, il link spark.lucko.me viene preso dal log.
- `CpuTemp.cs` temperatura CPU (thread ogni 5 s): LibreHardwareMonitor/OpenHardwareMonitor via WMI (root\\LibreHardwareMonitor)
  o web 8085 data.json (AMD Tctl/Tdie, Intel Package), altrimenti ACPI Thermal Zone (indicativo). Mostrata in Console
  (`TempText` in lblStats), avviso >= 90 °C (`TempAlert`). Serve /r:System.Management.dll in COMPILA.bat.
- `World.cs` "Importa mondo..." (scheda 1): `WorldImport` (level.dat letto con il lettore NBT minimo `Nbt`, versione del mondo
  più nuova del server = rifiuto), copia in <server>/<level-name>, mondo precedente rinominato -vecchio-<data>, Paper copia _nether/_the_end.
- `Updater.cs` aggiornamenti da GitHub Releases (verifica SHA-256 da `digest`, scambio dell'exe, fallback all'installer,
  fallback senza API se 403/429).
- `SelfTest.cs` `--selftest out.txt` (rapidi), `--selftest-e2e Tipo out.txt [versione|linea]` (prova completa),
  `--screenshots dir` (in `MainForm.ScreenshotTour`).
- `Version.cs` numero di versione: lo sostituisce il workflow di rilascio, non toccarlo a mano.

## Workflow GitHub Actions
- `build.yml`: a ogni push compila, test rapidi, installer di prova, prova completa dei 5 tipi (ultima versione; Fabric
  prova anche l'import di un .mrpack vero, Paper anche spark e Ottimizza).
- `compatibilita.yml`: ogni versione Fabric/Forge 1.18–1.21.x e NeoForge 1.20/1.21 (manuale + ogni lunedì).
- `release.yml`: manuale con input `versione` e `novita` (e `test` true/false: l'utente può chiedere di pubblicare senza test) → compila, testa, Inno Setup, pubblica la release.
- `screenshots.yml`: salva gli screenshot in `docs/anteprima/`.
- `prova-gioco.yml`: (manuale) il programma installa e avvia un vanilla, un bot mineflayer (`.github/prova-gioco/bot.js`, offline-mode, op)
  gioca N minuti (`pesante` = /spreadplayers ogni 20 s; `nether` = portale vero avanti/indietro + chest, /execute in ... se il bot non rientra); registra CPU/RAM, log del server, errori di Windows. 1.21.4 6 GB: nessun errore.
Per avviare un workflow da API: `gh api -X POST repos/P4ty123/Launcher-server-Mc/actions/workflows/<file>/dispatches -f ref=main`.
Dopo ogni modifica: aspetta che `build.yml` sia verde prima di pubblicare una release.

## Stato
- Release pubblicate: 1.0.0, 1.1.0 (scheda Amici con playit.gg), 1.2.0 (pausa automatica + piano energetico automatico), 1.2.1 (fix playit AgentVersionTooOld), 1.3.0 (scheda Personalizza), 1.3.1 (ritocchi Personalizza), 1.4.0 (più server), 1.4.1 (modalità notte, risparmio energia in pausa, via istruzioni router), 1.4.2 (Ferma pre-generazione = chunky cancel + confirm), 1.5.0 (NeoForge, importa modpack, mod solo client, spark, Ottimizza), 1.6.0 (interfaccia riordinata in 9 schede), 1.7.0 (porte di tutti i server, ipconfig, whitelist per server e copia, regione playit, piano energetico legato alla modalità dedicata), 1.7.1 (lettere magiche animate, scritta "In pausa" come exaroton), 1.7.2 (effetti solo sulla parte selezionata, pulsante Normale), 1.7.3 (argomenti di avvio personalizzati), 1.7.4 (mod solo client: spuntate solo se dichiarate dalla mod, contenuti/codice server = restano), 1.7.5 (Lithium Fabric/NeoForge, Canary Forge: `InstallTickOptimizer`, mai due insieme, proposta dopo import), 1.7.6 (temperatura CPU nella Console: `CpuTemp`), 1.7.7 (Importa mondo, pubblicata senza test su richiesta), 1.7.8 (righe importanti di server.properties visibili anche su server mai avviato: `PropDefaults`), 1.7.9 (firewall dalla scheda 6: una regola per porta "MineServer TCP/UDP <porta>", questo server o tutti, stato letto dal registro), 1.7.10 (pausa: conta da `LastLeave` = riga "left the game", controllo ogni 30 s), 1.7.11 (`NativeAwake` SetThreadExecutionState con server acceso/in pausa, `KeepAwake`; `OnPowerModeChanged` Resume rimette i WakeListener), 1.7.12 (fix: Riavvia in pausa = StartSlot che libera la porta del WakeListener; `OnServerStarted` chiude la pausa), 1.7.13 (scheda 5 "Tutti i server insieme": `SaveAllTimes` save-all a più orari, `BackupAllTime` backup di tutti in sequenza, `ScheduleAll`/`RunBackupAll`/`ParseTimes`), 1.7.14 (giorni della settimana `SaveAllDays`/`BackupAllDays` "1111111" lun..dom, `DayOn`; `BackupOnPause` per server: backup dopo GoToSleep, WakeUp aspetta la fine del backup)., 1.7.15 (orari per ogni giorno: `SaveAllWeek`/`BackupAllWeek` = 7 gruppi di orari lun..dom separati da "|", migrati da Times+Days con `MakeWeek`; `TimesToday`, pulsante "Copia il lunedì su tutti")., 1.7.16 (modalità dedicata: mai sessione 0 né `IsProcessCritical`, opzione `BoostServices` per includere i servizi; temperatura "? °C (clicca qui)" con `ExplainTemp`). Utente: CRITICAL_PROCESS_DIED sul mini PC dopo 2-3 min di gioco (vanilla 6 GB, modalità dedicata spenta, non ci gioca sopra): probabile hardware/driver, Ryzen/NVMe; Visualizzatore eventi: nessun avviso prima, volmgr 161 (dump non scritto). Dopo cambi manuali di piano + powercfg (ASPM/DISKIDLE/NVMe idle) sembra andare: causa incerta. 1.7.17 (`PowerPlan.DiskSafe`: ASPM 0, DISKIDLE 0, NVMe idle 0 su piani usati/creati, in SetActive e all'avvio del server; Applica = tutti i piani; `WakeListener.Answers` + `CheckWakeListeners` ogni minuto rimette in ascolto la pausa)., 1.7.18 (`PerfPlanKind` ultimate/high: menu "Server acceso:" nella scheda 8, cambio = PowerPerfGuid vuoto + ApplyPowerPlan; pubblicata senza test e senza attendere build). Utente: crash Ryzen tornato anche con riserva DHCP; crash.txt: ancora volmgr 161 senza avvisi, Minidump vuota, ASPM già 0. Disco: CUSU CV3500Q 512GB (fw 24B5A14G, economico DRAM-less) su LTSC 24H2 -> sospetto bug HMB: proposto reg HKLM\SYSTEM\CurrentControlSet\Control\StorPort HmbAllocationPolicy=2 (poi 0), altrimenti cambiare SSD. Poi: HMB 0 non bastava; crash anche scompattando uno zip; SMART pulito (100%, 54 °C, 17 spegnimenti non protetti); l'utente ha ricollocato l'SSD e sembra andare. IP locale fisso 192.168.1.250 (fuori dal DHCP .2-.249). prova-gioco `nether` (portale + chest 10 min): nessun errore. Poi: blocchi totali copiando/scompattando file -> l'utente ha sostituito il CUSU con un SSD Biwin 512 GB e reinstallato Windows LTSC + ReviOS + programma: confermato, era l'SSD (prima si bloccava sempre anche dopo 30 min di gioco). 1.7.19 (`AutoJoin` per server, scheda 5: chi sveglia la pausa resta in "Accesso in corso..." con Login Plugin Request `mineserver:wait` ogni 4 s, poi `WaitAndJoin` rimanda handshake+login al server vero e fa da ponte quando `ServerSlot.Ready` ("Done (...) For help"); 1.13+, max 5 min; il server vede 127.0.0.1; `Wake.Woken` evita che `CheckWakeListeners` riapra la pausa durante l'accensione). 1.7.20 (pausa: `WakeListener.MaxPlayers` = max-players nella lista invece di 0; Ottimizza: Paper 26.x non crea spigot.yml/bukkit.yml, avviso "file al primo avvio" solo se manca paper-world-defaults.yml). 1.7.21 (`ServerProcess.MissingId`/`MissingMods`: righe "[MISSING]" Forge/NeoForge e "which is missing" Fabric -> niente riavvio automatico, `OfferMissingMods` rimette quelle in mods-disattivate o spiega dove prenderle; `SuspectsFromCrash` ignora i log con mod mancanti). Utente: modpack Forge 1.20.1 di 257 mod (HazardModPack) importato senza 11 librerie (create, farmersdelight, geckolib, architectury, terrablender, yungsapi, blueprint, lithostitched, resourcefulconfig, commonnetworking, bucketlib): importato da zip esportato, probabili download rifiutati da CurseForge. 1.7.22 (`TryCurseForge`: 2 tentativi per mod + secondo giro dopo 30 s, poi mod-da-scaricare-a-mano.txt). 1.7.23 (`DoInstall`: server già installato + tipo/cartella diversi -> ChooseOne "Crea un NUOVO server" (consigliato) o "Sostituisci"; prima sostituiva il profilo e il server spariva dall'elenco, file rimasti su disco -> si recupera con "Aggiungi server esistente..."). Utente: vanilla "LeoAndLore" sparita dall'elenco dopo aver installato il modpack. 1.7.24 (scheda 1: menu versione Forge/NeoForge/Fabric `GetLoaderVersions` (Forge da maven-metadata.xml, consigliata dai promos), pulsante "Cambia solo Forge..." = `Installer.ChangeLoader` (solo `InstallLoader` nella stessa cartella, server fermo e non in pausa, `loaderChanging` blocca StartSlot); `AppConfig.LoaderVersion`, `CurrentLoader` la legge anche da LaunchTarget). Utente: modpack Forge 1.20.1 crasha su 47.4.28 con supermartijn642corelib GameDataMixin -> aggiornare la mod o scegliere il Forge del pack. Con Forge 47.4.0 il mixin passa, poi crash Oculus (client) e Forge resta APPESO dopo "Failed to start the minecraft server". 1.7.25 (`ServerProcess.IsFatalStartLine`/`CheckFatal`: "Failed to start..."/"Crash report saved to" -> kill dopo 20 s se ancora vivo, così partono OnExited e `CheckCrashForClientMods`).
- L'utente ha un suo programma che sospende/riattiva il PC a orari scelti da lui (comando esplicito, non timer di inattività): KeepAwake non lo blocca.
- L'utente preferisce pubblicare senza test per modifiche semplici (`-F "inputs[test]=false"`). Dalla 1.7.20: "Pubblica senza altre conferme" = pubblica direttamente dopo build verde, senza chiedere.
- Da verificare dal vivo con l'utente: aggiornamento automatico 1.0.0 → 1.1.0, primo collegamento playit.gg.
- Da verificare dal vivo: pausa automatica + risveglio (anche tramite playit.gg) e cambio piano energetico su ReviOS.
- Da verificare dal vivo (1.4.0): migrazione del server dell'utente a servers/1.ini, secondo server acceso insieme, secondo tunnel playit.
- Da verificare dal vivo (1.4.1): barra del titolo scura su Windows 11 (negli screenshot CI resta chiara), Risparmio di energia in pausa.
- Da verificare dal vivo (1.5.0): import di un modpack grande (~300 mod) da CurseForge, crash con mod client e proposta di toglierla.
- Da verificare dal vivo (1.7.0): regione playit con account Premium (non testabile in CI), /query/region.
- Da verificare dal vivo (1.7.6): temperatura CPU su N95 e Ryzen (ACPI e LibreHardwareMonitor WMI/8085).
