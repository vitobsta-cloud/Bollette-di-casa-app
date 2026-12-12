using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace BolletteDiCasa
{
    /// <summary>
    /// L'interfaccia si aggiorna da GitHub come sul telefono: si scarica index.html, se è cambiato
    /// resta "in attesa" e la pagina mostra "Aggiorna ora".
    /// </summary>
    static class Aggiornamenti
    {
        static string Base => "https://raw.githubusercontent.com/vitobsta-cloud/Bollette-di-casa-app/" + Cartelle.Ramo + "/app/src/main/assets/www/";
        static string FileAttuale => Path.Combine(Cartelle.Web, "index.html");
        static string FileInAttesa => Path.Combine(Cartelle.Web, "pending.html");
        static string FileIncluso => Path.Combine(Cartelle.WebIncluso, "index.html");
        static DateTime ultimo = DateTime.MinValue;
        static volatile bool inCorso;

        /// <summary>Ultimo problema nello scaricare l'aggiornamento ("" se è andato bene).</summary>
        public static string UltimoErrore = "";

        static Aggiornamenti()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        }

        class Client : WebClient
        {
            protected override WebRequest GetWebRequest(Uri address)
            {
                var r = base.GetWebRequest(address);
                r.Timeout = 30000;
                if (r is HttpWebRequest h) { h.ReadWriteTimeout = 30000; h.UserAgent = "BolletteDiCasa-PC/" + Cartelle.Versione; }
                return r;
            }
        }

        static byte[] Scarica(string url)
        {
            using (var w = new Client())
            {
                w.Headers[HttpRequestHeader.CacheControl] = "no-cache";
                return w.DownloadData(url + "?t=" + DateTime.UtcNow.Ticks);
            }
        }

        /// <summary>"v1.38" → 1038 (per confrontare le versioni dell'interfaccia).</summary>
        public static int NumeroVersione(string html)
        {
            var m = Regex.Match(html ?? "", "const VERSIONE = \"v(\\d+)\\.(\\d+)\"");
            return m.Success ? int.Parse(m.Groups[1].Value) * 1000 + int.Parse(m.Groups[2].Value) : 0;
        }

        static string LeggiTesto(string p) { try { return File.Exists(p) ? File.ReadAllText(p, Encoding.UTF8) : ""; } catch { return ""; } }

        /// <summary>All'avvio: se l'interfaccia inclusa nel programma è più nuova di quella scaricata, si usa quella inclusa.</summary>
        public static void ScegliLaPiuNuova()
        {
            int incl = NumeroVersione(LeggiTesto(FileIncluso));
            if (incl == 0) return;
            try
            {
                if (File.Exists(FileAttuale) && NumeroVersione(LeggiTesto(FileAttuale)) < incl) File.Delete(FileAttuale);
                if (File.Exists(FileInAttesa) && NumeroVersione(LeggiTesto(FileInAttesa)) <= incl) File.Delete(FileInAttesa);
            }
            catch { }
        }

        static byte[] Attuale()
        {
            var p = File.Exists(FileAttuale) ? FileAttuale : FileIncluso;
            return File.Exists(p) ? File.ReadAllBytes(p) : null;
        }

        /// <summary>Controlla GitHub (al massimo ogni 10 minuti, se non è forzato). Se forzato, dice com'è andata alla pagina.</summary>
        public static void Controlla(Finestra f, bool forza)
        {
            if (inCorso || (!forza && DateTime.Now - ultimo < TimeSpan.FromMinutes(10))) return;
            ultimo = DateTime.Now;
            inCorso = true;
            Task.Run(() =>
            {
                string esito;
                try
                {
                    var dati = Scarica(Base + "index.html");
                    var html = Encoding.UTF8.GetString(dati);
                    if (dati.Length < 20000 || !html.Contains("AndroidBridge") || !html.Contains("</html>"))
                        throw new Exception("il file scaricato da GitHub non è completo");
                    UltimoErrore = "";
                    var att = Attuale();
                    int vNuova = NumeroVersione(html), vAtt = att == null ? 0 : NumeroVersione(Encoding.UTF8.GetString(att));
                    if (att != null && (att.SequenceEqual(dati) || (vNuova > 0 && vNuova < vAtt)))
                    {
                        try { File.Delete(FileInAttesa); } catch { }
                        esito = "uguale";
                    }
                    else
                    {
                        Directory.CreateDirectory(Cartelle.Web);
                        File.WriteAllBytes(FileInAttesa, dati);
                        esito = "nuova";
                        f.Esegui("window.onWebUpdate && window.onWebUpdate()");
                    }
                }
                catch (Exception e)
                {
                    var msg = e is WebException we && we.Response == null ? "GitHub non risponde (" + we.Status + ")" : e.Message;
                    UltimoErrore = "Aggiornamento non scaricato: " + msg + ".";
                    esito = "errore";
                }
                finally { inCorso = false; }
                if (forza) f.Esegui("window.onControlloAggiornamenti && window.onControlloAggiornamenti(" + Cartelle.Json.Serialize(esito) + "," + Cartelle.Json.Serialize(UltimoErrore) + ")");
            });
        }

        public static string InAttesa() => LeggiTesto(FileInAttesa);

        public static bool Applica()
        {
            if (!File.Exists(FileInAttesa)) return false;
            if (File.Exists(FileAttuale)) File.Delete(FileAttuale);
            File.Move(FileInAttesa, FileAttuale);
            return true;
        }

        /// <summary>Aggiorna un altro file dell'interfaccia (per esempio pdfjs/pdf.min.js).</summary>
        public static string Risorsa(string nome)
        {
            if (string.IsNullOrWhiteSpace(nome) || nome.Contains("..")) throw new ArgumentException("Nome non valido");
            var dati = Scarica(Base + nome.Replace('\\', '/'));
            var p = Path.Combine(Cartelle.Web, nome.Replace('/', '\\'));
            Directory.CreateDirectory(Path.GetDirectoryName(p));
            File.WriteAllBytes(p, dati);
            return "ok";
        }
    }
}
