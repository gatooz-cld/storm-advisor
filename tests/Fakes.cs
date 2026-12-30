// Imitation des classes du jeu. Les noms marqués (vérifié) viennent du code source de mods publics, les autres sont supposés.
using System.Collections.Generic;
namespace Eremite
{
    public class LocaText { public string t; public string GetText() => t; }
    public class SO0 { public string name; public string Name => name; public LocaText displayName; }
    public class GameMB { protected static bool IsGameActive => true; protected static Services.StateService StateService = new(); protected static Services.CornerstonesService CornerstonesService = new();
        protected static Services.BuildingsService BuildingsService = new(); protected static Services.CalendarService CalendarService = new(); protected static Services.VillagersService VillagersService = new();
        protected static Services.StorageService StorageService = new(); protected static Services.HostilityService HostilityService = new(); protected static Services.ReputationService ReputationService { get; } = new(); protected static Services.GladesService GladesService { get; } = new(); protected static Services.DepositsService DepositsService { get; } = new(); protected static Services.MapService MapService { get; } = new(); protected static Services.BiomeService BiomeService { get; } = new();
        public static Services.ReputationService Rep => ReputationService; public static Services.GladesService Gl => GladesService; public static Services.DepositsService Dep => DepositsService; public static Services.MapService Gr => MapService; public static Services.BiomeService Bio => BiomeService; public static Services.StateService Sta => StateService;
        public static Services.StateService S => StateService; public static Services.CornerstonesService C => CornerstonesService; public static Services.BuildingsService B => BuildingsService;
        public static Services.VillagersService V => VillagersService; public static Services.StorageService St => StorageService; public static Services.CalendarService Cal => CalendarService; public static Services.HostilityService H => HostilityService; }
    public class MB { protected static Model.Settings Settings = new(); public static Model.Settings Set => Settings; }
}
namespace Eremite.Model
{
    public class Settings { public EffectModel[] effects; public BuildingModel[] Buildings; public GoodModel[] Goods; public Orders.OrderModel[] orders; public RaceModel[] Races; public ModifierModel[] modifiers; }
    public class ModifierModel : SO0 { public EffectModel effect; } public class SignedEffectModel : EffectModel { public bool isPositive; } public class NewVillagersEffectModel : EffectModel { public int amount; }
    public class GoodModel : SO0 { } public class RaceModel : SO0 { } public class BuildingModel : SO0 { public int housingPlaces; } public class SoilText { public string key; } public class BiomeModel : SO0 { public SoilText soilGrade; } public class ConditionsState { public List<string> modifiers = new(); } public class ResourceDepositModel : SO0 { public GoodRef production; } public struct Vec { public int x { get; set; } public int y { get; set; } }
    public class EffectModel : SO0 { public string rarity = "Epic"; }
    public class BuildingEffectModel : EffectModel { public BuildingModel building; }
    public class GoodsEffectModel : EffectModel { public GoodRef good; }
    public class GoodRef { public GoodModel good; public int amount; }
    public struct Good { public string name; public int amount; }
    public class ReactiveProperty { public int Value { get; set; } }
}
namespace Eremite.Model.Orders
{
    public class OrderLogic : SO0 { } public class GoodLogic : OrderLogic { public GoodRef good; } public class RaceLogic : OrderLogic { public RaceModel race; public int amount; }
    public class LogicsSet { public OrderLogic[] logics; } public class RewardEntry { public EffectModel effect; public int chance; }
    public class OrderModel : SO0 { public LogicsSet[] logicsSets; public RewardEntry[] rewards1; public bool canBeFailed; public float timeToFail; }
}
namespace Eremite.Model.State
{
    public class RewardPickState { public List<string> options; }
    public class OrderPickState { public string model; public int setIndex; public List<string> rewards; }
    public class NewcomersGroup { public Dictionary<string, int> races; public List<Good> goods; }
    public class NewcomersState { public List<NewcomersGroup> newcomers = new(); }
    public class VillagerState { public string race; public bool isAlive = true; public List<string> needsfulfilled = new(); }
    public class ActorsState { public List<VillagerState> villagers = new(); }
    public class ContentState { public List<string> buildings = new(); }
}
namespace Eremite.Services
{
    public class StateService { public Model.ConditionsState Conditions = new(); public Model.State.ContentState Content = new(); public Model.State.NewcomersState Newcomers = new(); public Model.State.ActorsState Actors = new(); }
    public class CornerstonesService { public List<Model.State.RewardPickState> Picks = new(); }
    public class Building { public Model.BuildingModel BuildingModel { get; set; } }
    public class BuildingsService { public Dictionary<int, Building> Buildings { get; } = new(); }
    public class ReputationService { public Model.ReactiveProperty Reputation { get; } = new(); public Model.ReactiveProperty ReputationPenalty { get; } = new(); public int GetReputationToWin() => 16; public float GetPenaltyLeftToLoose() => 11; public float GetReputationPenaltyToLoose() => 14; }
    public class GladeState { public bool wasDiscovered; public List<Model.Vec> fields = new(); } public class GladesService { public List<GladeState> Glades = new(); }
    public class DepositState { public Model.Vec position; public int chargesLeft = 10; } public class ResourceDeposit { public Model.ResourceDepositModel Model { get; set; } public DepositState State { get; set; } }
    public class DepositsService { public Dictionary<int, ResourceDeposit> Deposits = new(); } public enum FieldType { None, Dirt, Grass } public class Field { public FieldType Type { get; set; } } public class BiomeService { public Model.BiomeModel CurrentBiome { get; set; } } public class MapService { public Field[,] Fields = new Field[40, 40]; }
    public class CalendarService { public int Year { get; set; } = 2; }
    public class HostilityService { public Model.ReactiveProperty Level = new(); }
    public class VillagersService { public Dictionary<string, List<object>> Races { get; } = new(); }
    public class StorageService { public Dictionary<string, int> g = new(); public int GetAmount(string n) => g.TryGetValue(n, out var v) ? v : 0; }
}
namespace Eremite.WorldMap
{
    public class WorldFieldState { public Eremite.Model.Vec field; public bool taken; public int firstRevealYear; } public class WorldSealState { public bool completed; } public class WorldMapService { public System.Collections.Generic.Dictionary<Eremite.Model.Vec, WorldField> FieldsMap { get; } = new(); }
    public class WorldField { public Eremite.Model.BiomeModel Biome { get; set; } public WorldFieldState State { get; set; } public System.Collections.Generic.List<WorldField> AdjacentFields { get; } = new(); }
    public class WorldModifierState { public string model; public Eremite.Model.Vec field; }
    public class WorldState { public System.Collections.Generic.Dictionary<Eremite.Model.Vec, WorldModifierState> modifiers = new(); public System.Collections.Generic.Dictionary<Eremite.Model.Vec, WorldSealState> seals = new(); public System.Collections.Generic.Dictionary<Eremite.Model.Vec, WorldFieldState> fields = new(); }
    public class WorldStateService { public WorldState State { get; } = new(); }
    public class WorldMB { public static WorldStateService Ws { get; } = new(); protected static WorldStateService WorldStateService => Ws; public static WorldMapService Wm { get; } = new(); protected static WorldMapService WorldMapService => Wm; }
    public class GoodW { public string name; public int amount; }
    public class EmbarkCaravanState { public int revealedRaces; public System.Collections.Generic.List<string> races = new(), villagers = new(), embarkEffects = new(), bonusEmbarkEffects = new(); public System.Collections.Generic.List<GoodW> embarkGoods = new(), bonusEmbarkGoods = new(); }
    public class GoodPickState { public string name; public int amount; public int cost; } public class ConditionPickState { public string name; public int cost; }
}
