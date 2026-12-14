using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace BolletteDiCasa
{
    /// <summary>
    /// Lettura del testo di una foto (o di una pagina di PDF scansionato) con il riconoscimento di Windows,
    /// gratis e senza internet. Restituisce lo stesso JSON del telefono: {righe, blocchi, pagine}.
    /// </summary>
    static class Lettura
    {
        static OcrEngine Motore()
        {
            OcrEngine e = null;
            try
            {
                var it = new Language("it");
                if (OcrEngine.IsLanguageSupported(it)) e = OcrEngine.TryCreateFromLanguage(it);
            }
            catch { }
            e = e ?? OcrEngine.TryCreateFromUserProfileLanguages();
            if (e == null)
                throw new InvalidOperationException("Windows non ha la lettura del testo in italiano: apri Impostazioni di Windows → Ora e lingua → Lingua → Italiano → Opzioni e installa «Riconoscimento ottico dei caratteri», oppure usa «Acquisizione con Google».");
            return e;
        }

        public static string Dati(byte[] immagine) => Task.Run(() => DatiAsync(immagine)).GetAwaiter().GetResult();

        public static string Righe(byte[] immagine)
        {
            var o = Cartelle.Json.Deserialize<Dictionary<string, object>>(Dati(immagine));
            return Convert.ToString(o["righe"]);
        }

        class Linea { public int i; public double x, y, w, h; public string t; }

        static async Task<string> DatiAsync(byte[] immagine)
        {
            var motore = Motore();
            using (var ms = new MemoryStream(immagine))
            {
                var dec = await BitmapDecoder.CreateAsync(ms.AsRandomAccessStream()).AsTask();
                uint w = dec.PixelWidth, h = dec.PixelHeight, max = OcrEngine.MaxImageDimension;
                double k = Math.Min(1.0, Math.Min((double)max / w, (double)max / h));
                var tr = new BitmapTransform { ScaledWidth = (uint)(w * k), ScaledHeight = (uint)(h * k), InterpolationMode = BitmapInterpolationMode.Fant };
                var bmp = await dec.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, tr,
                    ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage).AsTask();
                var res = await motore.RecognizeAsync(bmp).AsTask();

                var linee = new List<Linea>();
                int n = 0;
                foreach (var l in res.Lines)
                {
                    var ws = l.Words;
                    if (ws.Count == 0) continue;
                    double x = ws.Min(q => q.BoundingRect.X), y = ws.Min(q => q.BoundingRect.Y);
                    double x2 = ws.Max(q => q.BoundingRect.X + q.BoundingRect.Width), y2 = ws.Max(q => q.BoundingRect.Y + q.BoundingRect.Height);
                    linee.Add(new Linea { i = n++, x = x, y = y, w = x2 - x, h = y2 - y, t = l.Text });
                }

                // "riquadro per riquadro": le righe nell'ordine in cui le legge Windows
                var blocchi = string.Join("\n", linee.Select(l => l.t));

                // "per righe": le scritte alla stessa altezza diventano una riga sola (etichetta a sinistra, valore a destra)
                var righe = new List<List<Linea>>();
                double hMed = linee.Count > 0 ? linee.Select(l => l.h).OrderBy(v => v).ElementAt(linee.Count / 2) : 10;
                foreach (var l in linee.OrderBy(l => l.y + l.h / 2))
                {
                    var c = l.y + l.h / 2;
                    var r = righe.LastOrDefault();
                    if (r != null && Math.Abs(r.Average(q => q.y + q.h / 2) - c) < hMed * 0.6) r.Add(l);
                    else righe.Add(new List<Linea> { l });
                }
                var testoRighe = string.Join("\n", righe.Select(r => string.Join("  ", r.OrderBy(q => q.x).Select(q => q.t))));

                var pagina = new Dictionary<string, object> {
                    {"w", (int)(w * k)}, {"h", (int)(h * k)},
                    {"linee", linee.Select(l => new object[] { l.i, (int)l.x, (int)l.y, (int)l.w, (int)l.h, l.t }).ToList()} };
                return Cartelle.Json.Serialize(new Dictionary<string, object> {
                    {"righe", testoRighe}, {"blocchi", blocchi}, {"pagine", new List<object> { pagina }} });
            }
        }
    }
}
