using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace BolletteDiCasa
{
    /// <summary>
    /// Copia di tutto l'archivio in un file zip (Esporta tutto) e ripresa da quello zip (Importa tutto).
    /// Importa tutto aggiunge solo i file che mancano: non cancella e non sovrascrive mai niente.
    /// </summary>
    static class Copia
    {
        static void Avanza(Finestra f, string cosa, int n, int tot) =>
            f.Esegui("window.onProgressoCopia&&window.onProgressoCopia(" + Cartelle.Json.Serialize(cosa) + "," + n + "," + tot + ")");

        static List<string> TuttiIFile(string radice)
        {
            var l = new List<string>(); var pila = new Stack<string>(); pila.Push(radice);
            while (pila.Count > 0)
            {
                var d = pila.Pop();
                foreach (var x in new DirectoryInfo(d).EnumerateFileSystemInfos())
                {
                    if (Archivio.Salta(x.Name)) continue;
                    if ((x.Attributes & FileAttributes.Directory) != 0) pila.Push(x.FullName); else l.Add(x.FullName);
                }
            }
            l.Sort(StringComparer.OrdinalIgnoreCase);
            return l;
        }

        static bool Dentro(string percorso, string radice)
        {
            var p = Path.GetFullPath(percorso).TrimEnd('\\') + "\\";
            return p.StartsWith(radice.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        }

        // ---------- Esporta tutto ----------

        public static string Esporta(Finestra f, string destinazione)
        {
            var radice = Archivio.RadiceCollegata();
            if (Dentro(destinazione, radice)) throw new IOException("Non salvare la copia dentro la cartella dell'archivio: scegli una chiavetta, un altro disco o Documenti.");
            Avanza(f, "Cerco i file", 0, 0);
            var files = TuttiIFile(radice);
            if (files.Count == 0) throw new IOException("L'archivio è vuoto: non c'è niente da copiare.");
            long byt = 0;
            var tmp = destinazione + ".parziale";
            if (File.Exists(tmp)) File.Delete(tmp);
            using (var fs = new FileStream(tmp, FileMode.Create))
            using (var z = new ZipArchive(fs, ZipArchiveMode.Create, false, Encoding.UTF8))
            {
                for (int i = 0; i < files.Count; i++)
                {
                    var rel = files[i].Substring(radice.Length).TrimStart('\\').Replace('\\', '/');
                    var ext = Path.GetExtension(rel).ToLowerInvariant();
                    // PDF e foto sono già compressi: si copiano così come sono (più veloce)
                    var livello = ext == ".json" || ext == ".csv" || ext == ".txt" ? CompressionLevel.Optimal : CompressionLevel.NoCompression;
                    var e = z.CreateEntry(rel, livello);
                    try { e.LastWriteTime = File.GetLastWriteTime(files[i]); } catch { }
                    using (var src = File.OpenRead(files[i]))
                    using (var dst = e.Open()) { src.CopyTo(dst); byt += src.Length; }
                    if (i % 5 == 0 || i == files.Count - 1) Avanza(f, "Copio", i + 1, files.Count);
                }
            }
            if (File.Exists(destinazione)) File.Delete(destinazione);
            File.Move(tmp, destinazione);
            int bollette = files.Count(p => Path.GetFileName(p).Equals("bolletta.json", StringComparison.OrdinalIgnoreCase));
            int ricevute = files.Count(p => Path.GetFileName(p).StartsWith("ricevuta", StringComparison.OrdinalIgnoreCase));
            return Cartelle.Json.Serialize(new Dictionary<string, object> {
                { "file", destinazione }, { "documenti", files.Count }, { "bollette", bollette }, { "ricevute", ricevute }, { "mb", Math.Round(byt / 1048576.0, 1) } });
        }

        // ---------- Importa tutto ----------

        static string zipScelto;

        /// <summary>Percorso sicuro dentro l'archivio ("Casa/Ente - Tipo/2026/x/bolletta.pdf"), oppure null se da saltare.</summary>
        static string Sicuro(string nome)
        {
            var p = (nome ?? "").Replace('\\', '/').Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length == 0) return null;
            if (p.Any(x => x == "." || x == ".." || x.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || x.Contains(":") || Archivio.Salta(x))) return null;
            return string.Join("\\", p);
        }

        class Voce { public ZipArchiveEntry e; public string rel, dest; public bool nuovo; }

        static List<Voce> Voci(ZipArchive z, string radice)
        {
            var l = new List<Voce>();
            foreach (var e in z.Entries)
            {
                if (e.FullName.EndsWith("/") || e.FullName.EndsWith("\\")) continue;
                var rel = Sicuro(e.FullName); if (rel == null) continue;
                var dest = radice + "\\" + rel;
                l.Add(new Voce { e = e, rel = rel, dest = dest, nuovo = !File.Exists(dest) });
            }
            return l;
        }

        public static string Analizza(Finestra f, string percorso)
        {
            var radice = Archivio.RadiceCollegata();
            if (Dentro(percorso, radice)) throw new IOException("Lo zip è dentro la cartella dell'archivio: spostalo prima su Documenti o su una chiavetta.");
            Avanza(f, "Controllo lo zip", 0, 0);
            using (var z = new ZipArchive(File.OpenRead(percorso), ZipArchiveMode.Read, false, Encoding.UTF8))
            {
                var voci = Voci(z, radice);
                if (!voci.Any(v => Path.GetFileName(v.rel).Equals("bolletta.json", StringComparison.OrdinalIgnoreCase)))
                    throw new IOException("Questo zip non sembra una copia di «Bollette di casa»: dentro non ci sono bollette.");
                var perCasa = new SortedDictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);   // [bollette nuove, documenti nuovi, ricevute nuove]
                foreach (var v in voci.Where(x => x.nuovo))
                {
                    var parti = v.rel.Split('\\');
                    var casa = parti.Length > 1 ? parti[0] : "(impostazioni dell'archivio)";
                    if (!perCasa.ContainsKey(casa)) perCasa[casa] = new int[3];
                    var nome = parti[parti.Length - 1];
                    if (nome.Equals("bolletta.json", StringComparison.OrdinalIgnoreCase)) perCasa[casa][0]++;
                    else if (nome.StartsWith("ricevuta", StringComparison.OrdinalIgnoreCase)) perCasa[casa][2]++;
                    else perCasa[casa][1]++;
                }
                zipScelto = percorso;
                return Cartelle.Json.Serialize(new Dictionary<string, object> {
                    { "zip", percorso }, { "totale", voci.Count }, { "nuovi", voci.Count(v => v.nuovo) }, { "gia", voci.Count(v => !v.nuovo) },
                    { "case", perCasa.Select(k => new Dictionary<string, object> { { "casa", k.Key }, { "bollette", k.Value[0] }, { "documenti", k.Value[1] }, { "ricevute", k.Value[2] } }).ToList() } });
            }
        }

        public static string Applica(Finestra f)
        {
            if (zipScelto == null || !File.Exists(zipScelto)) throw new IOException("Scegli di nuovo lo zip da importare.");
            var radice = Archivio.RadiceCollegata();
            int copiati = 0, saltati = 0;
            using (var z = new ZipArchive(File.OpenRead(zipScelto), ZipArchiveMode.Read, false, Encoding.UTF8))
            {
                var voci = Voci(z, radice);
                for (int i = 0; i < voci.Count; i++)
                {
                    var v = voci[i];
                    if (File.Exists(v.dest)) { saltati++; continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(v.dest));
                    try
                    {
                        // CreateNew: se nel frattempo il file è comparso, non viene toccato
                        using (var src = v.e.Open())
                        using (var dst = new FileStream(v.dest, FileMode.CreateNew)) src.CopyTo(dst);
                        try { File.SetLastWriteTime(v.dest, v.e.LastWriteTime.DateTime); } catch { }
                        copiati++;
                    }
                    catch (IOException) when (File.Exists(v.dest)) { saltati++; }
                    if (i % 5 == 0 || i == voci.Count - 1) Avanza(f, "Aggiungo", i + 1, voci.Count);
                }
            }
            zipScelto = null;
            return Cartelle.Json.Serialize(new Dictionary<string, object> { { "copiati", copiati }, { "saltati", saltati } });
        }
    }
}
