using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

namespace StormAdvisor
{
    public enum Kind { Cornerstone, Blueprint, Order, Newcomers }

    /// <summary>Lit l'état de la partie dans les services du jeu.</summary>
    public class GameReader
    {
        static readonly string[] Hubs = { "GameMB", "Serviceable", "SO", "MB", "GameServices", "WorldMB" };
        Dictionary<string, object> effects, buildings, goods, orders, races;
        public readonly Dictionary<string, int> LastObjectives = new Dictionary<string, int>();   // pour le diagnostic
        public readonly List<string> Notes = new List<string>();

        public object Svc(string name)
        {
            foreach (var h in Hubs) { var t = Refl.FindType(h); if (t == null) continue; var v = Refl.GetStatic(t, name); if (v != null) return v; }
            return null;
        }
        public object Settings { get { return Svc("Settings"); } }

        public bool InGame
        {
            get
            {
                var t = Refl.FindType("GameMB"); if (t == null) return false;
                var v = Refl.GetStatic(t, "IsGameActive");
                return v is bool ? (bool)v : Svc("StateService") != null;
            }
        }

        static Dictionary<string, object> Index(object list)
        {
            var d = new Dictionary<string, object>();
            foreach (var m in Refl.Items(list)) { var n = Refl.NameOf(m); if (n != null) d[n] = m; }
            return d;
        }
        // Un index vide n'est pas mémorisé : les réglages peuvent ne pas être encore chargés.
        Dictionary<string, object> Cached(ref Dictionary<string, object> d, params string[] names)
        {
            if (d != null) return d;
            var x = Index(Refl.Get(Settings, names));
            if (x.Count > 0) d = x;
            return x;
        }
        public Dictionary<string, object> Effects { get { return Cached(ref effects, "effects", "Effects"); } }
        public Dictionary<string, object> Buildings { get { return Cached(ref buildings, "Buildings", "buildings"); } }
        public Dictionary<string, object> Goods { get { return Cached(ref goods, "Goods", "goods"); } }
        public Dictionary<string, object> Orders { get { return Cached(ref orders, "orders", "Orders"); } }
        public Dictionary<string, object> Races { get { return Cached(ref races, "Races", "races"); } }

        public object Model(string name)
        {
            object m;
            if (Effects.TryGetValue(name, out m) || Buildings.TryGetValue(name, out m) || Goods.TryGetValue(name, out m) || Orders.TryGetValue(name, out m) || Races.TryGetValue(name, out m)) return m;
            return null;
        }

        readonly Dictionary<string, string> labels = new Dictionary<string, string>();
        public void ClearLabels() { labels.Clear(); }   // la langue a pu changer
        public string Label(string name)
        {
            string s; if (labels.TryGetValue(name, out s)) return s;
            var m = Model(name);
            BuildingInfo b;
            s = m != null ? Refl.Display(m) : Db.Buildings.TryGetValue(name, out b) ? b.English : Regex.Replace(name, @"^\[[^\]]*\]\s*", "");
            return labels[name] = s;
        }

        // ------------------------------------------------------------------ Contexte
        public Ctx ReadContext()
        {
            Notes.Clear();
            var c = new Ctx { Label = Label };
            var state = Svc("StateService");
            var bs = Svc("BuildingsService");

            var list = Refl.Get(bs, "Buildings", "buildings");
            foreach (var b in Refl.Items(list))
            {
                var n = BuildingName(b); if (n == null || n.Contains("Ruined")) continue;   // ruines de clairière
                int k; c.Built.TryGetValue(n, out k); c.Built[n] = k + 1;
            }
            c.BuildingsKnown = c.Built.Count > 0;
            Notes.Add("Bâtiments construits : " + (c.BuildingsKnown ? string.Join(", ", c.Built.Select(x => x.Key + "×" + x.Value).ToArray()) : "NON LUS"));

            // Plans obtenus : on ne lit que les listes de noms de l'état « Content ».
            var content = Refl.Get(state, "Content", "content");
            if (content != null)
                foreach (var f in Refl.Fields(content.GetType()))
                    if (Regex.IsMatch(f.Name, "building|blueprint", RegexOptions.IgnoreCase) && !Regex.IsMatch(f.Name, "lock(ed)?B|removed|blocked", RegexOptions.IgnoreCase))
                        foreach (var x in Refl.Items(SafeGet(f, content))) { var n = x as string ?? BuildingName(x); if (n != null && Db.Buildings.ContainsKey(n)) c.Unlocked.Add(n); }
            Notes.Add("Plans obtenus : " + (c.Unlocked.Count > 0 ? string.Join(", ", c.Unlocked.ToArray()) : "NON LUS"));

            ReadRaces(c, state);
            Notes.Add("Espèces : " + (c.Races.Count > 0 ? string.Join(", ", c.Races.Select(x => x.Key + "×" + x.Value).ToArray()) : "NON LUES"));
            ReadFulfilled(c, state);
            Notes.Add("Besoins remplis : " + (c.Fulfilled.Count > 0 ? string.Join(" ; ", c.Fulfilled.Select(r => r.Key + " = " + string.Join(", ", r.Value.Select(n => n.Key + " " + (100 * n.Value).ToString("0") + "%").ToArray())).ToArray()) : "NON LUS"));
            ReadGoods(c, state);
            Notes.Add("Stocks : " + (c.GoodsKnown ? c.Goods.Count + " produits" : "NON LUS"));

            var y = Refl.Num(Refl.Get(Svc("CalendarService"), "Year")); if (y.HasValue) c.Year = (int)y.Value;
            var hs = Svc("HostilityService"); var h = Refl.Num(Refl.Get(hs, "Level", "HostilityLevel", "level"));
            var hst = Refl.Get(state, "Hostility", "hostility"); h = h ?? Refl.Num(Refl.Get(hst, "level", "Level", "hostilityLevel"));
            if (h.HasValue) c.Hostility = (int)h.Value;
            var rs = Svc("ReputationService"); var rst = Refl.Get(state, "Reputation", "reputation");
            c.Impatience = Refl.Num(Refl.Get(rs, "ReputationPenalty", "reputationPenalty", "Penalty")) ?? Refl.Num(Refl.Get(rst, "reputationPenalty", "penalty", "ReputationPenalty"));
            // Objectifs de victoire et de défaite : noms voisins acceptés, sinon les valeurs usuelles (18 et 14).
            c.Reputation = Refl.Num(Refl.Get(rs, "Reputation")) ?? Refl.Num(Refl.Get(rst, "reputation"));
            c.ReputationGoal = Refl.NumLike(rs, "^GetReputationToWin$");
            c.ImpatienceMax = Refl.NumLike(rs, "^GetReputationPenaltyToLoo?se$");   // surtout pas GetPenaltyLeftToLoose, qui donne ce qu'il reste
            if (!(c.ReputationGoal >= 5)) c.ReputationGoal = null; if (!(c.ImpatienceMax >= 5)) c.ImpatienceMax = null;
            Notes.Add(string.Format("Réputation {0}/{1}, impatience max {2}", c.Reputation.HasValue ? c.Reputation.ToString() : "?", c.ReputationGoal.HasValue ? c.ReputationGoal.ToString() : "? (18 supposé)", c.ImpatienceMax.HasValue ? c.ImpatienceMax.ToString() : "? (14 supposé)"));
            ReadHomes(c, list); Notes.Add("Places de logement : " + (c.Homes.HasValue ? c.Homes.ToString() : "NON LUES"));
            try { ReadBiome(c, state); } catch (Exception e) { c.SoilLevel = null; Notes.Add("Fertilité : erreur " + e.Message); }
            try { ReadMap(c, state); } catch (Exception e) { c.MapKnown.Clear(); c.Nodes.Clear(); Notes.Add("Carte : erreur " + e.Message); }
            Notes.Add("Carte découverte : " + (c.MapKnown.Count == 0 ? "NON LUE" : string.Join("+", c.MapKnown.ToArray()) + " ; terre fertile " + c.FertileSoil + " ; " + string.Join(", ", c.Nodes.Select(x => x.Key + " " + x.Value[0] + " petits " + x.Value[1] + " grands").ToArray())));
            Notes.Add(string.Format("Année {0}, hostilité {1}, impatience {2}", c.Year.HasValue ? c.Year.ToString() : "?", c.Hostility.HasValue ? c.Hostility.ToString() : "?", c.Impatience.HasValue ? c.Impatience.ToString() : "?"));
            return c;
        }

        void ReadHomes(Ctx c, object buildings)
        {
            int total = 0; bool any = false;
            foreach (var b in Refl.Items(buildings))
            {
                var model = Refl.Get(b, "BuildingModel", "Model", "model"); var places = Refl.Num(Refl.Get(model, "housingPlaces"));
                if (!places.HasValue || places <= 0) continue;
                any = true;
                if (Equals(Refl.Get(Refl.Get(b, "BuildingState", "state", "State"), "finished", "isFinished"), false)) continue;   // chantier
                var live = Refl.NumLike(b, "^GetHousingPlaces$");   // améliorations comprises, si lisible
                total += (int)(live ?? places.Value);
            }
            // Aucune maison trouvée : c'est un vrai zéro seulement si le jeu expose bien ce champ.
            if (any || Buildings.Values.Any(m => Refl.Get(m, "housingPlaces") != null)) c.Homes = total;
        }

        // ------------------------------------------------------------------ Carte
        static string Cell(object v)
        {
            if (v == null || v is string) return null;
            var x = Refl.Num(Refl.Get(v, "x")); var y = Refl.Num(Refl.Get(v, "y")); return x.HasValue && y.HasValue ? (int)x.Value + ":" + (int)y.Value : null;
        }
        static string CellOf(object o)
        {
            foreach (var h in new[] { o, Refl.Get(o, "State", "state") }) { var c = Cell(Refl.Get(h, "Field", "field", "position")); if (c != null) return c; }
            return Cell(o);
        }
        static IEnumerable<object> Members(object svc)
        {
            if (svc == null) yield break;
            foreach (var f in Refl.Fields(svc.GetType()))
            {
                var v = SafeGet(f, svc); var d = v as IDictionary;
                if (d != null) { foreach (var x in Refl.Items(d)) yield return x; if (d.Count > 0 && !Refl.Items(d).Any(x => CellOf(x) != null)) foreach (var x in d.Keys.Cast<object>().ToList()) yield return x; }
                else if (v is IEnumerable && !(v is string)) foreach (var x in Refl.Items(v)) yield return x;
            }
        }

        /// <summary>
        /// Gisements, étangs, filons et terre fertile des zones DÉCOUVERTES seulement. Sans la liste des clairières et de leur
        /// état, on ne lit rien : le mod ne doit jamais trahir le contenu d'une clairière fermée.
        /// </summary>
        void ReadMap(Ctx c, object state)
        {
            var hidden = new HashSet<string>(); int glades = 0;
            foreach (var host in new[] { Refl.Get(state, "Glades", "glades"), Svc("GladesService"), Refl.Get(state, "World", "Map") })
            {
                if (glades > 0) break;
                var items = host is IEnumerable ? Refl.Items(host) : Members(host);
                foreach (var g in items.Take(500))
                {
                    var st = Refl.Get(g, "wasDiscovered", "isDiscovered", "discovered") != null ? g : Refl.Get(g, "State", "state");
                    var seen = Refl.Get(st, "wasDiscovered", "isDiscovered", "discovered"); if (!(seen is bool)) continue;
                    var cells = Refl.Items(Refl.Get(st, "fields", "Fields")).Select(Cell).Where(x => x != null).ToList(); if (cells.Count == 0) continue;
                    glades++; if (!(bool)seen) hidden.UnionWith(cells);
                }
            }
            if (glades == 0) return;
            foreach (var kv in Refl.Statics(Refl.FindType("GameMB"), new Regex("Deposit|Ore(s)?Service|Lake|Grass|Fertile")))
            {
                string kind = Regex.IsMatch(kv.Key, "Deposit") ? "Deposit" : kv.Key.Contains("Lake") ? "Lake" : kv.Key.Contains("Ore") ? "Ore" : "Grass";
                var done = new HashSet<string>(); int seenNodes = 0, named = 0;
                foreach (var o in Members(kv.Value))
                {
                    var cell = CellOf(o); if (cell == null) continue;
                    c.MapKnown.Add(kind);
                    if (hidden.Contains(cell) || !done.Add(cell)) continue;
                    if (kind == "Grass") { c.FertileSoil++; continue; }
                    var st = Refl.Get(o, "State", "state");
                    if (Refl.Num(Refl.Get(st, "chargesLeft")) <= 0) continue;   // épuisé
                    seenNodes++;
                    var model = Refl.Get(o, "Model", "model"); if (model is string) model = NodeModel((string)model); if (model == null) continue;
                    var found = Refl.Scan(model, 3, null).Goods.Keys.ToList(); if (found.Count > 0) named++;
                    var size = Refl.Get(model, "type");
                    bool big = size is Enum ? size.ToString() != "Small" : Regex.IsMatch(Refl.NameOf(model) ?? "", "Big|Large|Infinite|Giant");
                    foreach (var g in found) Node(c, g, big || kind == "Ore");
                }
                // Des gisements vus mais sans produit lisible : on ne sait rien, donc on ne pénalise rien.
                if (seenNodes > 0 && named == 0) c.MapKnown.Remove(kind);
            }
            if (!c.MapKnown.Contains("Grass")) ReadGrass(c, state, hidden);
        }
        // Secours si le texte du jeu est illisible (valeurs du wiki, nom interne de la carte).
        static readonly Dictionary<string, int> BiomeSoil = new Dictionary<string, int> {
            { "Royal Woodlands", 2 }, { "Cursed Royal Woodlands", 2 }, { "Coral Forest", 2 }, { "Moorlands", 2 }, { "Sealed Biome", 2 }, { "Bay", 2 }, { "Wasteland", 2 },
            { "The Marshlands", 1 }, { "Cave", 1 }, { "Poro Biome", 0 } };

        /// <summary>Fertilité annoncée au joueur : texte de la carte, puis modificateurs de région.</summary>
        void ReadBiome(Ctx c, object state)
        {
            object biome = null;
            foreach (var h in new[] { Svc("BiomeService"), Svc("BiomService"), Refl.Get(state, "Conditions", "conditions") }.Where(x => x != null))
            {
                var b = Refl.Get(h, "CurrentBiome", "currentBiome", "Biome", "biome");
                if (b is string) Index(Refl.Get(Settings, "biomes")).TryGetValue((string)b, out b);
                if (b == null || b is string) b = Refl.Fields(h.GetType()).Select(f => SafeGet(f, h)).FirstOrDefault(v => v != null && v.GetType().Name == "BiomeModel");
                if (b != null) { biome = b; break; }
            }
            var active = new HashSet<string>(); int left = 4000;
            foreach (var h in new[] { "Conditions", "Effects", "Perks", "World" }.Select(n => Refl.Get(state, n)).Concat(new[] { Svc("ConditionsService"), Svc("PerksService") }))
                Collect(h, 3, active, ref left);
            string key, mod, name = Refl.NameOf(biome); c.SoilLevel = SoilOf(biome, active, out key, out mod);
            Notes.Add("Fertilité annoncée : carte " + (name ?? "?") + ", texte " + (key == "" ? "?" : key) + ", modificateur " + mod + " (" + active.Count + " noms lus) → " + (c.SoilLevel.HasValue ? c.SoilLevel.ToString() : "NON LUE"));
        }
        public int? SoilOf(object biome, HashSet<string> active, out string key, out string mod)
        {
            int? level = null; string name = Refl.NameOf(biome); key = Refl.Get(Refl.Get(biome, "soilGrade"), "key", "Key") as string ?? "";
            var m = Regex.Match(key, "SoilGrade_?(None|No|Small|Low|Medium|Average|Big|Large|High|Rich)", RegexOptions.IgnoreCase); int lvl;
            if (m.Success) { string g = m.Groups[1].Value.ToLowerInvariant(); level = g.StartsWith("no") ? 0 : g == "small" || g == "low" ? 1 : g == "medium" || g == "average" ? 2 : 3; }
            else if (name != null && BiomeSoil.TryGetValue(name, out lvl)) level = lvl;
            mod = active.Any(x => x.Contains("NoGrass")) ? "NoGrass" : active.Any(x => x.Contains("AdditionalGrass")) ? "AdditionalGrass" : "-";
            if (mod == "NoGrass") level = 0; else if (mod == "AdditionalGrass") level = Math.Min(3, (level ?? 2) + 1);
            return level;
        }
        /// <summary>Noms (textes et modèles) contenus dans un petit objet du jeu, en nombre borné.</summary>
        static void Collect(object o, int depth, HashSet<string> found, ref int left)
        {
            if (o == null || left-- <= 0) return;
            var s = o as string; if (s != null) { found.Add(s); return; }
            var n = Refl.IsGame(o.GetType()) ? Refl.NameOf(o) : null; if (n != null) { found.Add(n); return; }
            if (depth <= 0 || o is Delegate) return;
            var d = o as IDictionary; if (d != null) { foreach (var k in d.Keys.Cast<object>().ToList()) { Collect(k, depth - 1, found, ref left); Collect(d[k], depth - 1, found, ref left); } return; }
            var e = o as IEnumerable; if (e != null) { foreach (var x in e.Cast<object>().ToList()) Collect(x, depth - 1, found, ref left); return; }
            if (!Refl.IsGame(o.GetType())) return;
            foreach (var f in Refl.Fields(o.GetType())) if (f.FieldType == typeof(string) || !f.FieldType.IsValueType) Collect(SafeGet(f, o), depth - 1, found, ref left);
        }

        /// <summary>La terre fertile est un type de case (FieldType.Grass) de la grille du terrain.</summary>
        void ReadGrass(Ctx c, object state, HashSet<string> hidden)
        {
            foreach (var host in new[] { Svc("MapService"), Refl.Get(state, "Map", "map"), Refl.Get(state, "World", "world") }.Where(h => h != null))
                foreach (var h in new[] { host }.Concat(Refl.Fields(host.GetType()).Select(f => SafeGet(f, host)).Where(v => v != null && Refl.IsGame(v.GetType()))))
                    foreach (var f in Refl.Fields(h.GetType()))
                    {
                        var grid = SafeGet(f, h); int n = 0, soil = 0;
                        foreach (var kv in Grid(grid))
                        {
                            var t = kv.Value is Enum ? kv.Value : Refl.Get(kv.Value, "Type", "type") ?? Refl.Get(Refl.Get(kv.Value, "State", "state"), "Type", "type");
                            if (!(t is Enum) || t.GetType().Name != "FieldType") { if (++n > 50 && soil == 0 && !c.MapKnown.Contains("Grass")) break; continue; }
                            c.MapKnown.Add("Grass");
                            if (t.ToString() == "Grass" && !hidden.Contains(kv.Key)) soil++;
                        }
                        if (c.MapKnown.Contains("Grass")) { c.FertileSoil = soil; return; }
                    }
        }
        static IEnumerable<KeyValuePair<string, object>> Grid(object g)
        {
            var a = g as Array; var d = g as IDictionary;
            if (a != null && a.Rank == 2)
            {
                for (int x = 0; x < a.GetLength(0); x++) for (int y = 0; y < a.GetLength(1); y++) { var v = a.GetValue(x, y); if (v != null) yield return new KeyValuePair<string, object>(x + ":" + y, v); }
            }
            else if (a != null && a.Rank == 1 && a.GetType().GetElementType().IsArray)
            {
                for (int x = 0; x < a.Length; x++) { var r = a.GetValue(x) as Array; if (r == null || r.Rank != 1) continue; for (int y = 0; y < r.Length; y++) { var v = r.GetValue(y); if (v != null) yield return new KeyValuePair<string, object>(x + ":" + y, v); } }
            }
            else if (d != null) foreach (var k in d.Keys.Cast<object>().ToList()) { var cell = Cell(k); if (cell != null && d[k] != null) yield return new KeyValuePair<string, object>(cell, d[k]); }
        }

        Dictionary<string, object> nodeModels;
        object NodeModel(string name)
        {
            if (nodeModels == null) { nodeModels = new Dictionary<string, object>(); foreach (var l in new[] { "ResourcesDeposits", "Lakes", "Ore" }) foreach (var x in Index(Refl.Get(Settings, l))) nodeModels[x.Key] = x.Value; }
            object m; return nodeModels.TryGetValue(name, out m) ? m : null;
        }
        static void Node(Ctx c, string good, bool big) { int[] v; if (!c.Nodes.TryGetValue(good, out v)) c.Nodes[good] = v = new int[2]; v[big ? 1 : 0]++; }

        static object SafeGet(FieldInfo f, object o) { try { return f.GetValue(o); } catch { return null; } }

        public static string BuildingName(object b)
        {
            if (b == null) return null;
            if (Refl.IsKind(b, "BuildingModel")) return Refl.NameOf(b);
            var m = Refl.Get(b, "BuildingModel", "Model", "model");
            var s = m as string ?? (m != null ? Refl.NameOf(m) : null);
            if (s != null) return s;
            var st = Refl.Get(b, "BuildingState", "state", "State");
            return Refl.Get(st, "model", "buildingModel") as string;
        }

        void ReadRaces(Ctx c, object state)
        {
            var vs = Svc("VillagersService");
            foreach (var n in new[] { "Races", "races", "RacesVillagers", "villagersByRace" })
            {
                var d = Refl.Get(vs, n) as IDictionary; if (d == null) continue;
                foreach (var k in d.Keys.Cast<object>().ToList())
                {
                    var name = k as string ?? Refl.NameOf(k);
                    if (name == null || !Db.Races.ContainsKey(name)) continue;
                    var num = Refl.Num(d[k]); int count = num.HasValue ? (int)num.Value : Refl.Items(d[k]).Count();
                    if (count > 0) c.Races[name] = count;
                }
                if (c.Races.Count > 0) return;
            }
            // Sinon : compter les états d'habitants (StateService.Actors).
            var actors = Refl.Get(state, "Actors", "actors"); if (actors == null) return;
            Dictionary<string, int> best = null;
            foreach (var f in Refl.Fields(actors.GetType()))
            {
                if (!Regex.IsMatch(f.Name, "villager|actor", RegexOptions.IgnoreCase)) continue;
                var tally = new Dictionary<string, int>();
                foreach (var v in Refl.Items(SafeGet(f, actors)))
                {
                    if (v is string) break;
                    var r = Refl.Get(v, "race", "Race", "raceName") as string;
                    if (r == null || !Db.Races.ContainsKey(r)) continue;
                    if (Equals(Refl.Get(v, "isDead", "isAlive"), true) && Refl.Get(v, "isAlive") == null) continue;
                    int k; tally.TryGetValue(r, out k); tally[r] = k + 1;
                }
                if (tally.Count > 0 && (best == null || tally.Values.Sum() > best.Values.Sum())) best = tally;
            }
            if (best != null) c.Races = best;
        }

        /// <summary>Le jeu note pour chaque habitant la liste de ses besoins remplis (VillagerState.needsfulfilled).</summary>
        static void ReadFulfilled(Ctx c, object state)
        {
            var count = new Dictionary<string, int>();
            foreach (var v in Refl.Items(Refl.Get(Refl.Get(state, "Actors", "actors"), "villagers")))
            {
                var race = Refl.Get(v, "race") as string;
                if (race == null || !Db.Races.ContainsKey(race) || Equals(Refl.Get(v, "isAlive"), false)) continue;
                int k; count.TryGetValue(race, out k); count[race] = k + 1;
                Dictionary<string, float> d; if (!c.Fulfilled.TryGetValue(race, out d)) c.Fulfilled[race] = d = new Dictionary<string, float>();
                foreach (var n in Refl.Items(Refl.Get(v, "needsfulfilled")).Select(x => x as string ?? Refl.NameOf(x)).Where(x => x != null).Distinct())
                { float q; d.TryGetValue(n, out q); d[n] = q + 1; }
            }
            foreach (var r in c.Fulfilled) foreach (var n in r.Value.Keys.ToList()) r.Value[n] /= count[r.Key];
        }

        void ReadGoods(Ctx c, object state)
        {
            var svc = Svc("StorageService");
            var hosts = new[] { svc, Refl.Get(svc, "Main", "main", "Storage"), Svc("GoodsService") };
            foreach (var host in hosts)
            {
                if (host == null) continue;
                foreach (var m in new[] { "GetAmount", "GetGoodAmount", "CountGoods" })
                {
                    bool any = false;
                    foreach (var g in Db.Goods)
                    {
                        var n = Refl.Num(Refl.Call(host, m, g)); if (!n.HasValue) break;
                        any = true; if (n.Value > 0) c.Goods[g] = (int)n.Value;
                    }
                    if (any) { c.GoodsKnown = true; return; }
                }
            }
            // Sinon : le plus gros dictionnaire produit -> quantité des entrepôts.
            foreach (var root in new[] { svc, Refl.Get(state, "Buildings", "buildings") })
            {
                foreach (var o in Refl.FindObjects(root, 4, new Regex("Storage|GoodsCollection")))
                {
                    var d = Refl.Scan(o, 3, f => Regex.IsMatch(f.Name, "good", RegexOptions.IgnoreCase)).Goods;
                    if (d.Count > 0 && d.Values.Sum() > c.Goods.Values.Sum()) c.Goods = d;
                }
                if (c.Goods.Count > 0) { c.GoodsKnown = true; return; }
            }
        }

        // ------------------------------------------------------------------ Choix proposés
        /// <summary>Piliers réellement proposés (CornerstonesService.Picks). null = service illisible.</summary>
        public HashSet<string> CornerstoneOptions()
        {
            var picks = Refl.Get(Svc("CornerstonesService"), "Picks", "picks");
            if (picks == null) return null;
            var r = new HashSet<string>();
            foreach (var p in Refl.Items(picks)) foreach (var o in Refl.Items(Refl.Get(p, "options", "Options"))) { var s = o as string ?? Refl.NameOf(o); if (s != null) r.Add(s); }
            return r;
        }

        public List<object> NewcomerGroups()
        {
            var rx = new Regex("^Newcomer.*Group");
            foreach (var root in new[] { Svc("StateService"), Svc("NewcomersService") })
            {
                var l = root == null ? new List<object>() : Refl.FindObjects(root, 4, rx).Where(o => Refl.Scan(o, 4, null).Races.Count > 0).ToList();
                if (l.Count > 0) return l;
            }
            return new List<object>();
        }

        // ------------------------------------------------------------------ Notation d'un objet proposé
        public Rating Rate(object o, Kind kind, Scorer s)
        {
            if (o == null) return null;
            var str = o as string;
            if (str != null)
            {
                object m;
                if (kind == Kind.Order) { if (!Orders.TryGetValue(str, out m)) return null; }
                else if (kind == Kind.Blueprint) { if (!Buildings.TryGetValue(str, out m) && !Effects.TryGetValue(str, out m)) return null; }
                else if (!Effects.TryGetValue(str, out m) && !Buildings.TryGetValue(str, out m)) return null;
                o = m;
            }
            Rating r = null;
            if (Refl.IsKind(o, "BuildingModel")) { r = s.Building(Refl.NameOf(o)); r.Title = Refl.Display(o); }
            else if (Refl.IsKind(o, "EffectModel")) r = RateEffect(o, s);
            else if (kind == Kind.Newcomers)
            {
                var f = Refl.Scan(o, 4, null);
                if (f.Races.Count > 0) { r = s.Newcomers(f); r.Title = string.Join(" + ", f.Races.Select(x => x.Value + " " + Label(x.Key)).ToArray()); }
            }
            else if (kind == Kind.Order) r = RateOrder(o, s);
            else if (kind == Kind.Blueprint)
            {
                var f = Refl.Scan(o, 1, null);
                if (f.Buildings.Count == 1) { var n = f.Buildings.First(); r = s.Building(n); r.Title = Label(n); }
            }
            return r;
        }

        Rating RateEffect(object o, Scorer s)
        {
            Rating r;
            var n = Refl.NameOf(o);
            if (o.GetType().Name == "BuildingEffectModel")
            {
                var b = BuildingName(Refl.Get(o, "building", "Building", "buildingModel"));
                if (b != null) { r = s.Building(b); r.Title = Label(b); return r; }
            }
            var rar = Refl.Get(o, "rarity", "Rarity");
            r = s.Effect(n, rar != null ? rar.ToString() : null, Refl.Scan(o, 3, null));
            r.Title = Refl.Display(o);
            return r;
        }

        static readonly Regex RewardF = new Regex("reward", RegexOptions.IgnoreCase), GoalF = new Regex("logic|objective|goal|requirement", RegexOptions.IgnoreCase);

        Rating RateOrder(object o, Scorer s)
        {
            object model = Refl.IsKind(o, "OrderModel") ? o : null;
            if (model == null)
            {
                var m = Refl.Get(o, "model", "Model", "orderModel");
                model = Refl.IsKind(m, "OrderModel") ? m : null;
                if (model == null && m is string) Orders.TryGetValue((string)m, out model);
            }
            if (model == null) return null;

            // Objectifs : un ordre peut avoir plusieurs variantes selon la difficulté (setIndex).
            var goal = new Facts(); var objective = Refl.NameOf(model) ?? "";
            var idx = Refl.Num(Refl.Get(o, "setIndex"));
            foreach (var f in Refl.Fields(model.GetType()))
            {
                if (!GoalF.IsMatch(f.Name)) continue;
                var v = SafeGet(f, model); if (v == null || v is string) continue;
                var items = Refl.Items(v).ToList();
                if (idx.HasValue && items.Count > (int)idx.Value && Regex.IsMatch(f.Name, "sets?$", RegexOptions.IgnoreCase)) v = items[(int)idx.Value];
                Merge(goal, Refl.Scan(new[] { v }, 6, null));
                foreach (var l in Refl.Items(Refl.Get(v, "logics")))
                    objective += " | " + Regex.Replace(l.GetType().Name, "(?<=[a-z])(?=[A-Z])", " ") + (Equals(Refl.Get(l, "forbiddenOnly"), true) ? " (Forbidden)" : Equals(Refl.Get(l, "dangerousOnly"), true) ? " (Dangerous Glade)" : "");
            }

            var rewards = new List<Rating>(); var rg = new Facts();
            foreach (var src in new[] { o, model })
            {
                foreach (var f in Refl.Fields(src.GetType()))
                {
                    if (!RewardF.IsMatch(f.Name)) continue;
                    var v = SafeGet(f, src);
                    foreach (var x in Refl.Items(v).DefaultIfEmpty(v)) AddReward(x, s, rewards, rg);
                }
                if (rewards.Count > 0 || rg.Goods.Count > 0) break;   // les récompenses de ce choix priment sur le modèle
            }
            var timed = Equals(Refl.Get(model, "canBeFailed", "isTimed"), true) || (Refl.Num(Refl.Get(model, "timeToFail")) ?? 0) > 0 && Equals(Refl.Get(model, "canBeFailed"), true);
            var r = s.Order(goal, rewards, rg, timed, objective);
            LastObjectives[objective] = 1;
            r.Title = Refl.Display(model);
            return r;
        }


        void AddReward(object x, Scorer s, List<Rating> rewards, Facts rg)
        {
            var n = x as string; object m = x;
            if (n != null && !Effects.TryGetValue(n, out m)) return;
            if (m != null && !Refl.IsKind(m, "EffectModel")) m = Refl.Get(m, "effect", "Effect");   // rewards1[].effect
            if (m == null || !Refl.IsKind(m, "EffectModel")) return;
            var t = m.GetType().Name;
            if (t.StartsWith("GoodsEffect")) { Merge(rg, Refl.Scan(m, 3, null)); return; }
            if (t == "BuildingEffectModel" || Db.Effects.ContainsKey(Refl.NameOf(m) ?? "")) { rewards.Add(RateEffect(m, s)); return; }
            if (t.IndexOf("Reputation", StringComparison.Ordinal) >= 0) return;   // commune à tous les ordres
            var f = Refl.Scan(m, 3, null); if (f.Goods.Count > 0) Merge(rg, f);
        }

        static void Merge(Facts a, Facts b)
        {
            foreach (var x in b.Races) a.Races[x.Key] = Math.Max(x.Value, a.Races.ContainsKey(x.Key) ? a.Races[x.Key] : 0);
            foreach (var x in b.Goods) a.Goods[x.Key] = Math.Max(x.Value, a.Goods.ContainsKey(x.Key) ? a.Goods[x.Key] : 0);
            a.Buildings.UnionWith(b.Buildings); a.Effects.UnionWith(b.Effects);
        }
    }
}
