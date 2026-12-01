using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace GanttRicette
{
    class Attivita
    {
        public string Nome { get; set; }
        public int Durata { get; set; }
        public List<string> NomiPredecessori { get; } = new List<string>();
        public List<Attivita> Predecessori { get; } = new List<Attivita>();
        public List<Attivita> Successori { get; } = new List<Attivita>();

        public int ES { get; set; } // Early Start
        public int EF { get; set; } // Early Finish
        public int LS { get; set; } // Late Start
        public int LF { get; set; } // Late Finish

        public int Margine => LS - ES;      // slack
        public bool Critica => Margine == 0; // sul percorso critico
    }

    class Program
    {
        const string UnitaTempo = "giorni";

        static void Main(string[] args)
        {
            string percorsoInput = args.Length > 0 ? args[0] : "input.txt";
            string percorsoHtml = "gantt.html";

            try
            {
                List<Attivita> attivita = LeggiFile(percorsoInput);
                List<Attivita> ordine = OrdinaTopologicamente(attivita);
                int durataTotale = Calcola(ordine);

                StampaTabella(attivita, durataTotale);

                File.WriteAllText(percorsoHtml, CreaHtml(attivita, durataTotale), Encoding.UTF8);
                Console.WriteLine();
                Console.WriteLine("Diagramma salvato in: " + Path.GetFullPath(percorsoHtml));
                ApriNelBrowser(percorsoHtml);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException)
            {
                Console.WriteLine("Errore: " + ex.Message);
            }
        }

        // ---------------------------------------------------------------
        // 1. Lettura del file: prima riga = N, poi N righe "nome predecessori durata"
        //    predecessori separati da virgola; "-" (oppure []) = nessun predecessore
        // ---------------------------------------------------------------
        static List<Attivita> LeggiFile(string percorso)
        {
            string[] righe = File.ReadAllLines(percorso)
                .Select(r => r.Trim())
                .Where(r => r.Length > 0 && !r.StartsWith("#"))
                .ToArray();

            if (righe.Length == 0)
                throw new InvalidDataException("Il file e' vuoto.");

            if (!int.TryParse(righe[0], out int n) || n <= 0)
                throw new InvalidDataException("La prima riga deve contenere il numero di attivita'.");

            if (righe.Length - 1 < n)
                throw new InvalidDataException("Dichiarate " + n + " attivita', ma nel file ce ne sono solo " + (righe.Length - 1) + ".");

            var lista = new List<Attivita>();
            var perNome = new Dictionary<string, Attivita>(StringComparer.OrdinalIgnoreCase);

            for (int i = 1; i <= n; i++)
            {
                string[] parti = righe[i].Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parti.Length < 3)
                    throw new InvalidDataException("Attivita' " + i + ": formato non valido (atteso: nome predecessori durata).");

                if (!int.TryParse(parti[parti.Length - 1], out int durata) || durata <= 0)
                    throw new InvalidDataException("Attivita' " + i + ": la durata deve essere un intero positivo.");

                var a = new Attivita { Nome = parti[0], Durata = durata };

                string testoPred = string.Join(",", parti.Skip(1).Take(parti.Length - 2));
                string[] elencoPred = testoPred.Replace("[", "").Replace("]", "")
                    .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);

                foreach (string p in elencoPred)
                {
                    string nomePred = p.Trim();
                    if (nomePred != "-" && nomePred.Length > 0 &&
                        !a.NomiPredecessori.Contains(nomePred, StringComparer.OrdinalIgnoreCase))
                        a.NomiPredecessori.Add(nomePred);
                }

                if (perNome.ContainsKey(a.Nome))
                    throw new InvalidDataException("L'attivita' '" + a.Nome + "' e' dichiarata due volte.");

                perNome[a.Nome] = a;
                lista.Add(a);
            }

            // collego predecessori e successori
            foreach (Attivita a in lista)
            {
                foreach (string nomePred in a.NomiPredecessori)
                {
                    if (!perNome.TryGetValue(nomePred, out Attivita pred))
                        throw new InvalidDataException("L'attivita' '" + a.Nome + "' ha un predecessore sconosciuto: '" + nomePred + "'.");

                    a.Predecessori.Add(pred);
                    pred.Successori.Add(a);
                }
            }

            return lista;
        }

        // ---------------------------------------------------------------
        // 2. Ordine topologico: ogni attivita' compare dopo i suoi predecessori
        // ---------------------------------------------------------------
        static List<Attivita> OrdinaTopologicamente(List<Attivita> lista)
        {
            var gradoIngresso = lista.ToDictionary(a => a, a => a.Predecessori.Count);
            var coda = new Queue<Attivita>(lista.Where(a => gradoIngresso[a] == 0));
            var ordine = new List<Attivita>();

            while (coda.Count > 0)
            {
                Attivita a = coda.Dequeue();
                ordine.Add(a);

                foreach (Attivita s in a.Successori)
                {
                    gradoIngresso[s]--;
                    if (gradoIngresso[s] == 0)
                        coda.Enqueue(s);
                }
            }

            if (ordine.Count != lista.Count)
                throw new InvalidDataException("Ci sono dipendenze circolari tra le attivita'.");

            return ordine;
        }

        // ---------------------------------------------------------------
        // 3. Calcolo: passata in avanti (ES, EF) e all'indietro (LF, LS)
        // ---------------------------------------------------------------
        static int Calcola(List<Attivita> ordine)
        {
            // in avanti: ES = max(EF dei predecessori), EF = ES + durata
            foreach (Attivita a in ordine)
            {
                a.ES = a.Predecessori.Count == 0 ? 0 : a.Predecessori.Max(p => p.EF);
                a.EF = a.ES + a.Durata;
            }

            int durataTotale = ordine.Max(a => a.EF);

            // all'indietro: LF = min(LS dei successori), LS = LF - durata
            for (int i = ordine.Count - 1; i >= 0; i--)
            {
                Attivita a = ordine[i];
                a.LF = a.Successori.Count == 0 ? durataTotale : a.Successori.Min(s => s.LS);
                a.LS = a.LF - a.Durata;
            }

            return durataTotale;
        }

        // ---------------------------------------------------------------
        // 4. Stampa in console
        // ---------------------------------------------------------------
        static void StampaTabella(List<Attivita> lista, int durataTotale)
        {
            Console.WriteLine("{0,-26}{1,4}{2,5}{3,5}{4,5}{5,5}{6,9}  {7}",
                "Attivita'", "Dur", "ES", "EF", "LS", "LF", "Margine", "Critica");
            Console.WriteLine(new string('-', 70));

            foreach (Attivita a in lista)
            {
                Console.WriteLine("{0,-26}{1,4}{2,5}{3,5}{4,5}{5,5}{6,9}  {7}",
                    a.Nome, a.Durata, a.ES, a.EF, a.LS, a.LF, a.Margine, a.Critica ? "SI" : "");
            }

            Console.WriteLine();
            Console.WriteLine("Durata totale del progetto: " + durataTotale + " " + UnitaTempo);
            Console.WriteLine("Percorso critico: " + PercorsoCritico(lista));
        }

        static string PercorsoCritico(List<Attivita> lista)
        {
            return string.Join(" -> ", lista.Where(a => a.Critica).OrderBy(a => a.ES).Select(a => a.Nome));
        }

        // ---------------------------------------------------------------
        // 5. Generazione della pagina HTML con il diagramma di Gantt
        // ---------------------------------------------------------------
        const string Css = @"
body { font-family: Arial, sans-serif; margin: 24px; color: #222; }
h1 { font-size: 22px; }
.info { margin-bottom: 16px; font-size: 14px; line-height: 1.5; }
.gantt { min-width: 700px; }
.riga { display: grid; grid-template-columns: 220px 1fr; align-items: center; border-bottom: 1px solid #eee; }
.nome { font-size: 13px; padding: 6px 8px; }
.nome.critica { font-weight: bold; color: #b00020; }
.asse { display: flex; }
.asse div { flex: 1; text-align: center; font-size: 11px; color: #666; padding: 4px 0; }
.pista { position: relative; height: 28px; border-right: 1px solid #ddd;
         background-image: linear-gradient(to right, #ddd 1px, transparent 1px);
         background-size: calc(100% / var(--giorni)) 100%; }
.barra { position: absolute; top: 4px; height: 20px; border-radius: 3px; background: #1976d2;
         color: #fff; font-size: 11px; line-height: 20px; text-align: center; }
.barra.critica { background: #d32f2f; }
.margine { position: absolute; top: 11px; height: 6px;
           background: repeating-linear-gradient(45deg, #bbb, #bbb 3px, #eee 3px, #eee 6px); }
.legenda { display: flex; gap: 20px; margin-top: 16px; font-size: 13px; }
.legenda span::before { content: ''; display: inline-block; width: 16px; height: 10px;
                        margin-right: 6px; vertical-align: middle; }
.l-critica::before { background: #d32f2f; }
.l-normale::before { background: #1976d2; }
.l-margine::before { background: repeating-linear-gradient(45deg, #bbb, #bbb 3px, #eee 3px, #eee 6px); }
";

        static string Pct(int valore, int totale)
        {
            // InvariantCulture: serve il punto decimale (non la virgola) nel CSS
            return (100.0 * valore / totale).ToString("0.###", CultureInfo.InvariantCulture) + "%";
        }

        static string CreaHtml(List<Attivita> lista, int durataTotale)
        {
            var sb = new StringBuilder();

            sb.AppendLine("<!DOCTYPE html>");
            sb.AppendLine("<html lang=\"it\">");
            sb.AppendLine("<head>");
            sb.AppendLine("<meta charset=\"UTF-8\">");
            sb.AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
            sb.AppendLine("<title>Diagramma di Gantt - Sito per ricette</title>");
            sb.AppendLine("<style>");
            sb.AppendLine(Css);
            sb.AppendLine("</style>");
            sb.AppendLine("</head>");
            sb.AppendLine("<body>");
            sb.AppendLine("<h1>Diagramma di Gantt - Sito per ricette</h1>");

            sb.AppendLine("<div class=\"info\">");
            sb.AppendLine("Durata totale: <b>" + durataTotale + " " + UnitaTempo + "</b><br>");
            sb.AppendLine("Percorso critico: " + WebUtility.HtmlEncode(PercorsoCritico(lista).Replace('_', ' ')));
            sb.AppendLine("</div>");

            sb.AppendLine("<div class=\"gantt\" style=\"--giorni:" + durataTotale + "\">");

            // asse del tempo
            sb.AppendLine("<div class=\"riga\"><div class=\"nome\"></div><div class=\"asse\">");
            for (int g = 1; g <= durataTotale; g++)
                sb.AppendLine("<div>" + g + "</div>");
            sb.AppendLine("</div></div>");

            // una riga per attivita'
            foreach (Attivita a in lista)
            {
                string nomeVisibile = WebUtility.HtmlEncode(a.Nome.Replace('_', ' '));
                string classeNome = a.Critica ? "nome critica" : "nome";
                string classeBarra = a.Critica ? "barra critica" : "barra";
                string tooltip = "ES=" + a.ES + "  EF=" + a.EF + "  LS=" + a.LS + "  LF=" + a.LF + "  margine=" + a.Margine;

                sb.AppendLine("<div class=\"riga\">");
                sb.AppendLine("  <div class=\"" + classeNome + "\">" + nomeVisibile + "</div>");
                sb.AppendLine("  <div class=\"pista\">");

                if (a.LF > a.EF)
                {
                    sb.AppendLine("    <div class=\"margine\" style=\"left:" + Pct(a.EF, durataTotale) +
                                  ";width:" + Pct(a.LF - a.EF, durataTotale) + "\"></div>");
                }

                sb.AppendLine("    <div class=\"" + classeBarra + "\" title=\"" + tooltip + "\" style=\"left:" +
                              Pct(a.ES, durataTotale) + ";width:" + Pct(a.Durata, durataTotale) + "\">" +
                              a.Durata + "</div>");
                sb.AppendLine("  </div>");
                sb.AppendLine("</div>");
            }

            sb.AppendLine("</div>");

            sb.AppendLine("<div class=\"legenda\">");
            sb.AppendLine("<span class=\"l-critica\">Attivita' critica (margine 0)</span>");
            sb.AppendLine("<span class=\"l-normale\">Attivita' non critica</span>");
            sb.AppendLine("<span class=\"l-margine\">Margine (puo' slittare senza ritardare il progetto)</span>");
            sb.AppendLine("</div>");

            sb.AppendLine("</body>");
            sb.AppendLine("</html>");

            return sb.ToString();
        }

        static void ApriNelBrowser(string percorso)
        {
            try
            {
                Process.Start(new ProcessStartInfo(Path.GetFullPath(percorso)) { UseShellExecute = true });
            }
            catch (Exception)
            {
                // se non riesce ad aprirlo, il file resta comunque salvato
            }
        }
    }
}
