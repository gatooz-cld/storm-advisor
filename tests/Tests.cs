using System; using System.Collections.Generic; using System.Linq; using Eremite; using Eremite.Model; using Eremite.Model.Orders; using Eremite.Model.State; using StormAdvisor;
static class T
{
    static int fail, n;
    static void Ok(bool c, string s) { n++; if (!c) { fail++; Console.WriteLine("ÉCHEC : " + s); } }
    static LocaText L(string s) => new LocaText { t = s };
    static void Main()
    {
        var set = MB.Set;
        set.Goods = Db.Goods.Select(g => new GoodModel { name = g, displayName = L("fr " + g.Substring(g.IndexOf(']') + 1).Trim()) }).ToArray();
        set.Races = Db.Races.Keys.Select(g => new RaceModel { name = g, displayName = L(g) }).ToArray();
        set.Buildings = Db.Buildings.Values.Select(g => new BuildingModel { name = g.Name, displayName = L("<b>" + g.English + "</b>") }).ToArray();
        GoodModel G(string s) => set.Goods.First(x => x.name.EndsWith("] " + s)); BuildingModel B(string s) => set.Buildings.First(x => x.name == s);
        set.effects = Db.Effects.Values.Select(e => new EffectModel { name = e.Name, displayName = L(e.English) })
            .Append(new BuildingEffectModel { name = "Cookhouse Blueprint", displayName = L("Cookhouse"), building = B("Cookhouse") })
            .Append(new GoodsEffectModel { name = "Amber 20", good = new GoodRef { good = G("Amber"), amount = 20 } })
            .Append(new EffectModel { name = "Nouveau pilier", displayName = L("Nouveau"), rarity = "Legendary" }).ToArray();
        OrderModel O(string nm, params OrderLogic[] l) => new OrderModel { name = nm, displayName = L(nm), logicsSets = new[] { new LogicsSet { logics = new OrderLogic[] { new RaceLogic { race = set.Races.First(r => r.name == "Bat"), amount = 3 } } }, new LogicsSet { logics = l } }, rewards1 = new RewardEntry[0] };
        set.orders = new[] { O("Facile", new GoodLogic { good = new GoodRef { good = G("Planks"), amount = 20 } }), O("Dur", new GoodLogic { good = new GoodRef { good = G("Wine"), amount = 40 } }), O("Impossible", new RaceLogic { race = set.Races.First(r => r.name == "Frog"), amount = 6 }) };

        // Partie : humains + lézards + renards, une scierie et des camps, année 2
        foreach (var (r, c) in new[] { ("Human", 8), ("Lizard", 6), ("Foxes", 4) }) GameMB.V.Races[r] = Enumerable.Repeat(new object(), c).ToList();
        int id = 0; foreach (var b in new[] { "Lumbermill", "Primitive Trapper's Camp", "Primitive Forager's Camp", "Crude Workstation", "Field Kitchen", "SmallFarm" }) GameMB.B.Buildings[id++] = new Eremite.Services.Building { BuildingModel = B(b) };
        GameMB.S.Content.buildings.Add("Brewery");
        GameMB.St.g["[Mat Processed] Planks"] = 45; GameMB.St.g["[Mat Raw] Wood"] = 120; GameMB.St.g["[Food Raw] Meat"] = 60; GameMB.St.g["[Valuable] Amber"] = 12; GameMB.H.Level.Value = 4;
        GameMB.C.Picks.Add(new RewardPickState { options = new List<string> { "Hostility for Sales", "Beaver Resolve for Wine Prod" } });

        var gr = new GameReader(); Ok(gr.InGame, "InGame");
        var ctx = gr.ReadContext(); foreach (var x in gr.Notes) Console.WriteLine("  " + x);
        Ok(ctx.Races.Count == 3 && ctx.Races["Human"] == 8, "espèces"); Ok(ctx.Stock("[Mat Processed] Planks") == 45 && ctx.GoodsKnown, "stocks");
        Ok(ctx.Built.Count == 6 && ctx.Unlocked.Contains("Brewery"), "bâtiments"); Ok(ctx.Year == 2 && ctx.Hostility == 4, "année/hostilité");
        Ok(gr.CornerstoneOptions().Count == 2, "piliers proposés"); Ok(gr.Label("Cookhouse") == "Cookhouse", "balises retirées");
        var s = new Scorer(ctx);
        Rating P(object o, Kind k) { var r = gr.Rate(o, k, s); if (r != null) Console.WriteLine($"  {k,-11} {r.Grade} {r.Score,3:0} {r.Title,-32} {r.Reasons(3)}"); return r; }

        var pt = P("Hostility for Sales", Kind.Cornerstone); var vt = P("Beaver Resolve for Wine Prod", Kind.Cornerstone);
        Ok(pt.Grade == "S", "Protected Trade = S"); Ok(vt.Grade == "E", "Vineyard Town sans castor = E");
        foreach (var e in new[] { "No Quality Control", "Lost Supplies", "Meat Specialization", "Bigger Pans", "Back to Nature", "Fox Friendship", "Harpy Friendship", "Firelink Ritual", "Calming Water", "Grain Delivery Line", "Rebellious Spirit", "Woodcutter's Prayer", "Local Taxes" }) P(Db.Effects.Values.First(x => x.English == e).Name, Kind.Cornerstone);
        Ok(P("Extra Fox Newcommers", Kind.Cornerstone).Score > P("Extra Harpy Newcommers", Kind.Cornerstone).Score + 30, "espèce présente > absente");
        Ok(P("Nouveau pilier", Kind.Cornerstone).Grade == "B", "pilier inconnu");
        var bl = Db.Buildings.Keys.Where(x => !x.StartsWith("Flawless") && !x.StartsWith("Holy") && !x.StartsWith("Hallowed") && !x.StartsWith("Primitive")).Select(x => (x, r: s.Building(x))).OrderByDescending(x => x.r.Score).ToList();
        Console.WriteLine("  PLANS " + string.Join(" ", bl.GroupBy(x => x.r.Grade).Select(g => "\n   " + g.Key + ": " + string.Join(", ", g.Select(x => x.x + " " + x.r.Score.ToString("0"))))));
        Ok(P(set.effects.First(x => x.name == "Cookhouse Blueprint"), Kind.Blueprint).Title == "Cookhouse", "plan -> bâtiment"); P("Clan Hall", Kind.Blueprint); P("Smelter", Kind.Blueprint);
        Ok(s.Building("Lumbermill").Grade == "E", "bâtiment déjà possédé");
        Ok(bl.Select(x => x.r.Grade).Distinct().Count() >= 5, "les plans se répartissent sur l'échelle");
        var o1 = P(new OrderPickState { model = "Facile", setIndex = 1, rewards = new List<string> { "Cookhouse Blueprint" } }, Kind.Order);
        var o2 = P(new OrderPickState { model = "Dur", setIndex = 1, rewards = new List<string> { "Amber 20" } }, Kind.Order);
        var o3 = P(new OrderPickState { model = "Impossible", setIndex = 1, rewards = new List<string> { "Hostility for Sales" } }, Kind.Order);
        Ok(o1.Score > o2.Score && o2.Score > o3.Score, "ordres : facile > dur > impossible"); Ok(!o1.Why.Any(w => w.Value.Contains("Chauves")), "seule la variante setIndex est lue");
        GameMB.S.Newcomers.newcomers.Add(new NewcomersGroup { races = new() { ["Lizard"] = 3, ["Human"] = 3 }, goods = new() { new Good { name = "[Valuable] Amber", amount = 15 } } });
        GameMB.S.Newcomers.newcomers.Add(new NewcomersGroup { races = new() { ["Foxes"] = 2 }, goods = new() { new Good { name = "[Mat Raw] Clay", amount = 10 } } });
        var ng = gr.NewcomerGroups(); Ok(ng.Count == 2, "groupes de nouveaux venus : " + ng.Count);
        var nw = ng.Select(x => P(x, Kind.Newcomers)).ToList(); Ok(nw[0].Score > nw[1].Score && nw[0].Title.Contains("3"), "meilleur groupe");
        Db.LoadOverrides(new[] { "# x", "Vineyard Town = S" }); Ok(s.Effect("Beaver Resolve for Wine Prod", null, null).Grade == "S", "note perso"); Db.LoadOverrides(new string[0]);
        // Rien de lisible : jamais d'exception, notes de base
        var s0 = new Scorer(new Ctx()); foreach (var e in Db.Effects.Keys) { var q = s0.Effect(e, null, null); Ok(q.Score >= 0 && q.Score <= 100, e); } foreach (var b in Db.Buildings.Keys) s0.Building(b);
        // Répartition des piliers dans cette partie
        Console.WriteLine("  PILIERS " + string.Join(" ", Db.Effects.Values.GroupBy(e => e.English).Select(g => s.Effect(g.First().Name, null, null).Grade).GroupBy(g => g).OrderBy(g => "SABCDE".IndexOf(g.Key)).Select(g => g.Key + "=" + g.Count())));
        // Placement
        // Fenêtre « Bonus de réputation » mesurée sur une vraie capture 1920x1080.
        var four = new[] { new Box(465, 566, 234, 308), new Box(717, 566, 234, 308), new Box(969, 566, 234, 308), new Box(1221, 566, 234, 308) };
        var titles = four.Select(c => new Box(c.X + 18, 607, 198, 22)).ToArray();
        void Corner(Box[] tx, string why)
        {
            var ps = Layout.Place(four, 46, 1920, 1080, tx);
            Ok(Enumerable.Range(0, 4).All(i => ps[i].X < four[i].X && ps[i].X + 46 > four[i].X && ps[i].Y < four[i].Y && ps[i].Y + 46 > four[i].Y), why + " : sur le coin en haut à gauche");
            Ok(ps.Select(x => x.Y).Distinct().Count() == 1 && Enumerable.Range(1, 3).All(i => Math.Abs(ps[i].X - ps[i - 1].X - 252) < 0.01f), why + " : alignées");
            Ok(!ps.Any(x => tx.Any(x.Hits)), why + " : titres lisibles");
            Ok(!Enumerable.Range(1, 3).Any(i => ps[i].Hits(four[i - 1])), why + " : n'empiète pas sur la carte voisine");
        }
        Corner(titles, "titres réels");
        Corner(titles.Append(new Box(1225, 580, 200, 40)).ToArray(), "titre haut placé");
        var edge = Layout.Place(new[] { new Box(0, 0, 300, 300) }, 46, 1920, 1080, new Box[0])[0]; Ok(edge.X >= 0 && edge.Y >= 0, "reste dans l'écran");
        // Fenêtre au premier plan : 3 missions en cours derrière, 2 nouvelles devant (vraie capture)
        int F(params (float t, int n)[] w) => Layout.Front(w.Select(x => new Seen { ShownAt = x.t, Cards = x.n }).ToList());
        Ok(F((10, 3), (12, 2)) == 1 && F((12, 2), (10, 3)) == 0, "la dernière fenêtre ouverte l'emporte");
        Ok(F((10, 3), (12, 0)) == 0, "une fenêtre sans carte visible ne gagne pas"); Ok(F((10, 1), (10, 3)) == 1 && F() == -1, "ouvertes ensemble : le plus de cartes");
        // Besoins des nouveaux venus : ville du diagnostic réel (3 maisons de castor, une grande hutte)
        var town = new Ctx { Year = 3, Hostility = 0, GoodsKnown = true, BuildingsKnown = true }; town.Races["Beaver"] = 5; town.Races["Lizard"] = 6; town.Races["Foxes"] = 1;
        foreach (var b in new[] { "Big Shelter", "Beaver House", "Stonecutter's Camp", "Trapper's Camp", "Harvester Camp", "Primitive Forager's Camp", "Crude Workstation", "Makeshift Post", "Cookhouse", "Carpenter", "Trading Post", "Rain Catcher" }) town.Built[b] = 1;
        (int met, int total) Cov(string race) { new Scorer(town).Coverage(Db.Races[race], out var m, out var tt, out var pp); Ok(pp >= 0 && pp <= 1, "part"); return (m, tt); }
        Ok(Cov("Beaver") == (2, 8), "castors logés : " + Cov("Beaver")); Ok(Cov("Lizard").met >= 1 && Cov("Lizard").total == 8, "lézards : " + Cov("Lizard"));
        Ok(Db.Races.Keys.All(x => Cov(x).total == 8), "8 besoins par espèce, comme à l'écran");
        Ok(Db.Races.Values.All(x => x.Housing.Contains("Any Housing") == (x.Name != "Frog")) && Db.Races["Foxes"].Housing.Contains("Fox Housing"), "toit simple : tous sauf les grenouilles");
        town.Fulfilled["Beaver"] = new() { ["Leasiure"] = 1, ["Clothes"] = 0.6f, ["Biscuits"] = 0.2f }; Ok(Cov("Beaver").met == 4, "besoins remplis lus dans le jeu : " + Cov("Beaver"));
        town.Fulfilled.Clear(); town.Built["Haunted Ruined Lizard House"] = 1; var lz = Cov("Lizard").met; town.Built["Lizard House"] = 1; Ok(Cov("Lizard").met == lz + 1, "maison hantée non comptée"); town.Built.Remove("Lizard House");
        for (int i = 0; i < 4; i++) GameMB.S.Actors.villagers.Add(new VillagerState { race = "Human", needsfulfilled = i < 3 ? new() { "Any Housing" } : new() });
        Ok(gr.ReadContext().Fulfilled["Human"]["Any Housing"] == 0.75f, "lecture de needsfulfilled");
        town.Goods["[Food Raw] Meat"] = 11; Facts Gp(int b, params (string, int)[] g) { var x = new Facts(); x.Races["Beaver"] = b; x.Races["Lizard"] = 1; x.Races["Foxes"] = 1; foreach (var (n1, a1) in g) x.Goods[n1] = a1; return x; }
        foreach (var x in new[] { new Scorer(town).Newcomers(Gp(1, ("[Mat Raw] Stone", 25))), new Scorer(town).Newcomers(Gp(2, ("[Mat Processed] Planks", 4), ("[Food Raw] Vegetables", 5), ("[Mat Processed] Pipe", 1))) }) Console.WriteLine($"  GROUPE {x.Score:0.0} {x.Reasons(9)}");
        // Réputation, carte découverte, logements
        GameMB.Rep.Reputation.Value = 12; GameMB.Rep.ReputationPenalty.Value = 3;
        Vec V(int x, int y) => new Vec { x = x, y = y }; ResourceDepositModel Dm(string n0, string g) => new ResourceDepositModel { name = n0, production = new GoodRef { good = G(g), amount = 1 } };
        GameMB.Gl.Glades.Add(new Eremite.Services.GladeState { wasDiscovered = true, fields = new() { V(1, 1), V(1, 2), V(1, 3) } }); GameMB.Gl.Glades.Add(new Eremite.Services.GladeState { fields = new() { V(9, 1), V(9, 2) } });
        void Dp(int i, string n0, string g, Vec v) => GameMB.Dep.Deposits[i] = new Eremite.Services.ResourceDeposit { Model = Dm(n0, g), State = new Eremite.Services.DepositState { position = v } };
        Dp(1, "Node Roots - Small", "Roots", V(1, 1)); Dp(2, "Node Roots - Big", "Roots", V(1, 2)); Dp(3, "Node Meat - Big", "Meat", V(9, 1));
        for (int i = 0; i < 1600; i++) GameMB.Gr.Fields[i / 40, i % 40] = new Eremite.Services.Field { Type = i / 40 == 20 && i % 40 < 30 || i / 40 == 9 && i % 40 == 2 ? Eremite.Services.FieldType.Grass : Eremite.Services.FieldType.Dirt };
        Dp(4, "Node Clay - Big", "Clay", V(1, 3)); GameMB.Dep.Deposits[4].State.chargesLeft = 0;
        set.Buildings.First(x => x.name == "Cookhouse").housingPlaces = 0; var hut = new BuildingModel { name = "Big Shelter", housingPlaces = 6 }; GameMB.B.Buildings[99] = new Eremite.Services.Building { BuildingModel = hut };
        var cm = gr.ReadContext(); foreach (var x in gr.Notes.Where(x => x.StartsWith("Carte") || x.StartsWith("Rép") || x.StartsWith("Places"))) Console.WriteLine("  " + x);
        Ok(cm.Reputation == 12 && cm.ReputationGoal == 16 && cm.ImpatienceMax == 14 && cm.Late > 0.6f && cm.Danger == 0, "réputation " + cm.Reputation + "/" + cm.ReputationGoal);
        Ok(cm.MapKnown.SetEquals(new[] { "Deposit", "Grass" }) && cm.FertileSoil == 30, "terre fertile hors clairières fermées : " + cm.FertileSoil);
        Ok(cm.Nodes["[Food Raw] Roots"][0] == 1 && cm.Nodes["[Food Raw] Roots"][1] == 1 && !cm.Nodes.ContainsKey("[Mat Raw] Clay") && !cm.Nodes.ContainsKey("[Food Raw] Meat"), "une clairière fermée ne révèle rien");
        Ok(cm.Homes == 6, "places : " + cm.Homes);
        var keep = GameMB.Gl.Glades.ToList(); GameMB.Gl.Glades.Clear(); Ok(gr.ReadContext().MapKnown.Count == 0, "clairières illisibles : carte ignorée"); GameMB.Gl.Glades.AddRange(keep);
        Ctx City(Action<Ctx> a = null) { var x = new Ctx { Year = 4, Hostility = 1, GoodsKnown = true, BuildingsKnown = true }; x.Races["Beaver"] = 6; x.Races["Lizard"] = 6; x.Built["Crude Workstation"] = 1; x.Built["Trading Post"] = 1; x.Goods["[Food Raw] Meat"] = 80; a?.Invoke(x); return x; }
        float Bd(string b, Action<Ctx> a = null) => new Scorer(City(a)).Building(b).Score;
        Ok(Bd("Forager's Camp", x => { x.MapKnown.Add("Deposit"); x.Nodes["[Food Raw] Roots"] = new[] { 1, 2 }; }) > Bd("Forager's Camp") && Bd("Forager's Camp", x => x.MapKnown.Add("Deposit")) < Bd("Forager's Camp"), "camp : gisements > inconnu > aucun");
        Ok(Bd("SmallFarm", x => { x.MapKnown.Add("Grass"); x.FertileSoil = 40; }) > Bd("SmallFarm", x => x.MapKnown.Add("Grass")) + 8, "ferme : terre fertile");
        Ok(new[] { ("SmallFarm", "[Food Raw] Vegetables"), ("SmallFarm", "[Food Raw] Grain"), ("Homestead", "[Food Raw] Mushrooms"), ("Plantation", "[Mat Raw] Plant Fibre") }.All(q => new Scorer(City(x => { x.Built[q.Item1] = 1; x.MapKnown.UnionWith(new[] { "Deposit", "Grass" }); x.FertileSoil = 5; })).CanProduce(q.Item2)), "une ferme produit toutes ses cultures, sans gisement");
        Action<Ctx> soil = x => { x.MapKnown.Add("Grass"); x.FertileSoil = 5; }; float Fm(int n, int built = 0) => Bd("SmallFarm", x => { x.MapKnown.Add("Grass"); x.FertileSoil = n; if (built > 0) x.Built["Plantation"] = built; });
        int? Soil(string n0, string k, string mod = null) { GameMB.Bio.CurrentBiome = new BiomeModel { name = n0, soilGrade = new SoilText { key = k } }; GameMB.Sta.Conditions.modifiers.Clear(); if (mod != null) GameMB.Sta.Conditions.modifiers.Add(mod); return gr.ReadContext().SoilLevel; }
        Ok(gr.ReadContext().SoilLevel == null, "carte illisible : fertilité inconnue");
        Ok(Soil("Royal Woodlands", "Biome_SoilGrade_Medium") == 2 && Soil("The Marshlands", "Biome_SoilGrade_Small") == 1 && Soil("Nouvelle", "Biome_SoilGrade_Small") == 1, "fertilité lue dans le texte du jeu");
        Ok(Soil("Cave", "") == 1 && Soil("Poro Biome", "") == 0 && Soil("Nouvelle", "") == null, "fertilité par carte connue");
        Ok(Soil("Royal Woodlands", "Biome_SoilGrade_Medium", "ModifierEffect_NoGrass") == 0 && Soil("Royal Woodlands", "Biome_SoilGrade_Medium", "ModifierEffect_AdditionalGrass") == 3, "modificateurs de région"); GameMB.Bio.CurrentBiome = null; GameMB.Sta.Conditions.modifiers.Clear();
        float Fl(int lvl, int n) => Bd("SmallFarm", x => { x.SoilLevel = lvl; x.MapKnown.Add("Grass"); x.FertileSoil = n; });
        foreach (var l0 in new[] { 3, 2, 1, 0 }) Console.WriteLine("  FERTILITE " + l0 + " : " + string.Join(" · ", new[] { 0, 10, 20, 40 }.Select(n => n + " cases " + Fl(l0, n).ToString("0"))));
        Ok(Fl(3, 0) > Fl(2, 0) + 4 && Fl(2, 0) > Fl(1, 0) + 10 && Fl(1, 0) > Fl(0, 0) + 5, "rien découvert : la fertilité annoncée décide");
        Ok(Fl(3, 0) > Fl(1, 20) && Fl(2, 0) > Fl(1, 10), "fertile non découvert > peu fertile découvert"); Ok(new[] { 0, 1, 2, 3 }.All(l0 => Fl(l0, 40) > Fl(l0, 10) && Fl(l0, 10) > Fl(l0, 0)), "à fertilité égale, la découverte compte encore");
        string Why3(Action<Ctx> a) => new Scorer(City(a)).Building("SmallFarm").Reasons(3); Console.WriteLine("  RAISONS " + Why3(x => { x.SoilLevel = 2; x.MapKnown.Add("Grass"); x.FertileSoil = 12; }));
        Ok(Why3(x => { x.SoilLevel = 1; x.MapKnown.Add("Grass"); x.FertileSoil = 12; }).StartsWith("Terre fertile : carte peu fertile, 12 cases ·") && Why3(null).StartsWith("Terre fertile : carte non lue, cases non lues") && Why3(x => { x.SoilLevel = 3; x.MapKnown.Add("Grass"); }).Contains("carte très fertile, aucune case découverte"), "la fertilité est toujours visible sur une ferme");
        Ok(!new Scorer(City()).Building("Bakery").Reasons(3).Contains("fertile"), "pas de fertilité hors des fermes");
        Console.WriteLine("  FERME " + string.Join(" · ", new[] { 0, 5, 10, 20, 30, 40, 80 }.Select(n => n + " cases " + Fm(n).ToString("0"))));
        Ok(Fm(0) < Fm(5) && Fm(5) < Fm(15) && Fm(15) < Fm(30) && Fm(30) < Fm(40) && Fm(40) == Fm(80), "plus il y a de terre fertile, mieux la ferme est notée");
        Ok(Fm(5) < Bd("SmallFarm") && Bd("SmallFarm") < Fm(40), "terre non lue : note neutre"); Ok(Fm(30, 1) < Fm(30), "terre partagée avec une ferme déjà bâtie");
        Ok(Bd("Bakery", x => { soil(x); x.Built["SmallFarm"] = 1; }) >= Bd("Bakery", soil), "une ferme rend les recettes à base de cultures plus faciles");
        Action<Ctx> late = x => { x.Reputation = 16; x.ReputationGoal = 18; }, danger = x => { x.Impatience = 12; x.ImpatienceMax = 14; };
        Ok(Bd("Smelter", late) < Bd("Smelter") && Bd("SmallFarm", late) < Bd("SmallFarm"), "victoire proche : moins d'investissement");
        var sc = Db.Effects.Values.First(e => e.Conds.Contains("scale") && e.Base > 50); Ok(new Scorer(City(late)).Effect(sc.Name, null, null).Score < new Scorer(City()).Effect(sc.Name, null, null).Score, "victoire proche : pilier qui s'accumule");
        float Od(string t, Action<Ctx> a = null) => new Scorer(City(a)).Order(new Facts(), new Rating[0], null, false, t).Score;
        Ok(Od("I Clearing Glades") > Od("IV TO Forbidden Glade") + 15, "clairière simple > interdite"); Ok(Od("II Routes") > Od("II Routes", x => x.Year = 1), "routes : plus dur la première année");
        Ok(Od("II Happy Foxes") < Od("I Clearing Glades") - 20, "moral d'une espèce absente"); Ok(Od("II Engines") < Od("II Engines", x => x.Built["Rain Catcher"] = 1), "eau de pluie");
        Ok(Od("I Clearing Glades", late) > Od("I Clearing Glades") && Od("I Clearing Glades", danger) > Od("I Clearing Glades") && Od("IV TO Forbidden Glade", late) < Od("IV TO Forbidden Glade"), "faisable favorisé, risqué écarté en fin de partie");
        Ok(Od("I Solve Any Relic | Relic Resolved Logic") > Od("II Happy Foxes") + 8, "« résolu » n'est pas le moral");
        Ok(!new Scorer(City(x => { x.Built["Forager's Camp"] = 1; x.MapKnown.Add("Deposit"); x.Nodes["[Food Raw] Roots"] = new[] { 1, 0 }; })).CanProduce("[Food Raw] Vegetables") && new Scorer(City(x => { x.Built["Forager's Camp"] = 1; x.MapKnown.Add("Deposit"); x.Nodes["[Food Raw] Roots"] = new[] { 1, 0 }; })).CanProduce("[Food Raw] Roots"), "un camp ne produit que ce que la carte contient");
        Facts Two() { var x = new Facts(); x.Races["Beaver"] = 4; return x; }
        Ok(new Scorer(City(x => x.Homes = 20)).Newcomers(Two()).Score > new Scorer(City(x => x.Homes = 12)).Newcomers(Two()).Score, "logements libres");
        Console.WriteLine("  ORDRES " + string.Join(" · ", new[] { "I Clearing Glades", "II Routes", "II Dangerous Glades", "IV TO Forbidden Glade", "II Happy Beavers", "II Happy Foxes", "II Cysts", "II Engines", "II Paths", "II Beaver Population", "I TO Sold Amber", "III Farmfields" }.Select(x => x + " " + Od(x).ToString("0"))));
        // Avant la partie : lieu, caravane, bonus
        var wr = new WorldReader(gr);
        Eremite.WorldMap.WorldField Fd(string biome, string soil0, int id, string mod = null) { var v = V(id, 900); if (mod != null) Eremite.WorldMap.WorldMB.Ws.State.modifiers[v] = new Eremite.WorldMap.WorldModifierState { model = mod, field = v }; return new Eremite.WorldMap.WorldField { Biome = new BiomeModel { name = biome, soilGrade = new SoilText { key = soil0 } }, State = new Eremite.WorldMap.WorldFieldState { field = v } }; }
        var royal = Fd("Royal Woodlands", "Biome_SoilGrade_Medium", 1);
        var places = new[] { ("Bois royaux", royal), ("Bois royaux + terre fertile", Fd("Royal Woodlands", "Biome_SoilGrade_Medium", 2, "ModifierEffect_AdditionalGrass")), ("Bois royaux + bandits", Fd("Royal Woodlands", "Biome_SoilGrade_Medium", 3, "X ModifierEffect_TradeBlock")), ("Marais", Fd("The Marshlands", "Biome_SoilGrade_Small", 4)), ("Bois maudits", Fd("Cursed Royal Woodlands", "Biome_SoilGrade_Medium", 5)) }.Select(x => (x.Item1, wr.Field(x.Item2))).ToList();
        foreach (var (n9, r9) in places) Console.WriteLine($"  LIEU {n9} {r9.Grade} {r9.Score:0} {r9.Reasons(4)}");
        Ok(places[1].Item2.Score > places[0].Item2.Score && places[0].Item2.Score > places[3].Item2.Score && places[0].Item2.Score > places[2].Item2.Score && places[0].Item2.Score > places[4].Item2.Score, "ordre des lieux");
        Eremite.WorldMap.EmbarkCaravanState Cv(int shown, string[] races9, params (string, int)[] v9) { var x = new Eremite.WorldMap.EmbarkCaravanState { revealedRaces = shown }; x.races.AddRange(races9); foreach (var (a9, b9) in v9) x.villagers.AddRange(Enumerable.Repeat(a9, b9)); return x; }
        var c1 = Cv(2, new[] { "Lizard", "Foxes", "Human" }, ("Lizard", 6), ("Foxes", 2)); c1.embarkGoods.Add(new Eremite.WorldMap.GoodW { name = "[Mat Processed] Planks", amount = 10 }); c1.bonusEmbarkGoods.Add(new Eremite.WorldMap.GoodW { name = "[Food Raw] Mushrooms", amount = 20 });
        var c2 = Cv(1, new[] { "Harpy", "Beaver", "Human" }, ("Harpy", 7)); c2.embarkGoods.Add(new Eremite.WorldMap.GoodW { name = "[Mat Processed] Planks", amount = 10 });
        var k1 = wr.Caravan(c1, royal); var k2 = wr.Caravan(c2, royal); Console.WriteLine($"  CARAVANE {k1.Title} {k1.Score:0} {k1.Reasons(5)}"); Console.WriteLine($"  CARAVANE {k2.Title} {k2.Score:0} {k2.Reasons(5)}");
        Ok(k1.Score > k2.Score, "caravane mieux garnie devant");
        var c3 = Cv(2, new[] { "Lizard", "Foxes", "Bat" }, ("Lizard", 6), ("Foxes", 2), ("Bat", 5)); c3.embarkGoods.AddRange(c1.embarkGoods); c3.bonusEmbarkGoods.AddRange(c1.bonusEmbarkGoods);
        var k3 = wr.Caravan(c3, royal); Ok(k3.Score == k1.Score && k3.Title == k1.Title && !wr.Context(royal, c3).Races.ContainsKey("Bat"), "l'espèce cachée ne change ni la note ni le texte");
        // Cas vu en jeu : l'espèce visible n'est pas la première de la liste interne.
        var c4 = Cv(1, new[] { "Human", "Beaver", "Harpy" }, ("Harpy", 7), ("Beaver", 2)); c4.embarkGoods.Add(new Eremite.WorldMap.GoodW { name = "[Mat Processed] Parts", amount = 20 });
        KeyValuePair<string, int>[] Sh(params (string, int)[] v9) => v9.Select(x => new KeyValuePair<string, int>(x.Item1, x.Item2)).ToArray();
        var k4 = wr.Caravan(c4, royal, Sh(("Harpy", 7))); Console.WriteLine($"  CARAVANE {k4.Title} {k4.Score:0} {k4.Reasons(5)}");
        Ok(k4.Title == "7 Harpies + 2 espèces inconnues" && k4.Reasons(5).Contains("7 habitants visibles") && !k4.Reasons(9).Contains("Parts"), "portraits de l'écran");
        Ok(wr.Caravan(c4, royal, Sh((null, 7))).Title == k4.Title, "portrait sans espèce : retrouvé par son nombre"); Ok(wr.Caravan(Cv(1, new[] { "Human" }, ("Bat", 3)), royal) == null, "illisible : pas de lettre");
        var hb = wr.Bonus(new Eremite.WorldMap.ConditionPickState { name = "Herbalist's Camp", cost = 4 }, cb0()); Ok(hb == null || !hb.Reasons(5).Contains("+ +"), "pas de signe en double");
        Ctx cb0() => wr.Context(royal, c1);
        var cb = wr.Context(royal, c1); Ok(cb.SoilLevel == 2 && cb.Races["Lizard"] == 6, "contexte d'embarquement");
        Rating Bo(string g, int n9, int cost9, Ctx x = null) => wr.Bonus(new Eremite.WorldMap.GoodPickState { name = g, amount = n9, cost = cost9 }, x ?? cb);
        foreach (var (g, n9, p9) in new[] { ("[Needs] Boots", 30, 1), ("[Food Raw] Eggs", 20, 1), ("[Food Raw] Roots", 20, 1), ("[Food Raw] Vegetables", 30, 2), ("[Mat Raw] Stone", 30, 2), ("[Mat Processed] Planks", 30, 2), ("[Mat Raw] Wood", 40, 1), ("[Mat Processed] Parts", 3, 3) }) { var q = Bo(g, n9, p9); Console.WriteLine($"  BONUS {q.Grade} {q.Score:0} {q.Title} {q.Reasons(3)}"); }
        Ok(Bo("[Needs] Boots", 30, 1).Score > Bo("[Needs] Boots", 30, 3).Score, "le prix compte"); Ok(Bo("[Needs] Boots", 30, 1).Score > Bo("[Needs] Boots", 30, 1, wr.Context(royal, Cv(1, new[] { "Beaver" }, ("Beaver", 6)))).Score, "les besoins de la caravane comptent");
        Ok(wr.Bonus(new Eremite.WorldMap.GoodPickState { name = "inconnu" }, cb) == null && WorldReader.IsOption(new Eremite.WorldMap.ConditionPickState()) && !WorldReader.IsOption("x"), "bonus inconnu : pas de lettre");
        set.effects = set.effects.Append(new NewVillagersEffectModel { name = "Embark Villagers 3", amount = 3 }).ToArray(); var gr2 = new GameReader(); var vb = new WorldReader(gr2).Bonus(new Eremite.WorldMap.ConditionPickState { name = "Embark Villagers 3", cost = 2 }, cb); Console.WriteLine($"  BONUS {vb.Grade} {vb.Score:0} {vb.Title}"); Ok(vb.Title.StartsWith("3 habitants"), "habitants en bonus");
        // Bonus selon les ressources de la région
        Ok(Db.Biomes.Count == 10 && Db.Biomes.Values.All(b => b.Main.Count >= 9 && b.Main.Concat(b.Extra).All(g => Db.Goods.Contains(g))), "ressources des 10 régions");
        Ctx At(string bio, string so = "Biome_SoilGrade_Medium") => wr.Context(Fd(bio, so, 77), c1);
        foreach (var bio in new[] { "Moorlands", "Royal Woodlands", "Cave" }) Console.WriteLine($"  REGION {bio} : " + string.Join(" · ", new[] { ("[Food Raw] Meat", 30, 1), ("[Food Raw] Eggs", 20, 1), ("[Food Raw] Roots", 20, 1), ("[Food Raw] Vegetables", 30, 2), ("[Mat Raw] Stone", 30, 2), ("[Mat Raw] Clay", 30, 2), ("[Needs] Boots", 30, 1), ("[Mat Processed] Planks", 30, 2) }.Select(q => { var b = Bo(q.Item1, q.Item2, q.Item3, At(bio, bio == "Cave" ? "Biome_SoilGrade_Small" : "Biome_SoilGrade_Medium")); return q.Item1.Split(' ').Last() + " " + b.Grade + b.Score.ToString("0"); })));
        Ok(Bo("[Food Raw] Meat", 30, 1, At("Royal Woodlands")).Score > Bo("[Food Raw] Meat", 30, 1, At("Moorlands")).Score + 15 && Bo("[Food Raw] Eggs", 20, 1, At("Moorlands")).Score > Bo("[Food Raw] Meat", 30, 1, At("Moorlands")).Score, "viande : peu d'intérêt là où la région n'en fournit pas");
        Ok(Bo("[Food Raw] Meat", 30, 1, At("Moorlands")).Reasons(3).StartsWith("Rare dans cette région") && Bo("[Food Raw] Meat", 30, 1, At("Bay")).Reasons(3).StartsWith("Introuvable"), "raison affichée en premier");
        Ok(Bo("[Mat Processed] Planks", 30, 2, At("Moorlands")).Score == Bo("[Mat Processed] Planks", 30, 2, At("Bay")).Score, "matériaux de construction inchangés"); Ok(Bo("[Food Raw] Meat", 30, 1, At("Région inconnue")).Pinned == null, "région inconnue : aucun effet");
        Ok(wr.Bonus(new Eremite.WorldMap.ConditionPickState { name = "Trapper's Camp", cost = 3 }, At("Royal Woodlands")).Score > wr.Bonus(new Eremite.WorldMap.ConditionPickState { name = "Trapper's Camp", cost = 3 }, At("Cursed Royal Woodlands")).Score, "camp selon les gisements de la région");
        // Caravanes de la capture : seules les différences comptent, jugées selon la région
        Eremite.WorldMap.GoodW Gw(string n9, int a9) => new Eremite.WorldMap.GoodW { name = n9, amount = a9 };
        var v1 = Cv(2, new[] { "Lizard", "Beaver", "Human" }, ("Lizard", 6), ("Beaver", 2)); var v2 = Cv(1, new[] { "Harpy", "Human", "Bat" }, ("Harpy", 7));
        foreach (var vz in new[] { v1, v2 }) { vz.embarkGoods.Add(Gw("[Mat Processed] Planks", 10)); vz.bonusEmbarkGoods.Add(Gw("[Crafting] Dye", 20)); vz.bonusEmbarkEffects.Add("Embark Villagers 3"); }
        v1.bonusEmbarkGoods.Add(Gw("[Food Raw] Mushrooms", 20)); v1.bonusEmbarkGoods.Add(Gw("[Mat Processed] Pipe", 5)); v2.bonusEmbarkGoods.Add(Gw("[Food Raw] Meat", 20));
        var duo = new object[] { v1, v2 }; var wq = new WorldReader(new GameReader());
        foreach (var bio in new[] { "Moorlands", "Royal Woodlands", "Cave" }) foreach (var (vz, sh) in new[] { (v1, Sh(("Lizard", 6), ("Beaver", 2))), (v2, Sh(("Harpy", 7))) }) { var q = wq.Caravan(vz, Fd(bio, "Biome_SoilGrade_Medium", 78), sh, duo); Console.WriteLine($"  DUO {bio} : {q.Title} {q.Score:0} {q.Reasons(6)}"); }
        var d1 = wq.Caravan(v1, Fd("Moorlands", "Biome_SoilGrade_Medium", 78), null, duo); var d2 = wq.Caravan(v2, Fd("Moorlands", "Biome_SoilGrade_Medium", 78), null, duo);
        Ok(!(d1.Reasons(9) + d2.Reasons(9)).Contains("Dye") && !(d1.Reasons(9) + d2.Reasons(9)).Contains("Planks") && !d1.Reasons(9).Contains("habitants de plus"), "ce qui est commun disparaît");
        Ok(d1.Pinned.Contains("Mushrooms (absent ici)") && d1.Pinned.Contains("Pipe") && d2.Pinned.Contains("20 fr Meat (rare ici)"), "différences et terrain affichés en premier");
        v2.bonusEmbarkGoods.Add(Gw("[Mat Processed] Pipe", 2)); Ok(wq.Caravan(v1, Fd("Moorlands", "Biome_SoilGrade_Medium", 78), null, duo).Pinned.Contains("3 fr Pipe"), "seul l'écart de quantité compte");
        Ok(d2.Reasons(9).Contains("Harpies : doués ici pour") && d1.Reasons(9).Contains("Lézards : "), "accord espèces et région");
        // Carte : lieux voisins et runes. Une bande de 12 x 5 cases, chacune touchant ses voisines.
        var WS = Eremite.WorldMap.WorldMB.Ws.State; var WM = Eremite.WorldMap.WorldMB.Wm.FieldsMap; WS.modifiers.Clear();
        for (int x = 0; x < 12; x++) for (int y = 0; y < 5; y++) { var f9 = new Eremite.WorldMap.WorldField { Biome = royal.Biome, State = new Eremite.WorldMap.WorldFieldState { field = V(x, y), firstRevealYear = x < 5 ? 3 : -1 } }; WM[V(x, y)] = f9; WS.fields[V(x, y)] = f9.State; }
        foreach (var f9 in WM.Values) foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1), (1, -1), (-1, 1) }) if (WM.TryGetValue(V(f9.State.field.x + dx, f9.State.field.y + dy), out var n8)) f9.AdjacentFields.Add(n8);
        set.modifiers = new[] { new ModifierModel { name = "Ruined Armory", effect = new SignedEffectModel { name = "Armory", isPositive = true } }, new ModifierModel { name = "Haunted", effect = new SignedEffectModel { name = "Haunted E", isPositive = false } } };
        void Md(int x, int y, string m9) => WS.modifiers[V(x, y)] = new Eremite.WorldMap.WorldModifierState { model = m9, field = V(x, y) };
        var wm = new WorldReader(new GameReader()); float Fs(int x, int y) => wm.Field(WM[V(x, y)]).Score; float plain = Fs(0, 0);
        Md(2, 2, "Ruined Armory"); Ok(Fs(1, 2) > plain && Fs(3, 2) > plain && Fs(2, 2) > plain && Fs(0, 2) == plain, "un lieu spécial agit sur sa case et ses voisines, pas plus loin");
        Md(3, 1, "Haunted"); Ok(Fs(4, 1) < plain && Fs(3, 2) == plain, "lieu défavorable, et effets de deux lieux cumulés"); Ok(wm.Field(WM[V(1, 2)]).Reasons(5).Contains("lieu favorable"), "raison affichée");
        Md(5, 3, "Haunted"); Ok(Fs(4, 3) == plain, "un lieu encore dans le brouillard n'est pas révélé"); WS.modifiers.Clear();
        WS.seals[V(11, 2)] = new Eremite.WorldMap.WorldSealState(); WS.seals[V(0, 2)] = new Eremite.WorldMap.WorldSealState { completed = true };
        var opts = new object[] { WM[V(4, 2)], WM[V(3, 2)], WM[V(1, 2)] }; var st9 = wm.SealSteps(opts); Console.WriteLine("  RUNE " + wm.SealNote + " ; " + string.Join(", ", opts.Select(o9 => wm.Field(o9, st9).Score.ToString("0") + " " + wm.Field(o9, st9).Reasons(3))));
        Ok(st9[opts[0]] == 7 && st9[opts[1]] == 8 && st9[opts[2]] == 10, "distance en cases ; une rune déjà refermée est ignorée"); Ok(wm.Field(opts[0], st9).Score > wm.Field(opts[1], st9).Score && wm.Field(opts[1], st9).Score > wm.Field(opts[2], st9).Score, "plus près de la rune = mieux");
        // Fenêtre posée devant le choix (encyclopédie…)
        bool wf = false; Ok(!Layout.Covered(0, 8, ref wf) && !wf, "jamais vue devant : on n'efface rien"); Ok(!Layout.Covered(8, 0, ref wf) && wf, "choix au premier plan");
        Ok(!Layout.Covered(6, 2, ref wf), "une infobulle sur une carte ne cache pas les lettres"); Ok(!Layout.Covered(0, 0, ref wf), "mesure absente : comme avant");
        Ok(Layout.Covered(0, 8, ref wf) && Layout.Covered(1, 7, ref wf), "encyclopédie ouverte : lettres cachées"); Ok(!Layout.Covered(8, 0, ref wf), "encyclopédie fermée : lettres de retour");
        // Départage
        var cmp = new[] { 54f, 48, 44, 41 }.Select(x => new Rating(x)).ToList(); Rating.Compare(cmp);
        Ok(string.Concat(cmp.Select(x => x.Grade)) == "BCCD" && string.Concat(cmp.Select(x => x.Rank)) == "1234", "départage : " + string.Concat(cmp.Select(x => x.Grade + x.Rank)));
        var same = new[] { new Rating(50), new Rating(50) }; Rating.Compare(same); Ok(same.All(x => x.Score == 50 && x.Rank == 1), "ex æquo");
        var own = new[] { new Rating(92) { Personal = true }, new Rating(40), new Rating(50) }; Rating.Compare(own); Ok(own[0].Score == 92, "note perso intacte");
        // Mise à jour
        var data = new byte[] { 77, 90, 1, 2 }; var sha = Updater.Sha(data); string v, h;
        Ok(Updater.IsNewer("0.10.0 " + sha + "\n", "0.9.0", out v, out h) && v == "0.10.0" && h == sha, "0.10.0 > 0.9.0");
        Ok(!Updater.IsNewer("0.2.0 " + sha, "0.2.0", out v, out h) && !Updater.IsNewer("0.1.0 " + sha, "0.2.0", out v, out h) && !Updater.IsNewer("<html>404", "0.2.0", out v, out h), "pas de mise à jour");
        var dir = System.IO.Directory.CreateTempSubdirectory().FullName; var dll = System.IO.Path.Combine(dir, "StormAdvisor.dll"); System.IO.File.WriteAllText(dll, "ancien");
        bool refused = false; try { Updater.Install(dll, data, new string('0', 64)); } catch { refused = true; }
        Ok(refused && System.IO.File.ReadAllText(dll) == "ancien", "fichier altéré refusé, ancien conservé");
        Updater.Install(dll, data, sha); Ok(System.IO.File.ReadAllBytes(dll).SequenceEqual(data), "nouvelle DLL en place");
        Updater.Clean(dll); Ok(System.IO.Directory.GetFiles(dir).Length == 1, "ménage"); System.IO.Directory.Delete(dir, true);
        Console.WriteLine($"{n - fail}/{n} tests réussis"); Environment.Exit(fail > 0 ? 1 : 0);
    }
}
