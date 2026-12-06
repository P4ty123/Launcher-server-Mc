using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace MineServer
{
    /// <summary>Cosa c'è scritto nel level.dat di un mondo.</summary>
    public class WorldInfo
    {
        public string Folder;          // cartella con level.dat
        public string Name = "";       // nome del mondo (LevelName)
        public string Version = "";    // versione di Minecraft con cui è stato salvato l'ultima volta (es. 1.20.1)
        public int DataVersion;
        public bool Forge;             // salvato con Forge/NeoForge (level.dat ha "fml"/"forge")
    }

    /// <summary>Importa un mondo (single player o di un altro server) nella cartella di un server.</summary>
    public static class WorldImport
    {
        /// <summary>Trova la cartella con level.dat: quella scelta o, se dentro ce n'è una sola, quella.</summary>
        public static string FindWorldFolder(string chosen)
        {
            if (File.Exists(Path.Combine(chosen, "level.dat"))) return chosen;
            try
            {
                var subs = Directory.GetDirectories(chosen).Where(d => File.Exists(Path.Combine(d, "level.dat"))).ToList();
                if (subs.Count == 1) return subs[0];
            }
            catch { }
            return null;
        }

        public static WorldInfo Read(string folder)
        {
            var w = new WorldInfo();
            w.Folder = folder;
            w.Name = Path.GetFileName(folder);
            try
            {
                var root = Nbt.ReadGzip(Path.Combine(folder, "level.dat"));
                var data = Nbt.C(root, "Data");
                if (data != null)
                {
                    w.Name = (Nbt.S(data, "LevelName") ?? w.Name);
                    w.Version = Nbt.S(Nbt.C(data, "Version"), "Name") ?? "";
                    object dv;
                    if (data.TryGetValue("DataVersion", out dv) && dv is int) w.DataVersion = (int)dv;
                }
                w.Forge = root.ContainsKey("fml") || root.ContainsKey("forge") || root.ContainsKey("neoforge") ||
                          (data != null && (data.ContainsKey("fml") || data.ContainsKey("forge")));
            }
            catch { }
            return w;
        }

        /// <summary>Confronta due versioni ("1.20.1", "26.3"): -1, 0, 1; null se non si capisce (snapshot...).</summary>
        public static int? Compare(string a, string b)
        {
            var pa = Parts(a); var pb = Parts(b);
            if (pa == null || pb == null) return null;
            for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
            {
                int x = i < pa.Length ? pa[i] : 0, y = i < pb.Length ? pb[i] : 0;
                if (x != y) return x < y ? -1 : 1;
            }
            return 0;
        }

        static int[] Parts(string v)
        {
            if (string.IsNullOrEmpty(v)) return null;
            var s = v.Split('.');
            var r = new int[s.Length];
            for (int i = 0; i < s.Length; i++) if (!int.TryParse(s[i], out r[i])) return null;
            return r;
        }

        /// <summary>
        /// Copia il mondo in serverDir/levelName. Un mondo già presente viene rinominato (levelName-vecchio-data), mai cancellato.
        /// Per Paper copia anche le cartelle _nether/_the_end se accanto al mondo scelto ci sono.
        /// </summary>
        public static string Install(WorldInfo w, string serverDir, string levelName, bool paper, Action<string> log)
        {
            string stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm");
            string dest = Path.Combine(serverDir, levelName);
            if (string.Equals(Path.GetFullPath(w.Folder).TrimEnd('\\', '/'), Path.GetFullPath(dest).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                throw new Exception("hai scelto la cartella del mondo che il server usa già");
            string moved = null;
            foreach (var suffix in new[] { "", "_nether", "_the_end" })
            {
                string d = dest + suffix;
                if (!Directory.Exists(d)) continue;
                string old = d + "-vecchio-" + stamp;
                Directory.Move(d, old);
                if (suffix == "") moved = old;
                log("Il mondo che c'era (" + Path.GetFileName(d) + ") è stato rinominato in " + Path.GetFileName(old) + ".");
            }
            log("Copio il mondo \"" + w.Name + "\"...");
            CopyDir(w.Folder, dest);
            if (paper)
            {
                string parent = Path.GetDirectoryName(w.Folder), baseName = Path.GetFileName(w.Folder);
                foreach (var suffix in new[] { "_nether", "_the_end" })
                {
                    string src = Path.Combine(parent ?? "", baseName + suffix);
                    if (Directory.Exists(src)) { log("Copio anche " + baseName + suffix + "..."); CopyDir(src, dest + suffix); }
                }
            }
            log("Mondo copiato in " + dest + ".");
            return moved;
        }

        static void CopyDir(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (var f in Directory.GetFiles(src))
            {
                string n = Path.GetFileName(f);
                if (n.Equals("session.lock", StringComparison.OrdinalIgnoreCase)) continue;
                File.Copy(f, Path.Combine(dst, n), true);
            }
            foreach (var d in Directory.GetDirectories(src)) CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
        }
    }

    /// <summary>Lettore NBT minimo (formato dei file di Minecraft): tiene compound, stringhe e numeri interi.</summary>
    public static class Nbt
    {
        public static Dictionary<string, object> ReadGzip(string file)
        {
            using (var fs = File.OpenRead(file))
            using (var gz = new GZipStream(fs, CompressionMode.Decompress))
            using (var ms = new MemoryStream())
            {
                gz.CopyTo(ms);
                ms.Position = 0;
                var r = new BinaryReader(ms);
                byte type = r.ReadByte();
                if (type != 10) throw new Exception("level.dat non valido");
                Str(r);
                return Compound(r, 0);
            }
        }

        public static Dictionary<string, object> C(Dictionary<string, object> d, string key)
        {
            object o;
            return d != null && d.TryGetValue(key, out o) ? o as Dictionary<string, object> : null;
        }

        public static string S(Dictionary<string, object> d, string key)
        {
            object o;
            return d != null && d.TryGetValue(key, out o) ? o as string : null;
        }

        static short I16(BinaryReader r) { var b = r.ReadBytes(2); return (short)((b[0] << 8) | b[1]); }
        static int I32(BinaryReader r) { var b = r.ReadBytes(4); return (b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3]; }

        static string Str(BinaryReader r)
        {
            int len = (ushort)I16(r);
            return Encoding.UTF8.GetString(r.ReadBytes(len));
        }

        static Dictionary<string, object> Compound(BinaryReader r, int depth)
        {
            if (depth > 64) throw new Exception("NBT troppo annidato");
            var d = new Dictionary<string, object>();
            while (true)
            {
                byte t = r.ReadByte();
                if (t == 0) return d;
                string name = Str(r);
                d[name] = Payload(r, t, depth);
            }
        }

        static object Payload(BinaryReader r, byte t, int depth)
        {
            switch (t)
            {
                case 1: return (int)r.ReadByte();
                case 2: return (int)I16(r);
                case 3: return I32(r);
                case 4: r.ReadBytes(8); return null;
                case 5: r.ReadBytes(4); return null;
                case 6: r.ReadBytes(8); return null;
                case 7: r.ReadBytes(Math.Max(0, I32(r))); return null;
                case 8: return Str(r);
                case 9:
                    {
                        byte et = r.ReadByte();
                        int n = I32(r);
                        for (int i = 0; i < n; i++) Payload(r, et, depth + 1);
                        return null;
                    }
                case 10: return Compound(r, depth + 1);
                case 11: r.ReadBytes(Math.Max(0, I32(r)) * 4); return null;
                case 12: r.ReadBytes(Math.Max(0, I32(r)) * 8); return null;
                default: throw new Exception("NBT: tipo " + t + " sconosciuto");
            }
        }
    }
}
