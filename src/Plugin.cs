using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Networking;

namespace StormAdvisor
{
    [BepInPlugin("gatooz.stormadvisor", "Storm Advisor", Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Version = "0.6.4";

        class Slot { public object Option; public RectTransform Rect; public Rating Rating; public bool Small; public Transform Hex; }
        class Root { public bool WasFront; public Component Comp; public Kind? Kind; public bool Shown; public float ShownAt, NextLook; }
        int typeCursor; Root current;
        readonly System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();
        int ticks; double totalMs, maxMs, choiceMs, searchMs; int choiceTicks; float measuredSince;

        readonly GameReader game = new GameReader();
        List<Type> rootTypes;
        readonly List<Root> roots = new List<Root>();
        List<Slot> slots = new List<Slot>();
        List<Box> texts = new List<Box>();
        Scorer scorer; string signature = "";
        float nextOverrides, nextRoots, nextScan, nextContext, errorUntil;
        Kind kind; bool active; string message;
        float messageUntil;

        ConfigEntry<KeyCode> keyToggle, keyDetails, keyDiag;
        ConfigEntry<bool> autoUpdate, showLetters, showDetails, topLeftOnly;
        ConfigEntry<float> size;
        string overridesPath; DateTime overridesTime;

        void Awake()
        {
            useGUILayout = false;   // pas de mise en page IMGUI à chaque image
            gameObject.hideFlags = HideFlags.HideAndDontSave;   // sinon le jeu détruit l'objet au démarrage
            showLetters = Config.Bind("Affichage", "Actif", true, "Afficher les notes.");
            showDetails = Config.Bind("Affichage", "Details", false, "Afficher les raisons de chaque note dans le panneau en haut à gauche.");
            topLeftOnly = Config.Bind("Affichage", "SeulementEnHautAGauche", false, "true = aucune lettre près des choix, tout est dans le panneau en haut à gauche.");
            size = Config.Bind("Affichage", "Taille", 1f, new ConfigDescription("Taille des lettres.", new AcceptableValueRange<float>(0.5f, 2.5f)));
            keyToggle = Config.Bind("Touches", "AfficherMasquer", KeyCode.F7, "Afficher ou masquer les notes.");
            keyDetails = Config.Bind("Touches", "Details", KeyCode.F8, "Afficher ou masquer les raisons.");
            keyDiag = Config.Bind("Touches", "Diagnostic", KeyCode.F10, "Écrire le fichier de diagnostic.");
            autoUpdate = Config.Bind("Mise à jour", "Automatique", true, "Installer seul les nouvelles versions (actives au lancement suivant).");
            overridesPath = Path.Combine(Paths.ConfigPath, "StormAdvisor-notes-perso.txt");
            try
            {
                if (!File.Exists(overridesPath))
                    File.WriteAllText(overridesPath, "# Tes notes à toi : elles remplacent celles du mod. Une par ligne, relu automatiquement.\n# Nom du pilier ou du bâtiment (tel qu'affiché en jeu, ou en anglais) = S, A, B, C, D, E ou un nombre de 0 à 100\n# Exemple :\n# Protected Trade = S\n", new UTF8Encoding(false));
            }
            catch (Exception e) { Logger.LogWarning(e.Message); }
            Logger.LogInfo("Storm Advisor " + Version + " chargé. F7 : notes, F8 : raisons, F10 : diagnostic.");
            Updater.Clean(Info.Location);
            if (autoUpdate.Value) StartCoroutine(AutoUpdate());
        }

        IEnumerator AutoUpdate()
        {
            string version, sha;
            using (var rq = UnityWebRequest.Get(Updater.InfoUrl))
            {
                rq.timeout = 20; yield return rq.SendWebRequest();
                if (rq.result != UnityWebRequest.Result.Success) { Logger.LogInfo("Mise à jour non vérifiée : " + rq.error); yield break; }
                if (!Updater.IsNewer(rq.downloadHandler.text, Version, out version, out sha)) { Logger.LogInfo("Storm Advisor est à jour."); yield break; }
            }
            using (var rq = UnityWebRequest.Get(Updater.DllUrl(version)))
            {
                rq.timeout = 120; yield return rq.SendWebRequest();
                if (rq.result != UnityWebRequest.Result.Success) { Logger.LogWarning("Téléchargement impossible : " + rq.error); yield break; }
                try
                {
                    Updater.Install(Info.Location, rq.downloadHandler.data, sha);
                    Say("Storm Advisor " + version + " installé : relance le jeu pour l'activer", 15);
                    Logger.LogInfo("Version " + version + " installée, active au prochain lancement.");
                }
                catch (Exception e) { Say("Mise à jour " + version + " impossible (voir le journal BepInEx)", 15); Logger.LogWarning(e); }
            }
        }

        static bool Down(KeyCode k) { try { return UnityInput.Current.GetKeyDown(k); } catch { return false; } }

        void Update()
        {
            if (Down(keyToggle.Value)) { showLetters.Value = !showLetters.Value; Say(showLetters.Value ? "Notes affichées" : "Notes masquées"); }
            if (Down(keyDetails.Value)) { showDetails.Value = !showDetails.Value; nextScan = 0; }
            if (Down(keyDiag.Value)) Diagnostic();

            float now = Time.unscaledTime;
            if (now < errorUntil) return;
            if (active && (current == null || !Visible(current.Comp))) { active = false; nextScan = 0; }   // fenêtre fermée : les lettres partent aussitôt
            if (active && now >= nextCover) { nextCover = now + 0.1f; covered = Covered(); }
            if (now < nextScan) return;
            if (ticks == 0) measuredSince = now;
            watch.Reset(); watch.Start();
            try
            {
                Tick(now);
                double ms = watch.Elapsed.TotalMilliseconds;
                ticks++; totalMs += ms; maxMs = Math.Max(maxMs, ms); if (active) { choiceTicks++; choiceMs += ms; }
                // Au plus 2 % du temps du jeu : un passage lent espace les suivants.
                nextScan = now + Mathf.Clamp((float)ms / 1000 * 50, active ? 0.5f : 0.3f, 3);
            }
            catch (Exception e)
            {
                // Une erreur ne doit jamais gêner le jeu : on se tait 10 s.
                active = false; slots.Clear(); worldSlots.Clear(); errorUntil = now + 10;
                Logger.LogError(e);
            }
        }

        bool covered; float nextCover;
        /// <summary>L'encyclopédie, un menu ou toute autre fenêtre est-elle ouverte par-dessus le choix ?</summary>
        bool Covered()
        {
            var points = new List<Vector2>();
            foreach (var s in slots) { Box b; if (ScreenBox(s.Rect, out b)) { points.Add(new Vector2(b.X + b.W * 0.5f, b.Y + b.H * 0.3f)); points.Add(new Vector2(b.X + b.W * 0.5f, b.Y + b.H * 0.7f)); } }
            int mine = 0, others = 0;
            foreach (var g in Pointer.Top(points)) { if (g == null) continue; if (g.transform.IsChildOf(current.Comp.transform)) mine++; else others++; }
            return Layout.Covered(mine, others, ref current.WasFront);
        }

        void Say(string s, float seconds = 4) { message = s; messageUntil = Time.unscaledTime + seconds; }

        // ------------------------------------------------------------------ Détection des fenêtres de choix
        static readonly Regex Ignored = new Regex("Button|Tooltip|Config|Marker|Alert|Notification|Counter|Icon|Tutorial", RegexOptions.IgnoreCase);
        static Kind? KindOf(string n)
        {
            if (Regex.IsMatch(n, "Newcomer")) return Kind.Newcomers;
            if (Regex.IsMatch(n, "ReputationReward|Blueprint|Wildcard|BuildingPick|BuildingsPick")) return Kind.Blueprint;
            if (Regex.IsMatch(n, "^Order")) return Kind.Order;
            if (Regex.IsMatch(n, "RewardPick|Cornerstone|RewardsPick")) return Kind.Cornerstone;
            return null;
        }

        void RefreshRoots(float now)
        {
            if (rootTypes == null)
            {
                var all = Refl.GameTypes;
                if (all.Length == 0) return;
                rootTypes = all.Where(t => typeof(MonoBehaviour).IsAssignableFrom(t) && !t.IsAbstract && !t.ContainsGenericParameters
                    && !Ignored.IsMatch(t.Name) && t.Name != "OrdersHUD" && !t.Name.Contains("Poll") && KindOf(t.Name) != null && Regex.IsMatch(t.Name, "(Popup|Panel|Screen|Window|View|HUD)$")).ToList();
                Logger.LogInfo("Fenêtres suivies : " + string.Join(", ", rootTypes.Select(t => t.Name + "=" + KindOf(t.Name)).ToArray()));
            }
            roots.RemoveAll(r => r.Comp == null);
            // Fouiller les objets du jeu coûte cher : seulement les fenêtres pas encore trouvées, une par passage
            // (cinq au début de la partie), jamais toutes d'un coup.
            if (rootTypes.Count == 0) return;
            bool first = typeCursor < rootTypes.Count;
            for (int n = first ? 5 : 1, tries = 0; n > 0 && tries < rootTypes.Count; tries++)
            {
                var t = rootTypes[typeCursor++ % rootTypes.Count];
                if (roots.Any(r => r.Comp.GetType() == t)) continue;
                n--;
                foreach (Component c in Resources.FindObjectsOfTypeAll(t))
                    if (c != null && c.gameObject.scene.IsValid() && !roots.Any(r => ReferenceEquals(r.Comp, c)))
                        roots.Add(new Root { Comp = c, Kind = KindOf(t.Name) });
            }
            nextRoots = now + (typeCursor < rootTypes.Count ? 0 : 20);   // tout est créé au début de la partie : revérifier rarement suffit
        }

        static bool Visible(Component c)
        {
            if (c == null || !c.gameObject.activeInHierarchy) return false;
            // Une fenêtre fermée reste active dans le jeu : seul son contenu est éteint.
            var content = Refl.IsKind(c, "Popup") ? Refl.Get(c, "content") as Component : null;
            if (content != null && !content.gameObject.activeInHierarchy) return false;
            var canvas = c.GetComponentInParent<Canvas>() ?? c.GetComponentInChildren<Canvas>();
            if (canvas == null || !canvas.isActiveAndEnabled) return false;
            for (var t = c.transform; t != null; t = t.parent)
            {
                var g = t.GetComponent<CanvasGroup>();
                if (g != null && g.alpha < 0.3f) return false;
            }
            return true;
        }

        static bool IsOrderPick(Root r) { return Regex.IsMatch(r.Comp.GetType().Name, "Pick(?!ed)"); }
        /// <summary>La liste des missions en cours, toujours affichée à droite de l'écran, n'est pas un choix : seules les vraies fenêtres comptent.</summary>
        static bool InPopup(Component c)
        {
            return c.GetComponentsInParent<MonoBehaviour>(true).Any(m => m != null && Refl.IsGame(m.GetType()) && (Refl.IsKind(m, "Popup") || m.GetType().Name.EndsWith("Popup")));
        }

        void Tick(float now)
        {
            if (showLetters.Value && !game.InGame) WorldTick(now); else worldSlots.Clear();
            if (!showLetters.Value || !game.InGame) { active = false; slots.Clear(); if (!game.InGame) { roots.Clear(); typeCursor = 0; nextRoots = 0; signature = ""; } return; }
            if (now >= nextRoots && (!active || typeCursor < (rootTypes == null ? 1 : rootTypes.Count)))
            {
                double t0 = watch.Elapsed.TotalMilliseconds; RefreshRoots(now); searchMs += watch.Elapsed.TotalMilliseconds - t0;
            }
            if (now >= nextOverrides) { nextOverrides = now + 5; LoadOverrides(); }

            var open = new List<KeyValuePair<Root, List<Slot>>>();
            // La fenêtre « Missions » liste les missions déjà acceptées : si le jeu a une fenêtre de choix à part, elle seule compte.
            bool orderPick = roots.Any(r => r.Kind == Kind.Order && IsOrderPick(r));
            foreach (var r in roots)
            {
                if (!Visible(r.Comp)) { r.Shown = false; continue; }
                if (!r.Shown) { r.Shown = true; r.ShownAt = now; r.NextLook = 0; r.WasFront = false; }
                if (now < r.NextLook || (r.Kind == Kind.Order && (!InPopup(r.Comp) || (orderPick && !IsOrderPick(r))))) continue;
                var s = FindSlots(r.Comp, r.Kind.Value);
                // Un panneau permanent sans choix n'est revu que toutes les 2 s ; une fenêtre qui vient de s'ouvrir, à chaque passage.
                if (s.Count == 0 && now > r.ShownAt + 3) r.NextLook = now + 2;
                if (s.Count > 0) open.Add(new KeyValuePair<Root, List<Slot>>(r, s));
            }
            if (open.Count == 0) { active = false; slots.Clear(); signature = ""; return; }
            var front = open[Layout.Front(open.Select(o => new Seen { ShownAt = o.Key.ShownAt, Cards = o.Value.Count(x => { Box b; return ScreenBox(x.Rect, out b); }) }).ToList())];
            var found = front.Value; var from = front.Key;

            kind = from.Kind.Value; current = from;
            var sig = kind + "|" + string.Join("|", found.Select(x => (x.Option as string ?? Refl.NameOf(x.Option) ?? "") + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(x.Option)).ToArray());
            if (sig != signature || now >= nextContext)
            {
                if (sig != signature) game.ClearLabels();
                scorer = new Scorer(game.ReadContext());
                nextContext = now + 30; signature = sig;
            }
            foreach (var s in found) s.Rating = game.Rate(s.Option, kind, scorer);
            slots = found.Where(s => s.Rating != null).ToList();
            Rating.Compare(slots.Select(s => s.Rating).ToList());
            if (!active) { covered = false; nextCover = 0; }
            active = slots.Count > 0;
            texts = active ? TextBoxes(from.Comp) : new List<Box>();
        }

        // ------------------------------------------------------------------ Carte du monde et embarquement
        List<Slot> worldSlots = new List<Slot>(); WorldReader world; bool embarking; float nextWorldFind, hexSize;
        Component embark, map; readonly List<KeyValuePair<Component, ParticleSystem>> hexes = new List<KeyValuePair<Component, ParticleSystem>>();
        string worldNote = "";

        static Component FindOne(string type)
        {
            var t = Refl.FindType(type); if (t == null) return null;
            foreach (Component c in Resources.FindObjectsOfTypeAll(t)) if (c != null && c.gameObject.scene.IsValid()) return c;
            return null;
        }

        void WorldTick(float now)
        {
            if (world == null) world = new WorldReader(game);
            if ((embark == null || map == null) && now >= nextWorldFind) { nextWorldFind = now + 3; embark = FindOne("EmbarkScreen"); map = FindOne("WorldMap"); hexes.Clear(); }
            var l = new List<Slot>();
            if (now >= nextOverrides) { nextOverrides = now + 5; LoadOverrides(); }
            embarking = embark != null && Equals(Refl.Get(embark, "shown"), true) && Visible(embark);
            if (embarking) Embark(l); else if (map != null && map.gameObject.activeInHierarchy) Hexes(l);
            // Un menu ou une fenêtre ouverte par-dessus cache les lettres.
            var pts = new List<Vector2>(); var at = new List<Slot>();
            foreach (var s in l) { Box b; if (Spot(s, out b)) { pts.Add(new Vector2(b.X + b.W / 2, b.Y + b.H / 2)); at.Add(s); } }
            var top = Pointer.Top(pts);
            worldSlots = at.Where((s, i) => i >= top.Count || top[i] == null || !InPopup(top[i].transform)).ToList();
        }

        /// <summary>Portraits d'une caravane dont le nombre d'habitants est affiché ; ceux marqués « ? » n'en ont pas.</summary>
        static List<KeyValuePair<string, int>> Shown(object caravanSlot)
        {
            var l = new List<KeyValuePair<string, int>>();
            foreach (var o in Refl.Items(Refl.Get(caravanSlot, "raceSlots")))
            {
                var c = o as Component; if (c == null || !c.gameObject.activeInHierarchy) continue;
                int n = 0; if (!Texts(c).Any(t => int.TryParse(Refl.Clean(Refl.Get(t, "text") as string), out n) && n > 0)) continue;
                string race = null;
                foreach (var f in Refl.Fields(c.GetType()))
                {
                    object v; try { v = f.GetValue(c); } catch { continue; }
                    var s = v as string ?? (Refl.IsKind(v, "RaceModel") ? Refl.NameOf(v) : null); if (s != null && Db.Races.ContainsKey(s)) { race = s; break; }
                }
                l.Add(new KeyValuePair<string, int>(race, n));
            }
            return l;
        }

        void Embark(List<Slot> l)
        {
            var field = Refl.Get(embark, "field"); object caravan = null; List<KeyValuePair<string, int>> shown = null; int nc = 0, nb = 0;
            var panel = embark.GetComponentsInChildren<MonoBehaviour>(false).FirstOrDefault(m => m != null && m.GetType().Name == "CaravanPickPanel") as Component;
            if (panel == null) { var fp = Refl.Get(embark, "fieldPanel"); panel = Refl.Get(fp, "caravans") as Component; }
            if (panel != null)
            {
                var current = Refl.Get(panel, "current"); caravan = Refl.Get(current, "state"); shown = Shown(current); var cs = new List<Slot>();
                var states = Refl.Items(Refl.Get(panel, "slots")).Where(o => o as Component != null && Visible((Component)o)).Select(o => Refl.Get(o, "state")).Where(x => x != null).ToList();
                foreach (var o in Refl.Items(Refl.Get(panel, "slots")))
                {
                    var c = o as Component; var st = Refl.Get(o, "state"); if (c == null || st == null || !Visible(c)) continue;
                    var r = world.Caravan(st, field, Shown(o), states); if (r != null) cs.Add(new Slot { Option = st, Rect = c.transform as RectTransform, Rating = r });
                }
                Rating.Compare(cs.Select(x => x.Rating).ToList()); nc = cs.Count; l.AddRange(cs);
            }
            var pick = Refl.Get(embark, "pickScreen") as Component;
            if (pick != null && Visible(pick))
            {
                var ctx = world.Context(field, caravan, shown); var seen = new HashSet<object>();
                foreach (var c in pick.GetComponentsInChildren<MonoBehaviour>(false))
                {
                    if (c == null || c == pick || !Refl.IsGame(c.GetType())) continue;
                    foreach (var f in Refl.Fields(c.GetType()))
                    {
                        if (f.FieldType.IsPrimitive || typeof(Component).IsAssignableFrom(f.FieldType)) continue;
                        object v; try { v = f.GetValue(c); } catch { continue; }
                        if (!WorldReader.IsOption(v) || !seen.Add(v)) continue;
                        var r = world.Bonus(v, ctx); if (r != null) { l.Add(new Slot { Option = v, Rect = c.transform as RectTransform, Rating = r, Small = true }); nb++; }
                        break;
                    }
                }
            }
            worldNote = "embarquement : caravanes " + nc + ", bonus " + nb;
        }

        /// <summary>Notes des seules cases mises en valeur par le jeu : celles où l'on peut s'installer maintenant.</summary>
        void Hexes(List<Slot> l)
        {
            if (hexes.Count == 0)
                foreach (var o in Refl.Items((Refl.Get(map, "fields") as System.Collections.IDictionary ?? new Hashtable()).Values))
                {
                    var c = o as Component; var ps = Refl.Get(Refl.Get(o, "view"), "highlight") as ParticleSystem; if (c != null && ps != null) hexes.Add(new KeyValuePair<Component, ParticleSystem>(c, ps));
                }
            if (hexes.Any(h => h.Key == null || h.Value == null)) { hexes.Clear(); return; }
            var on = hexes.Where(h => h.Value.gameObject.activeInHierarchy && h.Value.isPlaying).Select(h => h.Key).ToList();
            var free = on.Where(c => { var st = Refl.Get(c, "State"); return !Equals(Refl.Get(st, "taken"), true) && !Equals(Refl.Get(st, "blocked"), true); }).ToList();
            worldNote = "carte : " + hexes.Count + " cases, " + on.Count + " mises en valeur, " + free.Count + " libres";
            if (free.Count == 0 || free.Count > 60) return;   // trop de cases : la lecture n'est pas fiable, on se tait
            var seal = world.SealSteps(free.Cast<object>().ToList()); worldNote += " ; " + world.SealNote;
            foreach (var c in free) { var r = world.Field(c, seal); if (r != null) l.Add(new Slot { Option = c, Hex = c.transform, Rating = r }); }
            Rating.Compare(l.Select(x => x.Rating).ToList());
            // Largeur d'une case à l'écran, d'après une voisine.
            var next = Refl.Items(Refl.Get(free[0], "AdjacentFields")).OfType<Component>().FirstOrDefault(); hexSize = 0;
            var cam = Camera.main; if (next != null && cam != null) hexSize = Vector2.Distance(cam.WorldToScreenPoint(free[0].transform.position), cam.WorldToScreenPoint(next.transform.position));
        }

        bool Spot(Slot s, out Box b)
        {
            if (s.Hex == null) return ScreenBox(s.Rect, out b);
            b = new Box(); var cam = Camera.main; if (cam == null || !s.Hex.gameObject.activeInHierarchy) return false;
            var p = cam.WorldToScreenPoint(s.Hex.position); if (p.z <= 0) return false;
            float w = Mathf.Max(40, hexSize); b = new Box(p.x - w * 0.36f, Screen.height - p.y - w * 0.3f, w * 0.72f, w * 0.6f);
            return p.x > 0 && p.y > 0 && p.x < Screen.width && p.y < Screen.height;
        }

        void DrawWorld(float k)
        {
            if (!topLeftOnly.Value)
                foreach (var g in worldSlots.GroupBy(s => new { s.Small, Best = s.Hex != null }))
                {
                    float best = g.Max(s => s.Rating.Score);
                    var at = new List<KeyValuePair<Slot, Box>>(); foreach (var s in g) { Box b; if (Spot(s, out b)) at.Add(new KeyValuePair<Slot, Box>(s, b)); }
                    float px = (g.Key.Small ? 24 : g.Key.Best ? Mathf.Clamp(hexSize / k * 0.3f, 26, 46) : 46) * k;
                    var spots = Layout.Place(at.Select(x => x.Value).ToList(), px, Screen.width, Screen.height, new List<Box>());
                    for (int i = 0; i < spots.Length; i++) Badge(spots[i], at[i].Key.Rating, at[i].Key.Rating.Score >= best);
                }
            if (showDetails.Value || topLeftOnly.Value)
                Panel(k, worldSlots.Max(s => s.Rating.Score), worldSlots.OrderBy(s => s.Small).ThenByDescending(s => s.Rating.Score).Take(14), embarking ? Screen.width / 2f - 215 * k : Screen.width - 442 * k, (embarking ? 74 : 110) * k);
        }

        void LoadOverrides()
        {
            try
            {
                var t = File.GetLastWriteTimeUtc(overridesPath); if (t == overridesTime) return;
                overridesTime = t; Db.LoadOverrides(File.ReadAllLines(overridesPath));
            }
            catch { }
        }

        // ------------------------------------------------------------------ Quelle carte montre quel choix ?
        static bool IsOption(object v, Kind k, HashSet<string> cornerstones)
        {
            var s = v as string; var n = s ?? (v is UnityEngine.Object || Refl.IsKind(v, "EffectModel") ? Refl.NameOf(v) : null);
            switch (k)
            {
                case Kind.Cornerstone: return n != null && (s == null ? Refl.IsKind(v, "EffectModel") : true) && (cornerstones != null ? cornerstones.Contains(n) : s == null || Db.Effects.ContainsKey(n));
                case Kind.Blueprint:
                    if (s != null) return Db.Buildings.ContainsKey(s);
                    return Refl.IsKind(v, "BuildingModel") || v.GetType().Name == "BuildingEffectModel"
                        || (Regex.IsMatch(v.GetType().Name, "^(ReputationReward|BuildingPick)") && !(v is Component) && Refl.Scan(v, 1, null).Buildings.Count == 1);
                case Kind.Order: return s == null && (Regex.IsMatch(v.GetType().Name, "^OrderPick") && !(v is Component) || Refl.IsKind(v, "OrderModel"));
                default: return s == null && !(v is Component) && Regex.IsMatch(v.GetType().Name, "^Newcomer.*Group");
            }
        }

        List<Slot> FindSlots(Component root, Kind k)
        {
            var corner = k == Kind.Cornerstone ? game.CornerstoneOptions() : null;
            if (corner != null && corner.Count == 0) return new List<Slot>();   // aucun pilier à choisir en ce moment

            // 1) Le composant de la carte garde une référence vers le choix.
            var groups = new Dictionary<Type, List<Slot>>();
            foreach (var c in root.GetComponentsInChildren<MonoBehaviour>(false))
            {
                if (c == null || c == root || !Refl.IsGame(c.GetType())) continue;
                var rt = c.transform as RectTransform; if (rt == null) continue;
                foreach (var f in Refl.Fields(c.GetType()))
                {
                    if (f.FieldType.IsPrimitive || f.FieldType.IsEnum || typeof(Component).IsAssignableFrom(f.FieldType)) continue;
                    object v; try { v = f.GetValue(c); } catch { continue; }
                    if (v == null || !IsOption(v, k, corner)) continue;
                    List<Slot> l; if (!groups.TryGetValue(c.GetType(), out l)) groups[c.GetType()] = l = new List<Slot>();
                    l.Add(new Slot { Option = v, Rect = rt }); break;
                }
            }
            var best = groups.Values.Where(g => g.Count <= 10)
                .OrderByDescending(g => k == Kind.Order && g[0].Option.GetType().Name.StartsWith("OrderPick")).ThenByDescending(g => g.Count >= 2).ThenByDescending(g => g.Average(s => Area(s.Rect))).FirstOrDefault();
            if (best != null) return best;

            // 2) Sinon on reconnaît le nom affiché sur la carte.
            var names = new Dictionary<string, string>();
            IEnumerable<string> pool = k == Kind.Cornerstone ? (corner ?? (IEnumerable<string>)Db.Effects.Keys) : k == Kind.Blueprint ? Db.Buildings.Keys : k == Kind.Order ? game.Orders.Keys : new string[0];
            foreach (var n in pool) { var d = game.Label(n); if (!string.IsNullOrEmpty(d)) names[d.ToLowerInvariant()] = n; }
            var hits = new List<KeyValuePair<string, Transform>>();
            if (names.Count > 0)
                foreach (var t in Texts(root))
                {
                    string n; if (names.TryGetValue(Refl.Clean(Refl.Get(t, "text") as string).ToLowerInvariant(), out n) && !hits.Any(h => h.Key == n)) hits.Add(new KeyValuePair<string, Transform>(n, t.transform));
                }
            if (hits.Count > 0 && hits.Count <= 10)
                return hits.Select(h => new Slot { Option = h.Key, Rect = CardOf(h.Value, root.transform, hits.Select(x => x.Value).Where(x => x != h.Value).ToList()) }).ToList();

            if (!showDetails.Value && !topLeftOnly.Value) return new List<Slot>();   // sans panneau, des notes sans carte ne servent à rien
            // 3) Sinon la liste vient du service, et la note va dans le panneau.
            if (k == Kind.Cornerstone && corner != null) return corner.Select(n => new Slot { Option = n }).ToList();
            if (k == Kind.Newcomers) return game.NewcomerGroups().Select(g => new Slot { Option = g }).ToList();
            return new List<Slot>();
        }

        /// <summary>Remonte du texte jusqu'au plus grand parent qui ne contient aucun autre choix.</summary>
        static RectTransform CardOf(Transform t, Transform root, List<Transform> others)
        {
            var cur = t;
            for (int i = 0; others.Count == 0 ? i < 2 : cur.parent != null; i++)
            {
                var p = cur.parent;
                if (p == null || p == root || !(p is RectTransform) || others.Any(o => o.IsChildOf(p))) break;
                cur = p;
            }
            return cur as RectTransform;
        }

        static IEnumerable<Component> Texts(Component root)
        {
            return root.GetComponentsInChildren<MonoBehaviour>(false).Where(c => c != null && c.isActiveAndEnabled && (Refl.IsKind(c, "TMP_Text") || c.GetType().FullName == "UnityEngine.UI.Text")).Cast<Component>();
        }

        List<Box> TextBoxes(Component root)
        {
            var l = new List<Box>();
            foreach (var t in Texts(root))
            {
                if (Refl.Clean(Refl.Get(t, "text") as string).Length == 0) continue;
                Box b; if (ScreenBox(t.transform as RectTransform, out b)) l.Add(b);
            }
            return l;
        }

        static float Area(RectTransform r) { return Mathf.Abs(r.rect.width * r.rect.height); }

        static readonly Vector3[] corners = new Vector3[4];
        static bool ScreenBox(RectTransform r, out Box b)
        {
            b = new Box();
            if (r == null || !r.gameObject.activeInHierarchy) return false;
            var canvas = r.GetComponentInParent<Canvas>(); if (canvas == null) return false;
            canvas = canvas.rootCanvas;
            var cam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera ?? Camera.main;
            r.GetWorldCorners(corners);
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            foreach (var w in corners)
            {
                var p = cam == null ? w : cam.WorldToScreenPoint(w);
                x0 = Mathf.Min(x0, p.x); x1 = Mathf.Max(x1, p.x); y0 = Mathf.Min(y0, p.y); y1 = Mathf.Max(y1, p.y);
            }
            b = new Box(x0, Screen.height - y1, x1 - x0, y1 - y0);
            return b.W > 1 && b.H > 1 && b.X < Screen.width && b.Y < Screen.height && b.X + b.W > 0 && b.Y + b.H > 0;
        }

        // ------------------------------------------------------------------ Dessin (n'intercepte aucun clic)
        static readonly Dictionary<string, Color> Colors = new Dictionary<string, Color>
        {
            { "S", new Color(1f, .78f, .2f) }, { "A", new Color(.42f, .82f, .38f) }, { "B", new Color(.3f, .72f, .85f) },
            { "C", new Color(.86f, .84f, .74f) }, { "D", new Color(.95f, .57f, .25f) }, { "E", new Color(.88f, .3f, .28f) }
        };
        Texture2D disc, panel; GUIStyle letter, line, small;

        void Styles()
        {
            if (disc != null) return;
            disc = new Texture2D(64, 64, TextureFormat.ARGB32, false) { hideFlags = HideFlags.HideAndDontSave };
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                {
                    float d = Mathf.Sqrt((x - 31.5f) * (x - 31.5f) + (y - 31.5f) * (y - 31.5f));
                    disc.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp01(31.5f - d)));
                }
            disc.Apply();
            panel = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave }; panel.SetPixel(0, 0, new Color(.06f, .07f, .1f, .9f)); panel.Apply();
            letter = new GUIStyle { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            line = new GUIStyle { fontStyle = FontStyle.Bold, clipping = TextClipping.Clip }; line.normal.textColor = Color.white;
            small = new GUIStyle { wordWrap = true }; small.normal.textColor = new Color(.8f, .82f, .86f);
        }

        void Badge(Box b, Rating r, bool best)
        {
            var old = GUI.color; float m = b.W * 0.07f;
            GUI.color = best ? Color.white : new Color(0, 0, 0, .85f); GUI.DrawTexture(new Rect(b.X, b.Y, b.W, b.H), disc);
            GUI.color = new Color(.07f, .08f, .11f, 1); GUI.DrawTexture(new Rect(b.X + m, b.Y + m, b.W - 2 * m, b.H - 2 * m), disc);
            GUI.color = old;
            letter.fontSize = Mathf.RoundToInt(b.W * 0.62f); letter.normal.textColor = Colors[r.Grade];
            GUI.Label(new Rect(b.X, b.Y, b.W, b.H), r.Grade, letter);
            if (r.Rank == 0) return;
            // Rang en petit, en bas à droite de la lettre.
            float s = b.W * 0.42f; var n = new Rect(b.X + b.W - s, b.Y + b.H - s, s, s);
            GUI.color = best ? Color.white : new Color(.75f, .77f, .82f); GUI.DrawTexture(n, disc); GUI.color = old;
            letter.fontSize = Mathf.RoundToInt(s * 0.72f); letter.normal.textColor = new Color(.07f, .08f, .11f);
            GUI.Label(n, r.Rank.ToString(), letter);
        }

        void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || (!active && worldSlots.Count == 0 && (message == null || Time.unscaledTime >= messageUntil))) return;
            float k = Screen.height / 1080f * size.Value;
            Styles();
            if (message != null && Time.unscaledTime < messageUntil)
            {
                line.fontSize = Mathf.RoundToInt(18 * k);
                GUI.DrawTexture(new Rect(12 * k, 12 * k, 760 * k, 34 * k), panel); GUI.Label(new Rect(22 * k, 18 * k, 740 * k, 26 * k), message, line);
            }
            if (!active && worldSlots.Count > 0) { DrawWorld(k); return; }
            if (!active || covered || slots.Count == 0) return;

            float top = slots.Max(s => s.Rating.Score);
            if (!topLeftOnly.Value)
            {
                var boxes = new List<KeyValuePair<Slot, Box>>();
                foreach (var s in slots) { Box b; if (ScreenBox(s.Rect, out b)) boxes.Add(new KeyValuePair<Slot, Box>(s, b)); }
                var spots = Layout.Place(boxes.Select(x => x.Value).ToList(), 46 * k, Screen.width, Screen.height, texts);
                for (int i = 0; i < spots.Length; i++)
                {
                    var r = boxes[i].Key.Rating; Badge(spots[i], r, r.Score >= top);
                }
            }
            // Le panneau ne s'ouvre jamais seul : uniquement avec F8 ou le réglage dédié.
            if (showDetails.Value || topLeftOnly.Value) Panel(k, top, slots.OrderByDescending(s => s.Rating.Score), 12 * k, 54 * k);
        }

        void Panel(float k, float top, IEnumerable<Slot> list, float x, float y)
        {
            float w = 430 * k, bs = 34 * k;
            line.fontSize = Mathf.RoundToInt(17 * k); small.fontSize = Mathf.RoundToInt(13.5f * k);
            var rows = list.Select(s =>
            {
                var why = showDetails.Value ? s.Rating.Reasons(3) : "";
                return new { s.Rating, Why = why, H = Mathf.Max(bs, 24 * k + (why.Length > 0 ? small.CalcHeight(new GUIContent(why), w - bs - 34 * k) : 0)) + 8 * k };
            }).ToList();
            GUI.DrawTexture(new Rect(x, y, w, rows.Sum(r => r.H) + 10 * k), panel);
            y += 8 * k;
            foreach (var r in rows)
            {
                Badge(new Box(x + 8 * k, y, bs, bs), r.Rating, r.Rating.Score >= top);
                GUI.Label(new Rect(x + bs + 18 * k, y + 1 * k, w - bs - 26 * k, 24 * k), r.Rating.Title ?? "?", line);
                if (r.Why.Length > 0) GUI.Label(new Rect(x + bs + 18 * k, y + 24 * k, w - bs - 34 * k, r.H), r.Why, small);
                y += r.H;
            }
        }

        // ------------------------------------------------------------------ Diagnostic
        static string TypeName(Type t) { return !t.IsGenericType ? t.Name : t.Name.Split('`')[0] + "<" + string.Join(",", t.GetGenericArguments().Select(TypeName).ToArray()) + ">"; }
        void Diagnostic()
        {
            var sb = new StringBuilder();
            Action<string, Action> part = (t, a) => { sb.AppendLine().AppendLine("## " + t); try { a(); } catch (Exception e) { sb.AppendLine("ERREUR " + e); } };
            sb.AppendLine("Storm Advisor " + Version + " — jeu " + Application.version + " — Unity " + Application.unityVersion + " — " + Screen.width + "x" + Screen.height + " — " + DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss") + (game.InGame ? " — pendant une partie" : " — hors partie"));
            part("Temps pris par le mod", () => sb.AppendLine(string.Format("{0} passages, moyenne {1:0.00} ms, maximum {2:0.00} ms ; pendant un choix : {3} passages, moyenne {4:0.00} ms ; recherche des fenêtres : {6:0} ms en tout ; {5:0.000} % du temps",
                ticks, totalMs / Math.Max(1, ticks), maxMs, choiceTicks, choiceMs / Math.Max(1, choiceTicks), totalMs / 10 / Math.Max(1, Time.unscaledTime - measuredSince), searchMs)));
            part("Fenêtres suivies", () => { foreach (var r in roots) sb.AppendLine(r.Comp.GetType().Name + "=" + r.Kind + " visible=" + r.Shown); });
            part("Partie", () => { sb.AppendLine("InGame=" + game.InGame); game.ReadContext(); foreach (var n in game.Notes) sb.AppendLine(n); });
            part("Réglages", () => sb.AppendLine(string.Format("effets {0}, bâtiments {1}, produits {2}, ordres {3}, espèces {4}", game.Effects.Count, game.Buildings.Count, game.Goods.Count, game.Orders.Count, game.Races.Count)));
            part("Piliers proposés", () => { var c = game.CornerstoneOptions(); sb.AppendLine(c == null ? "NON LUS" : string.Join(", ", c.ToArray())); });
            part("Notes affichées", () => { foreach (var s in slots) sb.AppendLine(kind + " | n°" + s.Rating.Rank + " " + s.Rating.Grade + " " + s.Rating.Score.ToString("0") + " | " + s.Rating.Title + " | " + s.Rating.Reasons(9)); });
            part("Notes avant la partie", () => { sb.AppendLine(worldNote); if (embarking) { var pn = Refl.Get(Refl.Get(embark, "fieldPanel"), "caravans"); foreach (var o in Refl.Items(Refl.Get(pn, "slots"))) { var st = Refl.Get(o, "state"); sb.AppendLine("caravane : portraits " + string.Join(", ", Shown(o).Select(x => (x.Key ?? "?") + "=" + x.Value).ToArray()) + " ; révélées " + Refl.Get(st, "revealedRaces") + " ; suppléments " + string.Join(", ", Refl.Scan(Refl.Get(st, "bonusEmbarkGoods"), 3, null).Goods.Select(g => g.Key + "×" + g.Value).ToArray())); } } foreach (var s in worldSlots) { Box b; Spot(s, out b); sb.AppendLine((s.Hex != null ? "lieu" : s.Small ? "bonus" : "caravane") + " | " + s.Rating.Grade + " " + s.Rating.Score.ToString("0") + " | " + s.Rating.Title + " | " + s.Rating.Reasons(9) + string.Format(" @ {0:0},{1:0} {2:0}x{3:0}", b.X, b.Y, b.W, b.H)); } });
            part("Premier plan", () =>
            {
                sb.AppendLine("mesure " + Pointer.State + " ; choix caché=" + covered);
                foreach (var s in slots)
                {
                    Box b; if (!ScreenBox(s.Rect, out b)) continue;
                    foreach (var g in Pointer.Top(new[] { new Vector2(b.X + b.W * 0.5f, b.Y + b.H * 0.3f) }))
                    {
                        var names = new List<string>(); for (var t = g == null ? null : g.transform; t != null; t = t.parent) names.Insert(0, t.name);
                        sb.AppendLine(s.Rating.Title + " : " + (names.Count == 0 ? "rien" : string.Join("/", names.ToArray())));
                    }
                }
            });
            part("Placement", () =>
            {
                Func<Box, string> str = b => string.Format("x={0:0} y={1:0} l={2:0} h={3:0}", b.X, b.Y, b.W, b.H);
                foreach (var s in slots) { Box b; sb.AppendLine("carte " + (s.Rect == null ? "NON TROUVÉE" : s.Rect.name + " " + (ScreenBox(s.Rect, out b) ? str(b) : "hors écran"))); }
                foreach (var b in texts) sb.AppendLine("texte " + str(b));
            });
            part("Fenêtres ouvertes", () =>
            {
                foreach (var t in Refl.GameTypes.Where(t => typeof(MonoBehaviour).IsAssignableFrom(t) && !t.IsAbstract && !t.ContainsGenericParameters && Regex.IsMatch(t.Name, "Popup$|Panel$")))
                    foreach (Component c in Resources.FindObjectsOfTypeAll(t))
                    {
                        if (c == null || !c.gameObject.scene.IsValid() || !c.gameObject.activeInHierarchy) continue;
                        sb.AppendLine("- " + t.FullName + " visible=" + Visible(c));
                        if (!Regex.IsMatch(t.Name, "Popup$") || !Visible(c)) continue;
                        foreach (var g in c.GetComponentsInChildren<MonoBehaviour>(false).Where(m => m != null && Refl.IsGame(m.GetType())).GroupBy(m => m.GetType()))
                            sb.AppendLine("    " + g.Key.Name + " ×" + g.Count() + " { " + string.Join(", ", Refl.Fields(g.Key).Select(f => f.FieldType.Name + " " + f.Name).ToArray()) + " }");
                    }
            });
            part("Objectifs lus", () => { foreach (var o in game.LastObjectives.Keys) sb.AppendLine(o); });
            part("Services", () => { foreach (var hub in new[] { "GameMB", "MB", "WorldMB" }) { var t = Refl.FindType(hub); if (t != null) sb.AppendLine(hub + " : " + string.Join(", ", Refl.Statics(t, new Regex("Service$")).Select(x => x.Key + "=" + (x.Value == null ? "-" : x.Value.GetType().Name)).ToArray())); } });
            Func<Type, string> desc = t => t.FullName + " { " + string.Join(", ", Refl.Fields(t).Select(f => TypeName(f.FieldType) + " " + f.Name).ToArray()) + " }";
            part("Types de carte et d'objectifs", () =>
            {
                foreach (var t in Refl.GameTypes.Where(t => !t.IsEnum && !t.Name.Contains("<") && (t.Name.StartsWith("Field") && !typeof(Component).IsAssignableFrom(t) || Regex.IsMatch(t.Name, "^(Glade|GladeState|GladesService|Deposits?(State|Service)|ResourceDeposit(State|Model)?|Lake(State|Model|sService)?|Ore(State|Model|Service)?|Grass(Service|State)?|GrassState|House(State|Model)?|MapState|WorldState|OrderLogicsSet|MapService|Map|Field|FieldType|IMapService|BiomeModel|BiomeService|ConditionsState|ConditionsService|EffectsState|PerksState)$") || t.Name.EndsWith("Logic") && t.Namespace.Contains("Orders")))) sb.AppendLine(desc(t));
                foreach (var t in Refl.GameTypes.Where(t => Regex.IsMatch(t.Name, "^(ReputationService|House)$"))) sb.AppendLine(t.Name + " méthodes : " + string.Join(", ", t.GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public).Where(m => m.GetParameters().Length == 0 && (m.ReturnType == typeof(int) || m.ReturnType == typeof(float))).Select(m => m.Name).Distinct().ToArray()));
            });
            if (!game.InGame) part("Carte du monde et préparation", () =>
            {
                foreach (var g in Resources.FindObjectsOfTypeAll<MonoBehaviour>().Where(m => m != null && m.gameObject.scene.IsValid() && m.isActiveAndEnabled && Refl.IsGame(m.GetType()) && Regex.IsMatch(m.GetType().FullName, "World|Embark|Caravan")).GroupBy(m => m.GetType()))
                {
                    Box b; var boxes = g.Where(m => m.transform is RectTransform && ScreenBox((RectTransform)m.transform, out b)).Take(12).Select(m => { Box q; ScreenBox((RectTransform)m.transform, out q); return string.Format("{0:0},{1:0} {2:0}x{3:0}", q.X, q.Y, q.W, q.H); }).ToArray();
                    sb.AppendLine("×" + g.Count() + " " + desc(g.Key) + (boxes.Length > 0 ? " @ " + string.Join(" | ", boxes) : ""));
                }
                foreach (var t in Refl.GameTypes.Where(t => !typeof(Component).IsAssignableFrom(t) && !t.IsInterface && !t.Name.Contains("<") && Regex.IsMatch(t.Name, "^(WorldFieldState|Embark.*(State|Model|Service)|Caravan.*(State|Model)?|BiomeModel|WorldMapService|WorldEmbarkService|WorldModifier.*|ConditionsState)$"))) sb.AppendLine(desc(t));
            });
            if (!game.InGame) part("Contenu de la carte du monde", () =>
            {
                Func<object, string> facts = o =>
                {
                    var f = Refl.Scan(o, 4, null); if (f.Empty) return null;
                    return string.Join(" ; ", new[] { string.Join(", ", f.Races.Select(x => x.Key + "×" + x.Value).ToArray()), string.Join(", ", f.Goods.Select(x => x.Key + "×" + x.Value).ToArray()), string.Join(", ", f.Buildings.ToArray()), string.Join(", ", f.Effects.ToArray()) }.Where(x => x.Length > 0).ToArray());
                };
                Func<string, string> cut = t => t != null && t.Length > 900 ? t.Substring(0, 900) + "…" : t;
                // Valeurs des services et de l'état de la carte
                foreach (var hub in new[] { "WorldMB", "MB" })
                {
                    var t = Refl.FindType(hub); if (t == null) continue;
                    foreach (var x in Refl.Statics(t, new Regex("^(World|Cycle|MetaState).*Service$")).Where(x => x.Value != null))
                    {
                        sb.AppendLine("SERVICE " + hub + "." + x.Key + " = " + desc(x.Value.GetType()) + " props { " + string.Join(", ", x.Value.GetType().GetProperties().Select(p => TypeName(p.PropertyType) + " " + p.Name).ToArray()) + " } méthodes { " + string.Join(", ", x.Value.GetType().GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly).Where(m => !m.IsSpecialName).Select(m => TypeName(m.ReturnType) + " " + m.Name + "(" + string.Join(",", m.GetParameters().Select(p => TypeName(p.ParameterType)).ToArray()) + ")").ToArray()) + " }");
                    }
                }
                // Ce que montre chaque élément visible : espèces, produits, effets
                foreach (var g in Resources.FindObjectsOfTypeAll<MonoBehaviour>().Where(m => m != null && m.gameObject.scene.IsValid() && m.isActiveAndEnabled && Refl.IsGame(m.GetType())).GroupBy(m => m.GetType()))
                {
                    bool named = Regex.IsMatch(g.Key.FullName, "WorldMap|Embark|Caravan"); int n = 0;
                    foreach (var m in g)
                    {
                        if (n >= 12) break;
                        Box b; var rt = m.transform as RectTransform; bool on = rt != null && ScreenBox(rt, out b); if (!on && !named) continue;
                        string f; try { f = cut(facts(m)); } catch (Exception e) { f = "erreur " + e.Message; }
                        if (f == null) continue;
                        n++; b = new Box(); if (rt != null) ScreenBox(rt, out b);
                        sb.AppendLine(g.Key.Name + " \"" + m.name + "\" dans \"" + (m.transform.parent == null ? "" : m.transform.parent.name) + "\" @ " + string.Format("{0:0},{1:0} {2:0}x{3:0}", b.X, b.Y, b.W, b.H) + " : " + f);
                    }
                }
                foreach (var t in Refl.GameTypes.Where(t => !t.IsInterface && !t.Name.Contains("<") && (Regex.IsMatch(t.Name, "PickState$|PickScreen$|PickSlot$|^ModifierModel$|^WorldSeal(State|Model)$|^WorldEventState$|^FieldState$|^Map`1$") || t.FullName.Contains("Embark") || t.FullName.Contains("Caravan")))) sb.AppendLine("TYPE " + desc(t));
            });
            part("Types utiles", () =>
            {
                foreach (var t in Refl.GameTypes.Where(t => !t.Name.Contains("<") && Regex.IsMatch(t.Name, "^(I?(Cornerstones|ReputationRewards|Newcomers|Orders|Villagers|Storage|Hostility|Reputation|GameContent)Service|Order(State|PickState|Model)|RewardPickState|ReputationReward.*|Newcomer.*|ContentState|ActorsState|VillagerState|HostilityState|ReputationState)$")))
                    sb.AppendLine(t.FullName + " { " + string.Join(", ", Refl.Fields(t).Select(f => f.FieldType.Name + " " + f.Name).ToArray()) + " } props { " + string.Join(", ", t.GetProperties().Select(p => p.Name).ToArray()) + " }");
            });
            try
            {
                // Deux noms : le fichier pris sur la carte du monde ne remplace pas celui pris pendant une partie.
                var file = game.InGame ? "StormAdvisor-diagnostic-partie.txt" : "StormAdvisor-diagnostic-carte.txt";
                var path = Path.Combine(Paths.BepInExRootPath, file);
                File.WriteAllText(path, sb.ToString()); Say("Diagnostic écrit : BepInEx\\" + file, 10); Logger.LogInfo(path);
            }
            catch (Exception e) { Say("Diagnostic impossible : " + e.Message); }
        }
    }
}
