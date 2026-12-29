using System;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

namespace BolletteDiCasa
{
    // Richieste a Google fatte dal programma (non dalla pagina): usano le impostazioni di rete di Windows
    static class Rete
    {
        public static string Google(string url, string metodo, string chiave, string corpo, string secondi)
        {
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            if (!url.StartsWith("https://generativelanguage.googleapis.com/"))
                return js.Serialize(new { errore = "indirizzo non permesso" });
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            int sec; if (!int.TryParse(secondi, out sec) || sec < 5) sec = 25;
            try
            {
                var rq = (HttpWebRequest)WebRequest.Create(url);
                rq.Method = string.IsNullOrEmpty(metodo) ? "GET" : metodo;
                rq.Timeout = sec * 1000; rq.ReadWriteTimeout = sec * 1000;
                rq.Headers["x-goog-api-key"] = chiave ?? "";
                rq.UserAgent = "BolletteDiCasa-PC";
                if (!string.IsNullOrEmpty(corpo))
                {
                    var b = Encoding.UTF8.GetBytes(corpo);
                    rq.ContentType = "application/json";
                    rq.ContentLength = b.Length;
                    using (var st = rq.GetRequestStream()) st.Write(b, 0, b.Length);
                }
                HttpWebResponse rs;
                try { rs = (HttpWebResponse)rq.GetResponse(); }
                catch (WebException we) when (we.Response is HttpWebResponse) { rs = (HttpWebResponse)we.Response; }
                using (rs)
                using (var rd = new StreamReader(rs.GetResponseStream(), Encoding.UTF8))
                    return js.Serialize(new { status = (int)rs.StatusCode, testo = rd.ReadToEnd() });
            }
            catch (WebException we) when (we.Status == WebExceptionStatus.Timeout)
            {
                return js.Serialize(new { status = 408, testo = "{\"error\":{\"message\":\"Google non ha risposto entro " + sec + " secondi\"}}" });
            }
            catch (Exception e)
            {
                return js.Serialize(new { errore = e.Message });
            }
        }
    }
}
