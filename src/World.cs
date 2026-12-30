using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace StormAdvisor
{
    /// <summary>Choix d'avant-partie : lieu, caravane, bonus d'embarquement. Ne lit que ce que l'écran montre au joueur.</summary>
    public class WorldReader
    {
        readonly GameReader game;
        Dictionary<string, object> modifiers;
        public WorldReader(GameReader g) { game = g; }

        // ---------------------------------------------------------------- Lieu
        /// <summary>État de la carte du monde (WorldState), tenu par le service du même nom.</summary>
        public object State()
        {
            var svc = game.Svc("WorldStateService"); if (svc == null) return null;
            foreach (var f in Refl.Fields(svc.GetType())) { object v; try { v = f.GetValue(svc); } catch { continue; } if (v != null && v.GetType().Name == "WorldState") return v; }
            return Refl.Get(svc, "State", "state");
        }

        /// <summary>Modificateur posé sur une case : son modèle, et les noms de ses effets.</summary>
        object Modifier(object cell, HashSet<string> names, IDictionary d)
        {
            if (d == null || cell == null || !d.Contains(cell)) return null;
            var n = Refl.Get(d[cell], "model") as string; if (n == null) return null;
            names.Add(n);
            if (modifiers == null || modifiers.Count == 0)
            {
                modifiers = new Dictionary<string, object>(); var s = game.Settings;
                if (s != null) foreach (var f in Refl.Fields(s.GetType()))
                {
                    var el = f.FieldType.IsArray ? f.FieldType.GetElementType() : null; if (el == null || el.Name != "ModifierModel") continue;
                    foreach (var m in Refl.Items(f.GetValue(s))) { var mn = Refl.NameOf(m); if (mn != null) modifiers[mn] = m; }
                }
            }
            object model; if (!modifiers.TryGetValue(n, out model)) return null;
            foreach (var f in Refl.Fields(model.GetType()))
            {
                object v; try { v = f.GetValue(model); } catch { continue; }
                foreach (var e in v is string ? new object[0] : v is IEnumerable ? Refl.Items(v) : new[] { v }) if (Refl.IsKind(e, "EffectModel")) names.Add(Refl.NameOf(e) ?? "");
            }
            return model;
        }

        static object Cell(object field) { return Refl.Get(Refl.Get(field, "State"), "field"); }

        /// <summary>
        /// Une case pas encore révélée garde l'année de révélation « par défaut », de loin la plus fréquente sur la carte.
        /// Son contenu est ignoré : le mod ne dévoile rien de ce que cache le brouillard.
        /// </summary>
        object hiddenYear; int hiddenFor = -1;
        bool Hidden(object neighbour, object self)
        {
            var d = Refl.Get(State(), "fields") as IDictionary; if (d == null) return false;
            if (hiddenFor != d.Count) { hiddenFor = d.Count; hiddenYear = d.Values.Cast<object>().Select(x => Refl.Get(x, "firstRevealYear")).Where(x => x != null).GroupBy(x => x).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault(); }
            Func<object, object> year = f => Refl.Get(Refl.Get(f, "State"), "firstRevealYear");
            // La case étudiée est forcément révélée : si elle porte la valeur par défaut, ce repère ne vaut rien.
            return hiddenYear != null && !Equals(year(self), hiddenYear) && Equals(year(neighbour), hiddenYear);
        }

        /// <summary>Lieux spéciaux qui agissent sur une case : le sien et ceux des cases qui la touchent.</summary>
        List<KeyValuePair<object, HashSet<string>>> Influences(object field)
        {
            var l = new List<KeyValuePair<object, HashSet<string>>>(); var d = Refl.Get(State(), "modifiers") as IDictionary; if (d == null || field == null) return l;
            foreach (var f in new[] { field }.Concat(Refl.Items(Refl.Get(field, "AdjacentFields"))))
            {
                var cell = Cell(f); if (cell == null || !d.Contains(cell) || (!ReferenceEquals(f, field) && Hidden(f, field))) continue;
                var names = new HashSet<string>(); var m = Modifier(cell, names, d); l.Add(new KeyValuePair<object, HashSet<string>>(m, names));
            }
            return l;
        }

        // ---------------------------------------------------------------- Runes (sceaux)
        readonly Dictionary<object, Dictionary<object, int>> steps = new Dictionary<object, Dictionary<object, int>>(); object stepsMap;
        public string SealNote = "";

        /// <summary>Nombre de cases, de voisine en voisine, entre chaque lieu possible et la rune visée : la plus proche encore ouverte.</summary>
        public Dictionary<object, int> SealSteps(IList<object> places)
        {
            var res = new Dictionary<object, int>(); SealNote = "runes : non lues";
            var seals = Refl.Get(State(), "seals") as IDictionary; var map = Refl.Get(game.Svc("WorldMapService"), "FieldsMap") as IDictionary;
            if (seals == null || map == null || places.Count == 0) return res;
            if (!ReferenceEquals(map, stepsMap)) { stepsMap = map; steps.Clear(); }
            int best = int.MaxValue; int open = 0;
            foreach (var cell in seals.Keys.Cast<object>().ToList())
            {
                if (!map.Contains(cell) || Done(seals[cell])) continue;
                open++;
                Dictionary<object, int> dist;
                if (!steps.TryGetValue(cell, out dist))
                {
                    dist = new Dictionary<object, int> { { map[cell], 0 } }; var q = new Queue<object>(); q.Enqueue(map[cell]);
                    while (q.Count > 0) { var f = q.Dequeue(); foreach (var n in Refl.Items(Refl.Get(f, "AdjacentFields"))) if (n != null && !dist.ContainsKey(n)) { dist[n] = dist[f] + 1; q.Enqueue(n); } }
                    if (dist.Count > 1) steps[cell] = dist;
                }
                var here = places.Where(dist.ContainsKey).ToDictionary(p => p, p => dist[p]);
                if (here.Count > 0 && here.Values.Min() < best) { best = here.Values.Min(); res = here; }
            }
            SealNote = "runes : " + seals.Count + ", encore ouvertes " + open + ", la plus proche à " + (res.Count == 0 ? "?" : best.ToString()) + " cases";
            return res;
        }
        static bool Done(object seal)
        {
            return seal != null && Refl.Fields(seal.GetType()).Any(f => f.FieldType == typeof(bool) && Regex.IsMatch(f.Name, "complet|reforg|finish|closed|won|done", RegexOptions.IgnoreCase) && Equals(f.GetValue(seal), true));
        }

        static readonly Dictionary<string, int> Ease = new Dictionary<string, int> {   // avis du mod : facilité de la région
            { "Royal Woodlands", 6 }, { "Moorlands", 4 }, { "Coral Forest", 3 }, { "Bay", 2 }, { "The Marshlands", 1 }, { "Poro Biome", 0 }, { "Wasteland", -1 }, { "Cave", -3 }, { "Cursed Royal Woodlands", -9 }, { "Sealed Biome", -10 } };

        public Rating Field(object field, Dictionary<object, int> seal = null)
        {
            var biome = Refl.Get(field, "Biome"); if (biome == null) return null;
            var near = Influences(field); var names = new HashSet<string>(near.SelectMany(x => x.Value));
            var r = new Rating(52) { Title = Refl.Display(biome) };
            int e; var bn = Refl.NameOf(biome) ?? "";
            if (Ease.TryGetValue(bn, out e)) r.Add(e, e >= 3 ? "région facile à vivre" : e <= -3 ? "région difficile" : null);
            string key, m; var soil = game.SoilOf(biome, names, out key, out m);
            if (soil.HasValue) r.Add(new[] { -12, -6, 5, 12 }[soil.Value], "terre fertile : " + new[] { "aucune", "peu", "moyenne", "beaucoup" }[soil.Value]);
            // Chaque lieu spécial compte, qu'il soit sur la case ou juste à côté.
            foreach (var x in near)
            {
                string all = string.Join("|", x.Value.ToArray()), label = x.Key == null ? null : Refl.Display(x.Key);
                if (all.Contains("NoGrass") || all.Contains("AdditionalGrass")) continue;   // déjà compté dans la terre fertile
                var good = x.Key == null ? null : Positive(x.Key);
                if (all.Contains("TradeBlock")) r.Add(-14, "aucun marchand ni route commerciale");
                else if (all.Contains("LongStorm")) r.Add(-14, "tempêtes deux fois plus longues");
                else if (all.Contains("TreeCuttingTime")) r.Add(-8, "arbres plus longs à couper");
                else if (good.HasValue) r.Add(good.Value ? 9 : -9, (good.Value ? "lieu favorable : " : "lieu défavorable : ") + label);
                else if (!string.IsNullOrEmpty(label)) r.Add(0.5f, "lieu spécial : " + label);
            }
            int d;
            if (seal != null && seal.TryGetValue(field, out d))
            {
                int more = d - seal.Values.Min();
                r.Pinned = d <= 1 ? "Touche la rune" : "Rune à " + d + " cases" + (more == 0 ? " (au plus près)" : "");
                if (seal.Values.Max() > seal.Values.Min()) r.Add(more == 0 ? 10 : more == 1 ? 3 : more == 2 ? -4 : -9, null);
            }
            return r.Clamp();
        }
        static bool? Positive(object mod)
        {
            foreach (var f in Refl.Fields(mod.GetType()))
            {
                object v; try { v = f.GetValue(mod); } catch { continue; }
                foreach (var e in v is string ? new object[0] : v is IEnumerable ? Refl.Items(v) : new[] { v })
                    if (Refl.IsKind(e, "EffectModel")) { var p = Refl.Get(e, "isPositive", "IsPositive"); if (p is bool) return (bool)p; }
            }
            var q = Refl.Get(mod, "isPositive", "IsPositive"); return q is bool ? (bool?)(bool)q : null;
        }

        // ---------------------------------------------------------------- Caravane
        /// <summary>Habitants visibles : une espèce encore cachée par « ? » n'est jamais lue ni notée.</summary>
        public static Dictionary<string, int> Known(object caravan, out int hidden)
        {
            var races = Refl.Items(Refl.Get(caravan, "races")).OfType<string>().ToList();
            int shown = (int)(Refl.Num(Refl.Get(caravan, "revealedRaces")) ?? 0);
            var known = new HashSet<string>(races.Take(shown)); hidden = Math.Max(0, races.Count - shown);
            return Refl.Items(Refl.Get(caravan, "villagers")).OfType<string>().Where(known.Contains).GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
        }

        /// <summary>
        /// Portraits numérotés à l'écran (espèce si le portrait la donne, nombre affiché) : c'est la seule source sûre,
        /// l'ordre des listes internes n'étant pas celui des portraits. Un nombre sans espèce est rapproché de l'unique groupe de cette taille.
        /// </summary>
        static Dictionary<string, int> Known(object caravan, IList<KeyValuePair<string, int>> shown, out int hidden)
        {
            if (shown == null || shown.Count == 0) return Known(caravan, out hidden);
            var groups = Refl.Items(Refl.Get(caravan, "villagers")).OfType<string>().GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
            var known = new Dictionary<string, int>();
            foreach (var p in shown)
            {
                var race = p.Key; if (race == null) { var same = groups.Where(g => g.Value == p.Value).ToList(); race = same.Count == 1 ? same[0].Key : "?"; }
                int o; known.TryGetValue(race, out o); known[race] = o + p.Value;
            }
            hidden = Math.Max(0, Refl.Items(Refl.Get(caravan, "races")).Count() - shown.Count);
            return known;
        }
        static string People(string race) { RaceInfo i; return Db.Races.TryGetValue(race, out i) ? i.Label : race == "?" ? "habitants" : race; }

        public Ctx Context(object field, object caravan, IList<KeyValuePair<string, int>> shown = null)
        {
            var c = new Ctx { Year = 1, Label = game.Label }; int hidden;
            if (caravan != null) foreach (var x in Known(caravan, shown, out hidden)) if (x.Key != "?") c.Races[x.Key] = x.Value;
            var biome = Refl.Get(field, "Biome"); string key, m;
            if (biome != null) { var names = new HashSet<string>(Influences(field).SelectMany(x => x.Value)); c.SoilLevel = game.SoilOf(biome, names, out key, out m); Db.Biomes.TryGetValue(Refl.NameOf(biome) ?? "", out c.Region); }
            return c;
        }

        /// <summary>Marchandises d'une caravane. Seule en lice, on ne montre que son supplément ; sinon tout, la comparaison retire le commun.</summary>
        static Dictionary<string, int> Cargo(object s, bool everything)
        {
            var d = new Dictionary<string, int>();
            foreach (var f in everything ? new[] { "embarkGoods", "bonusEmbarkGoods" } : new[] { "bonusEmbarkGoods" })
                foreach (var g in Refl.Scan(Refl.Get(s, f), 3, null).Goods) { int o; d.TryGetValue(g.Key, out o); d[g.Key] = o + g.Value; }
            return d;
        }
        int Extra(object s) { return Refl.Items(Refl.Get(s, "bonusEmbarkEffects")).OfType<string>().Sum(n => Villagers(Effect(n))); }

        static string Here(string g, Ctx c)
        {
            if (c.Region == null || !(g.StartsWith("[Food Raw]") || g.StartsWith("[Mat Raw]"))) return "";
            return c.Region.Main.Contains(g) ? " (présent ici)" : c.Region.Extra.Contains(g) ? " (rare ici)" : " (absent ici)";
        }

        /// <summary>Accord entre les espèces visibles et la région : ce que leurs spécialités permettent d'y récolter.</summary>
        void Terrain(Dictionary<string, int> known, Ctx c, Rating r)
        {
            if (c.Region == null) return; float total = Math.Max(1, known.Values.Sum());
            foreach (var k in known)
            {
                RaceInfo race; if (!Db.Races.TryGetValue(k.Key, out race)) continue; float share = k.Value / total;
                var good = Db.Buildings.Values.Where(b => (b.Kind == "GathererHut" || b.Kind == "FishingHut" || b.Kind == "Mine") && b.Tags.Any(race.Tags.Contains))
                    .SelectMany(b => b.Recipes.Select(x => x.Good)).Distinct().Where(c.Region.Main.Contains).ToList();
                if (good.Count > 0) r.Add(Math.Min(10, good.Count * 3.5f) * share, race.Label + " : doués ici pour " + string.Join(", ", good.Take(3).Select(g => game.Label(g)).ToArray()));
            }
        }

        public Rating Caravan(object s, object field, IList<KeyValuePair<string, int>> shown = null, IList<object> all = null)
        {
            int hidden; var known = Known(s, shown, out hidden); if (known.Count == 0) return null;   // rien de lisible : pas de lettre plutôt qu'une lettre fausse
            var c = Context(field, s, shown);
            var r = new Rating(38) { Title = string.Join(" + ", known.Select(x => x.Value + " " + People(x.Key)).ToArray()) + (hidden > 0 ? " + " + hidden + " espèce" + (hidden > 1 ? "s" : "") + " inconnue" + (hidden > 1 ? "s" : "") : "") };
            int pop = known.Values.Sum(); r.Add(Math.Min(20, pop * 2), pop + " habitants visibles");
            // Ce que toutes les caravanes apportent n'aide pas à choisir : seules les différences comptent.
            var rivals = all == null ? new List<object>() : all.Where(x => !ReferenceEquals(x, s)).ToList();
            var goods = Cargo(s, rivals.Count > 0); int extra = Extra(s);
            foreach (var g in goods.Keys.ToList()) if (rivals.Count > 0) goods[g] -= rivals.Min(x => { int o; return Cargo(x, true).TryGetValue(g, out o) ? Math.Min(o, goods[g]) : 0; });
            if (rivals.Count > 0) extra -= Math.Min(extra, rivals.Min(x => Extra(x)));
            var own = goods.Where(g => g.Value > 0).OrderByDescending(g => Unit(g.Key, c) * g.Value).ToList();
            if (extra > 0) r.Add(Math.Min(12, extra * 2.4f), extra + " habitants de plus que les autres");
            if (own.Count > 0) r.Add(Math.Min(16, own.Sum(g => Unit(g.Key, c) * g.Value) * 5), null);
            r.Pinned = own.Count > 0 ? (rivals.Count > 0 ? "En plus des autres : " : "Apporte : ") + string.Join(", ", own.Take(4).Select(g => g.Value + " " + game.Label(g.Key) + Here(g.Key, c)).ToArray()) : "Aucune marchandise de plus que les autres";
            Terrain(known, c, r);
            var shared = known.Keys.Where(Db.Races.ContainsKey).SelectMany(x => Db.Races[x].Needs.Select(n => n.Good)).GroupBy(g => g).Where(g => g.Count() > 1).Select(g => game.Label(g.Key)).ToList();
            if (shared.Count > 0) r.Add(Math.Min(9, shared.Count * 2.5f), "besoins communs : " + string.Join(", ", shared.Take(3).ToArray()));
            if (c.SoilLevel >= 2 && known.Keys.Any(x => Db.Races.ContainsKey(x) && Db.Races[x].Tags.Contains("Farming"))) r.Add(4, "bons fermiers sur une terre fertile");
            return r.Clamp();
        }

        // ---------------------------------------------------------------- Bonus d'embarquement
        object Effect(string n) { object m; return n != null && game.Effects.TryGetValue(n, out m) ? m : null; }
        static int Villagers(object effect)
        {
            if (effect == null || !Regex.IsMatch(effect.GetType().Name, "^(New|Extra|Bonus|Add|Spawn|Grant|Embark)?(Random)?Villagers(Amount)?EffectModel$")) return 0;
            return (int)(Refl.Num(Refl.Get(effect, "amount", "villagers", "villagersAmount", "count")) ?? 0);
        }

        /// <summary>
        /// Peut-on continuer à avoir ce produit une fois le stock de départ fini ? Un stock sans suite ne sert qu'une fois.
        /// Les planches, briques, tissus, outils… se dépensent dès le début : ils ne sont pas concernés.
        /// </summary>
        public static float Lasting(string g, Ctx c, out string why)
        {
            why = null; if (c.Region == null) return 1;
            bool food = g.StartsWith("[Food Raw]"), raw = food || g.StartsWith("[Mat Raw]") || g.EndsWith("Copper Ore") || g.EndsWith("Sea Marrow") || g.EndsWith("Coal") || g.EndsWith("] Salt");
            if (raw)
            {
                if (g.EndsWith("] Wood")) return 1;
                if (c.Region.Main.Contains(g)) { why = "cette région en fournit : tu pourras continuer"; return 1.25f; }
                if (c.SoilLevel >= 2 && Db.Buildings.Values.Any(b => b.Kind == "Farm" && b.Recipes.Any(r => r.Good == g))) { why = "pas de gisement ici, mais cultivable avec une ferme"; return 0.75f; }
                if (c.Region.Extra.Contains(g)) { why = "rare dans cette région : surtout un stock de départ"; return food ? 0.55f : 0.7f; }
                why = "introuvable dans cette région : ne sert qu'une fois"; return food ? 0.35f : 0.55f;
            }
            if (g.StartsWith("[Needs]") || g.StartsWith("[Food Processed]"))
            {
                // Au moins une recette dont chaque ingrédient peut venir de la région ?
                bool can = Db.Buildings.Values.SelectMany(b => b.Recipes).Where(r => r.Good == g).Any(r => r.Slots.Count > 0 && r.Slots.All(s => s.Any(x => FromRegion(x, c, 2))));
                why = can ? "tu pourras en fabriquer avec le bon atelier" : "pas fabricable avec cette région : ne sert qu'une fois"; return can ? 0.9f : 0.6f;
            }
            return 1;
        }
        static bool FromRegion(string g, Ctx c, int depth)
        {
            if (g.StartsWith("[Water]") || c.Region.Main.Contains(g)) return true;
            return depth > 0 && Db.Buildings.Values.SelectMany(b => b.Recipes).Any(r => r.Good == g && r.Slots.Count > 0 && r.Slots.All(s => s.Any(x => FromRegion(x, c, depth - 1))));
        }

        /// <summary>Intérêt d'une unité au tout début ; 1 = ce qu'un point d'embarquement devrait rapporter.</summary>
        public static float Unit(string g, Ctx c) { string w; return Base(g, c) * Lasting(g, c, out w); }
        static float Base(string g, Ctx c)
        {
            int need = c.Races.Keys.Count(x => Db.Races.ContainsKey(x) && Db.Races[x].Needs.Any(n => n.Good == g));
            if (Regex.IsMatch(g, "Planks|Bricks|Fabric")) return 0.07f;
            if (g.EndsWith("Parts")) return 0.5f;
            if (g.EndsWith("Pipe") || g.StartsWith("[Tools]") || g.EndsWith("Amber")) return 0.11f;
            if (g.EndsWith("] Wood")) return 0.014f;   // le bois se trouve partout
            if (g.StartsWith("[Needs]") || g.StartsWith("[Food Processed]")) return need > 0 ? 0.035f + 0.012f * Math.Min(3, need) : g.StartsWith("[Needs]") ? 0.015f : 0.035f;
            if (g.StartsWith("[Food Raw]")) return 0.036f;
            if (Regex.IsMatch(g, "Coal|Oil|Sea Marrow")) return 0.04f;
            if (g.StartsWith("[Packs]")) return 0.05f;
            if (g.StartsWith("[Mat Raw]")) return 0.032f;
            return 0.03f;
        }

        public static bool IsOption(object v) { return v != null && Regex.IsMatch(v.GetType().Name, "^(Condition|Good)PickState$"); }

        /// <summary>Note d'un bonus : ce qu'il apporte, comparé à son prix en points.</summary>
        public Rating Bonus(object pick, Ctx c)
        {
            float? cost = null, amount = null; string name = null; object model = null; bool good = false;
            foreach (var f in Refl.Fields(pick.GetType()))
            {
                object v; try { v = f.GetValue(pick); } catch { continue; }
                if (cost == null && Regex.IsMatch(f.Name, "cost|price|point", RegexOptions.IgnoreCase)) cost = Refl.Num(v);
                else if (amount == null && Regex.IsMatch(f.Name, "^<?amount", RegexOptions.IgnoreCase)) amount = Refl.Num(v);
                else if (name == null)
                {
                    var s = v as string;
                    if (s != null) { if (Db.Goods.Contains(s)) { name = s; good = true; } else if (Effect(s) != null) { name = s; model = Effect(s); } else if (Db.Buildings.ContainsKey(s)) name = s; }
                    else if (v != null && Refl.IsGame(v.GetType()) && !v.GetType().IsEnum) { var g = Refl.Scan(v, 2, null).Goods; if (g.Count == 1) { name = g.First().Key; good = true; amount = amount ?? g.First().Value; } }
                }
            }
            if (name == null) return null;
            float value; string why, title, lasting = null; int people = Villagers(model);
            if (good) { int n = (int)(amount ?? 1); value = Unit(name, c) * n; Lasting(name, c, out lasting); title = n + " " + game.Label(name); why = c.Races.Keys.Any(x => Db.Races.ContainsKey(x) && Db.Races[x].Needs.Any(q => q.Good == name)) ? "besoin de ta caravane" : null; }
            else if (people > 0) { value = people * 0.8f; title = people + " habitants"; why = "des bras dès le départ"; }
            else
            {
                var b = model != null ? game.Rate(model, Kind.Cornerstone, new Scorer(c)) : new Scorer(c).Building(name); if (b == null) return null;
                float score = b.Score; BuildingInfo bi; string bname = model == null ? name : Refl.Scan(model, 2, null).Buildings.FirstOrDefault();
                if (bname != null && c.Region != null && Db.Buildings.TryGetValue(bname, out bi) && (bi.Kind == "GathererHut" || bi.Kind == "FishingHut"))
                {
                    var here = bi.Recipes.Select(x => x.Good).Distinct().Where(c.Region.Main.Contains).ToList();
                    score += here.Count == 0 ? -30 : here.Count * 4 - 4;
                    lasting = here.Count == 0 ? "rien à récolter pour lui dans cette région" : "récolte ici : " + string.Join(", ", here.Select(x => game.Label(x)).ToArray());
                }
                value = Math.Max(0.3f, (score - 25) / 11); title = b.Title ?? game.Label(name); why = b.Why.Count == 0 ? null : b.Why.OrderByDescending(w => Math.Abs(w.Key)).First().Value;
            }
            var r = new Rating(58) { Title = title + (cost > 0 ? " (" + cost.Value.ToString("0") + " pt" + (cost > 1 ? "s" : "") + ")" : "") };
            float ratio = value / Math.Max(1, cost ?? 2);
            bool fair = cost > 0 && ratio >= 0.8f && ratio < 1.25f;
            r.Add(Math.Max(-40, Math.Min(38, 22 * (float)Math.Log(ratio, 2))), fair ? null : cost > 0 ? (ratio >= 1.25f ? "très rentable pour son prix" : "cher pour ce que ça apporte") : "prix non lu");
            if (fair) r.Add(0, "prix correct");
            if (lasting != null) r.Pinned = char.ToUpper(lasting[0]) + lasting.Substring(1);
            if (!string.IsNullOrEmpty(why)) r.Add(0, why);
            return r.Clamp();
        }
    }
}
