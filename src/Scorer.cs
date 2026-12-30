using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace StormAdvisor
{
    /// <summary>Photo de la partie en cours. Une valeur null = information non lue, donc ignorée.</summary>
    public class Ctx
    {
        public Dictionary<string, int> Races = new Dictionary<string, int>();
        public Dictionary<string, int> Goods = new Dictionary<string, int>();
        public Dictionary<string, int> Built = new Dictionary<string, int>();
        public HashSet<string> Unlocked = new HashSet<string>();
        /// <summary>Espèce -> besoin (nom interne) -> part des habitants chez qui le jeu le compte comme rempli.</summary>
        public Dictionary<string, Dictionary<string, float>> Fulfilled = new Dictionary<string, Dictionary<string, float>>();
        public int? Year, Hostility;
        public float? Impatience, ImpatienceMax, Reputation, ReputationGoal;
        /// <summary>Places de logement construites (null = non lu).</summary>
        public int? Homes;
        /// <summary>Carte découverte : produit -> gisements petits et grands. Known dit quelles familles ont pu être lues (Deposit, Lake, Ore, Grass).</summary>
        public Dictionary<string, int[]> Nodes = new Dictionary<string, int[]>();
        public HashSet<string> MapKnown = new HashSet<string>();
        public int FertileSoil;
        /// <summary>Fertilité annoncée de la carte : 0 aucune, 1 faible, 2 moyenne, 3 élevée ; null si illisible.</summary>
        public int? SoilLevel;
        /// <summary>Ressources de la région choisie, avant la partie ; null si inconnues.</summary>
        public BiomeInfo Region;
        static float Ramp(float x, float from, float to) { return Math.Max(0, Math.Min(1, (x - from) / (to - from))); }
        /// <summary>0 = loin de la victoire, 1 = tout près (réputation).</summary>
        public float Late { get { return Reputation.HasValue ? Ramp(Reputation.Value / Math.Max(1, ReputationGoal ?? 18), 0.5f, 0.85f) : 0; } }
        /// <summary>0 = tranquille, 1 = la Reine est presque à bout (impatience).</summary>
        public float Danger { get { return Impatience.HasValue ? Ramp(Impatience.Value / Math.Max(1, ImpatienceMax ?? 14), 0.45f, 0.8f) : 0; } }
        public bool GoodsKnown, BuildingsKnown;
        /// <summary>Nom interne -> nom dans la langue du jeu.</summary>
        public Func<string, string> Label = n => n;

        public int Population { get { return Races.Values.Sum(); } }
        public int Stock(string g) { int v; return Goods.TryGetValue(g, out v) ? v : 0; }
        public bool Owns(string b) { return Built.ContainsKey(b) || Unlocked.Contains(b); }
        public IEnumerable<BuildingInfo> Owned() { return Db.Buildings.Values.Where(b => Owns(b.Name)); }
    }

    public class Rating
    {
        public float Score;
        public List<KeyValuePair<float, string>> Why = new List<KeyValuePair<float, string>>();
        public string Title;
        /// <summary>Information toujours affichée en premier (fertilité pour une ferme).</summary>
        public string Pinned;
        /// <summary>Place parmi les choix proposés ensemble (1 = meilleur, ex æquo possibles), 0 = seul.</summary>
        public int Rank;
        public bool Personal;
        public Rating(float s) { Score = s; }
        public Rating Add(float d, string why) { Score += d; if (why != null) Why.Add(new KeyValuePair<float, string>(d, why)); return this; }
        public string Grade { get { return ToGrade(Score); } }
        public static string ToGrade(float s) { return s >= 85 ? "S" : s >= 70 ? "A" : s >= 55 ? "B" : s >= 40 ? "C" : s >= 25 ? "D" : "E"; }
        public string Reasons(int max)
        {
            return (Pinned == null ? "" : Pinned + (Why.Count > 0 && max > 0 ? " · " : "")) + string.Join(" · ", Why.OrderByDescending(w => Math.Abs(w.Key)).Take(max).Select(w => (w.Key >= 0 ? "+ " : "– ") + w.Value).ToArray());
        }
        /// <summary>
        /// Départage des choix proposés ensemble : l'écart de chacun avec la médiane est doublé (15 points de plus au maximum),
        /// puis chacun reçoit son rang. L'ordre ne change pas, et les notes imposées par le joueur restent telles quelles.
        /// </summary>
        public static void Compare(IList<Rating> all)
        {
            if (all.Count < 2) return;
            var o = all.Select(r => r.Score).OrderBy(x => x).ToList();
            float mid = (o[(o.Count - 1) / 2] + o[o.Count / 2]) / 2;
            foreach (var r in all.Where(r => !r.Personal)) { r.Score += Math.Max(-15, Math.Min(15, r.Score - mid)); r.Clamp(); }
            foreach (var r in all) r.Rank = 1 + all.Count(x => x.Score > r.Score + 0.5f);
        }
        public Rating Clamp() { Score = Math.Max(0, Math.Min(100, Score)); return this; }
    }

    /// <summary>Ce qu'on a pu lire dans un ordre ou un groupe de nouveaux venus.</summary>
    public class Facts
    {
        public Dictionary<string, int> Races = new Dictionary<string, int>();
        public Dictionary<string, int> Goods = new Dictionary<string, int>();
        public HashSet<string> Buildings = new HashSet<string>();
        public HashSet<string> Effects = new HashSet<string>();
        public bool Empty { get { return Races.Count + Goods.Count + Buildings.Count + Effects.Count == 0; } }
    }

    public class Scorer
    {
        readonly Ctx c;
        readonly Dictionary<string, int> bestGrade = new Dictionary<string, int>();   // produit -> meilleure recette réalisable
        readonly Dictionary<string, float> share = new Dictionary<string, float>();

        static readonly string[] FarmB = { "SmallFarm", "Herb Garden", "Plantation", "Homestead", "Grove", "Brineworks", "Hallowed SmallFarm", "Hallowed Herb Garden", "Clay Pit Workshop", "Greenhouse Workshop" };
        static readonly HashSet<string> Mats = new HashSet<string> { "[Mat Processed] Planks", "[Mat Processed] Bricks", "[Mat Processed] Fabric" };
        const string Water = "[Water]";

        public Scorer(Ctx ctx)
        {
            c = ctx;
            float pop = Math.Max(1, c.Population);
            foreach (var r in c.Races) share[r.Key] = r.Value / pop;
            // Propagation : une recette n'est réalisable que si chaque emplacement a un ingrédient disponible.
            foreach (var g in c.Goods) if (g.Value >= 15) bestGrade[g.Key] = 0;
            bestGrade["[Mat Raw] Wood"] = 1;
            for (bool changed = true; changed;)
            {
                changed = false;
                foreach (var b in c.Owned())
                    foreach (var r in b.Recipes)
                    {
                        int old;
                        bool has = bestGrade.TryGetValue(r.Good, out old);
                        if ((!has || old < r.Grade) && Reach(b, r.Good) && r.Slots.All(s => s.Any(Available))) { bestGrade[r.Good] = r.Grade; changed = true; }
                    }
            }
        }

        static string NodeKind(BuildingInfo b) { return b.Kind == "FishingHut" ? "Lake" : b.Kind == "GathererHut" ? "Deposit" : b.Kind == "Mine" ? "Ore" : null; }
        /// <summary>
        /// Un camp, une hutte ou une mine ne produit que ce que la carte découverte contient (si elle est lue).
        /// Une ferme n'a pas cette limite : la terre fertile est la même partout et accepte toutes les cultures de la ferme.
        /// </summary>
        bool Reach(BuildingInfo b, string good)
        {
            string k = NodeKind(b); int[] v;
            if (k == null || !c.MapKnown.Contains(k)) return true;
            return c.Nodes.TryGetValue(good, out v) && v[0] + (b.Name.StartsWith("Primitive") ? 0 : v[1]) > 0;
        }
        bool Available(string g) { return g.StartsWith(Water) || bestGrade.ContainsKey(g); }
        public bool CanProduce(string g) { int s; return bestGrade.TryGetValue(g, out s) && (s > 0 || c.Owned().Any(b => b.Recipes.Any(r => r.Good == g) && Reach(b, g))); }
        float Share(string race) { float s; return share.TryGetValue(race, out s) ? s : 0; }
        string L(string n) { return c.Label(n) ?? n; }
        static string RaceL(string r) { RaceInfo i; return Db.Races.TryGetValue(r, out i) ? i.Label : r; }
        bool KnowsBuildings { get { return c.BuildingsKnown; } }

        /// <summary>Bonus de moral moyen par habitant si le produit devient disponible.</summary>
        float NeedValue(string good, string offeredService, out string who)
        {
            float v = 0; var names = new List<string>();
            foreach (var r in c.Races.Keys)
            {
                RaceInfo info; if (!Db.Races.TryGetValue(r, out info)) continue;
                foreach (var n in info.Needs.Where(x => x.Good == good))
                {
                    float f = 1;
                    if (n.Service != null && n.Service != offeredService && KnowsBuildings && !c.Owned().Any(b => b.Services.Contains(n.Service))) f = 0.55f;
                    v += n.Bonus * Share(r) * f; names.Add(RaceL(r));
                }
            }
            who = string.Join(", ", names.ToArray());
            return v;
        }

        /// <summary>Utilité (0 à ~22) d'obtenir ce produit dans CETTE partie.</summary>
        public float GoodValue(string g, out string why)
        {
            why = null; string who;
            float need = NeedValue(g, null, out who);
            if (need > 0) { why = L(g) + " : besoin des " + who; return Math.Min(22, 5 + need * 2.4f); }
            if (Mats.Contains(g)) { why = L(g) + " : matériau de construction"; return g.EndsWith("Planks") ? 17 : 14; }
            switch (g)
            {
                case "[Valuable] Amber": why = "ambre pour le marchand"; return 14;
                case "[Tools] Simple Tools": why = "outils pour les événements et caches"; return 13;
                case "[Crafting] Coal": case "[Crafting] Oil": case "[Crafting] Sea Marrow": why = L(g) + " : combustible"; return 9;
                case "[Mat Processed] Pipe": why = "tuyaux pour les moteurs à pluie"; return 8;
                case "[Mat Processed] Parts": why = "pièces rares"; return 13;
                case "[Valuable] Ancient Tablet": return 12;
            }
            if (g.StartsWith("[Packs]")) { why = L(g) + " : à vendre"; return 10; }
            // Ingrédient d'une recette que je possède et dont le résultat m'intéresse
            float best = 0; string via = null;
            foreach (var b in c.Owned())
                foreach (var r in b.Recipes)
                    if (r.Slots.Any(s => s.Contains(g)))
                    {
                        string w; float v = NeedValue(r.Good, null, out w); v = v > 0 ? 4 + v * 1.4f : Mats.Contains(r.Good) ? 11 : 4;
                        if (v > best) { best = v; via = r.Good; }
                    }
            if (best > 0) why = L(g) + " → " + L(via);
            float food = g.StartsWith("[Food") ? (c.GoodsKnown && FoodStock() < c.Population * 6 ? 11 : 6) : 3;
            if (food > best && g.StartsWith("[Food")) why = L(g) + " : nourriture";
            return Math.Min(16, Math.Max(best, food));
        }

        int FoodStock() { return c.Goods.Where(g => g.Key.StartsWith("[Food")).Sum(g => g.Value); }
        int FuelStock() { return c.Stock("[Mat Raw] Wood") + 2 * (c.Stock("[Crafting] Coal") + c.Stock("[Crafting] Oil") + c.Stock("[Crafting] Sea Marrow")); }

        static bool Overridden(string name, string english, out Rating r)
        {
            int o; r = null;
            if ((name != null && Db.Overrides.TryGetValue(name, out o)) || (english != null && Db.Overrides.TryGetValue(english, out o))) { r = new Rating(o) { Personal = true }.Add(0, "note perso"); return true; }
            return false;
        }

        // ---------------------------------------------------------------- Piliers
        public Rating Effect(string name, string rarity, Facts f)
        {
            EffectInfo e; Db.Effects.TryGetValue(name, out e);
            Rating r;
            string label = L(name);
            if (Overridden(name, e != null ? e.English : null, out r) || Overridden(label, null, out r)) return r;
            if (e == null)
            {
                float b = rarity == "Legendary" || rarity == "Mythic" ? 64 : rarity == "Epic" ? 57 : 50;
                r = new Rating(b).Add(0, "pilier absent de ma base : note prudente");
                if (f != null && f.Races.Count > 0 && c.Races.Count > 0)
                {
                    if (f.Races.Keys.Any(c.Races.ContainsKey)) r.Add(5, "concerne une de tes espèces");
                    else r.Add(-35, "aucune de tes espèces");
                }
                return r.Clamp();
            }
            r = new Rating(e.Base);
            bool scale = e.Conds.Contains("scale");
            foreach (var cond in e.Conds)
            {
                int i = cond.IndexOf(':');
                string k = i < 0 ? cond : cond.Substring(0, i), v = i < 0 ? "" : cond.Substring(i + 1);
                switch (k)
                {
                    case "src":
                        if (!KnowsBuildings) break;
                        if (CanProduce(v))
                        {
                            string w; float val = GoodValue(v, out w);
                            r.Add(4 + val * 0.6f, "tu produis : " + L(v));
                        }
                        else if (c.Stock(v) > 0) r.Add(-12, "peu de production de " + L(v));
                        else r.Add(-32, "tu ne produis pas : " + L(v));
                        break;
                    case "gain": { string w; float val = GoodValue(v, out w); r.Add((val - 8) * 0.9f, w ?? L(v)); break; }
                    case "bld": if (KnowsBuildings) { if (c.Owns(v)) r.Add(12, "tu as : " + L(v)); else r.Add(-30, "il te manque : " + L(v)); } break;
                    case "race":
                        if (c.Races.Count == 0) break;
                        if (Share(v) > 0) r.Add(4 + 22 * Share(v), string.Format("{0} {1}", c.Races[v], RaceL(v)));
                        else r.Add(-45, "pas de " + RaceL(v));
                        break;
                    case "need": NeedCond(r, v); break;
                    case "engine":
                        if (KnowsBuildings) { if (c.Built.Keys.Any(b => b.Contains("Rain Catcher") || b == "Water Extractor")) r.Add(6, "tu utilises l'eau de pluie"); else r.Add(-12, "pas encore d'eau de pluie"); }
                        break;
                    case "farm":
                        if (KnowsBuildings) { if (FarmB.Any(c.Owns)) r.Add(10, "tu as des fermes"); else r.Add(-25, "tu n'as pas de ferme"); }
                        if (c.SoilLevel <= 1) r.Add(c.SoilLevel == 0 ? -10 : -5, "carte peu fertile"); else if (c.SoilLevel >= 3) r.Add(5, "carte très fertile");
                        break;
                    case "camp":
                        if (KnowsBuildings) { int n = c.Built.Where(b => b.Key.EndsWith("Camp") && b.Key.IndexOf("Woodcutter", StringComparison.Ordinal) < 0).Sum(b => b.Value); if (n >= 2) r.Add(7, n + " camps de récolte"); else if (n == 0) r.Add(-14, "aucun camp de récolte"); }
                        break;
                    case "hostility":
                        if (c.Hostility.HasValue) { if (c.Hostility >= 3) r.Add(Math.Min(14, 3 * c.Hostility.Value), "hostilité niveau " + c.Hostility); else if (c.Hostility == 0) r.Add(-4, "hostilité encore basse"); }
                        break;
                    case "impatience":
                        if (c.Impatience.HasValue) { float p = c.Impatience.Value / Math.Max(1, c.ImpatienceMax ?? 14); if (p > 0.45f) r.Add(14, "impatience élevée"); }
                        break;
                    case "trade": if (KnowsBuildings && c.Year >= 2 && !c.Built.Keys.Any(b => b == "Trading Post")) r.Add(-6, "pas de comptoir commercial"); break;
                    case "lose":
                        if (!c.GoodsKnown) break;
                        {
                            int s = v == "food" ? FoodStock() : v == "fuel" ? FuelStock() : c.Stock("[Valuable] Amber");
                            float pen = Math.Min(28, s / (v == "amber" ? 2f : 8f));
                            if (pen > 2) r.Add(-pen, string.Format("tu perdrais {0} {1}", s, v == "food" ? "nourriture" : v == "fuel" ? "combustible" : "ambre"));
                        }
                        break;
                    case "death": r.Add(-4, "demande des pertes d'habitants"); break;
                }
            }
            if (scale && c.Late > 0) r.Add(-14 * c.Late, "s'accumule, mais tu es proche de la victoire");
            else if (!scale && c.Late > 0 && e.Conds.Any(x => x.StartsWith("gain:"))) r.Add(4 * c.Late, "utile tout de suite, victoire proche");
            if (c.Danger > 0 && e.Conds.Any(x => x == "hostility")) r.Add(5 * c.Danger, "calme la partie, l'impatience monte");
            if (scale && c.Year.HasValue)
            {
                if (c.Year <= 2) r.Add(5, "s'accumule : idéal tôt");
                else if (c.Year >= 5) r.Add(-3 * Math.Min(5, c.Year.Value - 3), "s'accumule : trop tard (année " + c.Year + ")");
            }
            return r.Clamp();
        }

        void NeedCond(Rating r, string service)
        {
            if (c.Races.Count == 0) return;
            float sh = 0; string good = null; int people = 0;
            foreach (var x in c.Races)
            {
                RaceInfo info; if (!Db.Races.TryGetValue(x.Key, out info)) continue;
                var n = info.Needs.FirstOrDefault(q => q.Service == service);
                if (n != null) { sh += Share(x.Key); people += x.Value; good = n.Good; }
            }
            if (good == null) { r.Add(-40, "aucune de tes espèces n'a ce besoin"); return; }
            bool place = !KnowsBuildings || c.Owned().Any(b => b.Services.Contains(service));
            bool prod = !KnowsBuildings || CanProduce(good) || c.Stock(good) > 20;
            r.Add(16 * sh, people + " habitants concernés");
            if (!place) r.Add(-18, "pas de bâtiment de service adapté");
            if (!prod) r.Add(-16, "tu ne produis pas : " + L(good));
        }

        // ---------------------------------------------------------------- Plans de bâtiments
        public Rating Building(string name)
        {
            BuildingInfo b; Db.Buildings.TryGetValue(name, out b);
            Rating r;
            if (Overridden(name, b != null ? b.English : null, out r) || Overridden(L(name), null, out r)) return r;
            if (b == null) return new Rating(45).Add(0, "bâtiment absent de ma base");
            if (c.Owns(name)) return new Rating(5).Add(0, "tu l'as déjà");
            r = new Rating(24);
            if (b.Kind == "Institution") return Institution(b, r);

            bool farm = FarmB.Contains(name), camp = b.Kind == "GathererHut" || b.Kind == "FishingHut";
            var vals = new List<KeyValuePair<float, string>>();
            foreach (var rec in b.Recipes)
            {
                string why; float v = GoodValue(rec.Good, out why);
                int have; bool already = bestGrade.TryGetValue(rec.Good, out have) && CanProduce(rec.Good);
                float grade = rec.Grade >= 3 ? 1.2f : rec.Grade == 2 ? 1f : rec.Grade == 1 ? 0.72f : 0.45f;
                v *= grade;
                if (already)
                {
                    // Une culture remplace un gisement qui s'épuise : elle garde de la valeur, sauf si une ferme la donne déjà.
                    bool lasting = farm && !c.Owned().Any(o => FarmB.Contains(o.Name) && o.Recipes.Any(x => x.Good == rec.Good));
                    v *= lasting ? 0.7f : have >= rec.Grade ? 0.2f : 0.55f; if (!lasting) why = null;
                }
                int missing = rec.Slots.Count(s => !s.Any(Available));
                if (missing > 0 && KnowsBuildings) { v *= missing == 1 ? 0.55f : 0.35f; if (why != null) why += " (ingrédients manquants)"; }
                vals.Add(new KeyValuePair<float, string>(v, why));
            }
            float w = 1;
            foreach (var v in vals.OrderByDescending(x => x.Key)) { r.Add(v.Key * w * 1.95f, v.Value); w *= 0.72f; }

            foreach (var race in c.Races.Keys)
            {
                RaceInfo info; if (!Db.Races.TryGetValue(race, out info)) continue;
                if (b.Tags.Any(info.Tags.Contains)) r.Add(5, "spécialité des " + info.Label);
            }
            if (farm) r.Add(8, "cultive à volonté : " + string.Join(", ", b.Recipes.Select(x => L(x.Good)).Distinct().ToArray()));
            if (camp) r.Add(3, "gros gisements exploitables");
            Map(b, r, farm, camp);
            if (c.Late > 0)
            {
                bool ready = b.Recipes.Any(x => x.Slots.Count > 0 && x.Slots.All(s => s.Any(Available)));
                r.Add((ready ? -4 : -14) * c.Late, ready ? "victoire proche : peu de temps pour l'amortir" : "victoire proche : trop long à mettre en route");
            }
            if (name == "Rainpunk Foundry" || name == "Finesmith") r.Add(8, "bâtiment rare et rentable");
            return r.Clamp();
        }

        /// <summary>Ce que la carte découverte permet vraiment à ce bâtiment.</summary>
        void Map(BuildingInfo b, Rating r, bool farm, bool camp)
        {
            float soft = c.Year <= 1 ? 0.6f : 1;   // en début de partie, presque tout reste à découvrir
            string soil = "cases non lues";
            // La fertilité annoncée de la carte passe avant ce qui est déjà découvert.
            if (farm && c.SoilLevel.HasValue)
            {
                if (c.SoilLevel == 0) r.Add(-18, null);
                else if (c.SoilLevel == 1) r.Add(-9, null);
                else if (c.SoilLevel == 2) r.Add(4, null);
                else r.Add(9, null);
            }
            if (farm && b.Kind == "Farm" && c.MapKnown.Contains("Grass"))
            {
                // Toute terre fertile accepte toutes les cultures, mais sa quantité compte : peu de cases, peu de récolte.
                // Les fermes déjà bâties se partagent la même terre.
                int farms = FarmB.Count(x => c.Built.ContainsKey(x) && c.Built[x] > 0 && Db.Buildings.ContainsKey(x) && Db.Buildings[x].Kind == "Farm");
                float share = c.FertileSoil / (float)(farms + 1), v;
                if (!c.SoilLevel.HasValue) v = Math.Min(9, -16 + share * 0.625f);          // fertilité inconnue : la découverte décide seule
                else if (c.SoilLevel >= 2) v = Math.Min(8, (c.SoilLevel >= 3 ? -2 : -4) + share * 0.3f);   // il en reste sûrement à découvrir
                else v = Math.Min(c.SoilLevel == 1 ? 9 : 20, -6 + share * (c.SoilLevel == 1 ? 0.4f : 0.625f));
                string cells = c.FertileSoil + (c.FertileSoil > 1 ? " cases" : " case") + (farms > 0 ? " à partager avec " + farms + (farms > 1 ? " fermes" : " ferme") : "");
                if (v < 0) r.Add(v * soft, null);
                else r.Add(v, null);
                soil = c.FertileSoil == 0 ? "aucune case découverte" : cells;
            }
            if (farm && b.Kind == "Farm")
                r.Pinned = "Terre fertile : " + (!c.SoilLevel.HasValue ? "carte non lue" : new[] { "aucune sur cette carte", "carte peu fertile", "carte moyenne", "carte très fertile" }[c.SoilLevel.Value]) + ", " + soil;
            string kind = NodeKind(b);
            if (kind == null || !c.MapKnown.Contains(kind)) return;
            bool small = b.Name.StartsWith("Primitive");
            int n = 0; string best = null; int bn = 0;
            foreach (var g in b.Recipes.Select(x => x.Good).Distinct())
            {
                int[] v; if (!c.Nodes.TryGetValue(g, out v)) continue;
                int k = v[0] + (small ? 0 : v[1] * 2); n += k; if (k > bn) { bn = k; best = g; }
            }
            if (n == 0) r.Add(-24 * soft, "aucun gisement découvert pour lui");
            else r.Add(Math.Min(15, 2 + 2.2f * n), "gisements découverts : " + L(best));
        }

        Rating Institution(BuildingInfo b, Rating r)
        {
            bool any = false;
            foreach (var s in b.Services)
            {
                float v = 0; string good = null; var who = new List<string>();
                foreach (var race in c.Races.Keys)
                {
                    RaceInfo info; if (!Db.Races.TryGetValue(race, out info)) continue;
                    var n = info.Needs.FirstOrDefault(q => q.Service == s);
                    if (n == null) continue;
                    v += n.Bonus * Share(race); good = n.Good; who.Add(info.Label);
                }
                if (good == null) continue;
                any = true;
                if (KnowsBuildings && c.Owned().Any(o => o.Services.Contains(s))) { r.Add(v * 0.8f, null); continue; }
                bool prod = CanProduce(good) || c.Stock(good) > 20;
                r.Add(8 + v * (prod ? 5f : 2.3f), (prod ? "service prêt pour les " : "service voulu par les ") + string.Join(", ", who.ToArray()));
                if (!prod && KnowsBuildings) r.Add(-4 - 10 * c.Late, "il faudra produire : " + L(good));
                if (prod && c.Late > 0) r.Add(6 * c.Late, "moral tout de suite, donc de la réputation");
            }
            if (!any && c.Races.Count > 0) r.Add(-10, "aucun service utile à tes espèces");
            if (c.Year.HasValue && c.Year <= 1) r.Add(-7, "un peu tôt pour un service");
            foreach (var race in c.Races.Keys) { RaceInfo info; if (Db.Races.TryGetValue(race, out info) && b.Tags.Any(info.Tags.Contains)) r.Add(4, "spécialité des " + info.Label); }
            return r.Clamp();
        }

        // ---------------------------------------------------------------- Ordres (quêtes)
        public Rating Order(Facts goal, IEnumerable<Rating> rewards, Facts rewardGoods, bool timed, string objective = null)
        {
            var r = new Rating(56); bool impossible = false;
            var list = rewards.OrderByDescending(x => x.Score).ToList();
            if (list.Count > 0)
            {
                float avg = list.Average(x => x.Score), top = list[0].Score;
                r.Add((top * 0.6f + avg * 0.4f - 50) * 0.55f, "récompense " + Rating.ToGrade(top) + (list[0].Title != null ? " : " + list[0].Title : ""));
            }
            if (rewardGoods != null && rewardGoods.Goods.Count > 0)
            {
                float v = 0; string bestN = null; float bv = -1;
                foreach (var g in rewardGoods.Goods)
                {
                    string w; float x = GoodValue(g.Key, out w) * Math.Min(1.5f, Math.Max(1, g.Value) / 20f + 0.4f);
                    v += x; if (x > bv) { bv = x; bestN = g.Key; }
                }
                r.Add(Math.Min(14, v * 0.45f), "gain utile : " + L(bestN));
            }
            if (goal != null)
            {
                foreach (var race in goal.Races.Keys)
                    if (c.Races.Count > 0) { if (c.Races.ContainsKey(race)) r.Add(4, "tu as des " + RaceL(race)); else { r.Add(-60, "impossible sans " + RaceL(race)); impossible = true; } }
                foreach (var g in goal.Goods)
                {
                    int need = Math.Max(1, g.Value), have = c.Stock(g.Key);
                    if (g.Key.StartsWith(Water)) { r.Add(c.Built.Keys.Any(b => b.Contains("Rain Catcher")) ? 3 : -5, "eau de pluie"); continue; }
                    if (c.GoodsKnown && have >= need) r.Add(14, string.Format("déjà en stock : {0} ({1}/{2})", L(g.Key), have, need));
                    else if (CanProduce(g.Key) || g.Key == "[Mat Raw] Wood") r.Add(6 - Math.Min(12, need / 12f), string.Format("tu produis : {0} ({1}/{2})", L(g.Key), have, need));
                    else if (KnowsBuildings) r.Add(-26, "tu ne produis pas : " + L(g.Key));
                }
                foreach (var b in goal.Buildings.Take(4))
                    if (KnowsBuildings && Db.Buildings.ContainsKey(b)) { if (c.Owns(b)) r.Add(7, "tu as : " + L(b)); else r.Add(-24, "plan manquant : " + L(b)); }
            }
            float before = r.Score;
            Objective(objective ?? "", goal, r);
            r.Score = Math.Max(before - 18, Math.Min(before + 12, r.Score));   // plusieurs règles peuvent viser le même objectif
            if (timed || Regex.IsMatch(objective ?? "", @"\bTO\b")) r.Add(-7, "limite de temps");
            float push = Math.Max(c.Late, c.Danger);
            if (push > 0 && !impossible)
            {
                bool hard = r.Why.Any(w => w.Key <= -10);
                r.Add((hard ? -8 : 8) * push, hard ? "trop long vu ta partie" : c.Late >= c.Danger ? "faisable : te rapproche de la victoire" : "faisable : fait baisser l'impatience");
            }
            if (impossible) r.Score = Math.Min(r.Score, 10);
            return r.Clamp();
        }

        /// <summary>
        /// Objectifs qui ne sont ni un produit, ni un bâtiment, ni une espèce. Le texte réunit le nom interne de l'ordre
        /// (ex. « I Multiply Routes », « IV TO Forbidden Glade ») et le type de ses objectifs.
        /// </summary>
        void Objective(string t, Facts goal, Rating r)
        {
            Func<string, bool> has = p => Regex.IsMatch(t, p, RegexOptions.IgnoreCase);
            Func<string, bool> built = p => c.Built.Keys.Any(b => Regex.IsMatch(b, p));
            if (has("Forbidden|Frobidden")) r.Add(-11, "clairière interdite : très risqué");
            else if (has("Dangerous.*Glade|Glade.*Dangerous")) r.Add(c.Hostility >= 3 ? -9 : -4, "clairière dangereuse" + (c.Hostility >= 3 ? ", hostilité déjà haute" : ""));
            else if (has("Glade")) r.Add(c.Hostility >= 4 ? -5 : 5, c.Hostility >= 4 ? "ouvrir des clairières monte encore l'hostilité" : "ouvrir des clairières : tu le feras de toute façon");
            if (has("Route")) r.Add(c.Year <= 1 ? -5 : 4, c.Year <= 1 ? "routes commerciales : lent en début de partie" : "routes commerciales : faisable à ce stade");
            else if (has("Trader|Sold|Peddler|Merchant|Transaction|Trading Master")) { if (KnowsBuildings) { bool tp = built("Trading Post"); r.Add(tp ? 5 : -9, tp ? "tu as un comptoir commercial" : "il te faut un comptoir commercial"); } }
            if (has("Cyst|Blight|Pyro|Purge")) { bool p = built("Blight Post"); r.Add(p ? 2 : -9, p ? "tu as un poste de lutte contre la rouille" : "rouille : tu n'as pas le bâtiment pour la gérer"); }
            if (has("Engine|Rainwater|Use .*Water|Water Used|Pump")) { bool p = built("Rain Catcher|Water Extractor|Pump"); if (KnowsBuildings) r.Add(p ? 4 : -10, p ? "tu récoltes l'eau de pluie" : "pas encore d'eau de pluie"); }
            if (has("Relic|Ruins|Caches|Chest|Archaeology|Rep from Events")) { bool tools = c.Stock("[Tools] Simple Tools") >= 8; r.Add(tools ? 4 : -4, tools ? "tu as des outils pour les événements" : "événements : il faudra des outils"); }
            if (has("Farmfield|Farm Life|Focus on Farming") && KnowsBuildings) { bool f = FarmB.Any(c.Owns); r.Add(f ? 5 : -16, f ? "tu as des fermes" : "tu n'as pas de ferme"); }
            if (has(@"Houses|Homes|Shelters|Paths|Roads|Cut Trees|Camps\b")) r.Add(5, "construction simple");
            if (has("Trader Assault")) r.Add(-14, "attaquer un marchand : lourdes conséquences");
            if (has("Villagers Death|Starving")) r.Add(-16, "demande des morts ou une famine");
            if (has("Hostility For Time") && c.Hostility.HasValue) r.Add(c.Hostility >= 3 ? 4 : -8, "demande une hostilité haute");
            if (has("Hostility Below") && c.Hostility.HasValue) r.Add(c.Hostility <= 1 ? 7 : -8, c.Hostility <= 1 ? "ton hostilité est basse" : "ton hostilité est trop haute");
            if (has("Sacrific|Sacrafic")) r.Add(FuelStock() > 80 ? 3 : -6, FuelStock() > 80 ? "assez de combustible à sacrifier" : "sacrifices : peu de combustible");
            if (has("Majority|Population|Relatives|Influx")) r.Add(-4, "dépend des prochains arrivants");
            if (has("Resolve(?!d)|Happy") && c.Races.Count > 0 && KnowsBuildings)
            {
                var who = c.Races.Keys.Where(x => Db.Races.ContainsKey(x) && has(Db.Races[x].Species.Substring(0, 3) + @"[a-z]*")).ToList();
                if (goal != null) who.AddRange(goal.Races.Keys.Where(x => c.Races.ContainsKey(x)));
                if (who.Count == 0 && !Db.Races.Values.Any(x => has(x.Species.Substring(0, 3) + "[a-z]*(s|ies| Resolve)"))) who = c.Races.Keys.Where(Db.Races.ContainsKey).ToList();
                if (who.Count > 0)
                {
                    var best = who.Distinct().Select(x => { int m, n; float p; Coverage(Db.Races[x], out m, out n, out p); return new { R = Db.Races[x], m, n, p }; }).OrderByDescending(x => x.p).First();
                    r.Add(best.p >= 0.5f ? 7 : best.p >= 0.3f ? -2 : -11, string.Format("moral des {0} : {1} besoins sur {2}", best.R.Label, best.m, best.n));
                }
                else if (goal == null || goal.Races.Count == 0) r.Add(-30, "moral d'une espèce que tu n'as pas");
            }
        }

        // ---------------------------------------------------------------- Nouveaux venus
        bool NowMet(string race, string need) { Dictionary<string, float> d; float v; return c.Fulfilled.TryGetValue(race, out d) && d.TryGetValue(need, out v) && v >= 0.5f; }

        /// <summary>Nom interne du besoin dans le jeu (fautes de frappe comprises).</summary>
        static string NeedName(NeedInfo n)
        {
            if (n.Service != null) return n.Service == "Leisure" ? "Leasiure" : n.Service == "Brawling" ? "Bloodthirst" : n.Service;
            return n.Good == "[Needs] Coats" ? "Clothes" : n.Good == "[Food Processed] Skewers" ? "Skewer" : n.Good.Substring(n.Good.IndexOf(']') + 1).Trim();
        }

        bool Housed(RaceInfo i, string need)
        {
            if (NowMet(i.Name, need)) return true;
            return c.Built.Keys.Any(b => !b.Contains("Haunted") && (need == "Any Housing" && b.EndsWith("Shelter") || b.EndsWith(i.Species + " House")));
        }

        /// <summary>Besoins d'une espèce déjà remplis, ou que la ville peut remplir : nombre, total, et part pondérée par le moral gagné.</summary>
        public void Coverage(RaceInfo i, out int met, out int total, out float part)
        {
            var ok = i.Needs.Where(n => NowMet(i.Name, NeedName(n)) || (CanProduce(n.Good) || c.Stock(n.Good) > 30) && (n.Service == null || c.Owned().Any(b => b.Services.Contains(n.Service)))).ToList();
            var homes = i.Housing.ToList(); int h = homes.Count(x => Housed(i, x));
            met = ok.Count + h; total = i.Needs.Count + homes.Count;
            part = (ok.Sum(n => (float)n.Bonus) + 3 * h) / (i.Needs.Sum(n => (float)n.Bonus) + 3 * homes.Count);
        }

        public Rating Newcomers(Facts g)
        {
            var r = new Rating(38);
            int total = g.Races.Values.Sum();
            if (total > 0) r.Add(Math.Min(20, total * 2.2f), total + " habitants");
            foreach (var x in g.Races)
            {
                RaceInfo info; if (!Db.Races.TryGetValue(x.Key, out info)) continue;
                float w = x.Value / (float)Math.Max(1, total);
                int met, needs; float part; Coverage(info, out met, out needs, out part);
                if (KnowsBuildings) r.Add((part * 34 - 6) * w, string.Format("{0} : {1} besoin{2} sur {3} rempli{2} ou faisable{2}", info.Label, met, met > 1 ? "s" : "", needs));
                int jobs = c.Built.Keys.Count(b => { BuildingInfo bi; return Db.Buildings.TryGetValue(b, out bi) && bi.Tags.Any(info.Tags.Contains); });
                if (jobs > 0) r.Add(Math.Min(9, jobs * 3) * w, jobs + " bâtiment(s) de spécialité " + info.Label);
                if (c.Races.Count > 0 && !c.Races.ContainsKey(x.Key)) r.Add(-5 * w, "nouvelle espèce à satisfaire : " + info.Label);
            }
            float gv = 0, bv = 0; string bn = null;
            foreach (var x in g.Goods)
            {
                string w; float v = GoodValue(x.Key, out w) * Math.Min(2f, x.Value / 20f);
                gv += v; if (v > bv) { bv = v; bn = x.Key; }
            }
            if (bn != null) r.Add(Math.Min(16, gv * 0.55f), string.Format("apporte {0} {1}", g.Goods[bn], L(bn)));
            if (c.Homes.HasValue && total > 0)
            {
                int free = Math.Max(0, c.Homes.Value - c.Population), over = total - free;
                if (over > 0) r.Add(-Math.Min(9, 1.6f * over), string.Format("{0} place{1} libre{1} pour {2} arrivants", free, free > 1 ? "s" : "", total));
                else r.Add(3, "assez de logements libres");
            }
            if (c.Late > 0 && total > 0) r.Add(-1.2f * total * c.Late, "victoire proche : moins de temps pour en profiter");
            if (c.GoodsKnown && c.Population > 0 && FoodStock() < c.Population * 3) r.Add(-Math.Min(10, 1.8f * total), "ta nourriture est basse");
            return r.Clamp();
        }
    }
}
