using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Simulation;

namespace SpaceAutomationSandbox.Save;

/// <summary>A loaded game: the sector plus which craft the player flies.</summary>
public sealed record LoadedGame(SectorState Sector, CraftId PlayerCraftId, SaveHeader? Header = null);

/// <summary>
/// The small summary at the top of a save (#60): what the save list shows without reading the sector.
/// Optional: saves from before slots have none.
/// </summary>
/// <remarks>
/// Later optional fields: <c>GameName</c> (#62); <c>GoalsOn</c> and <c>GoalsDone</c>, the new-player goal
/// list and the ids of goals met (#65). Saves without them load with the goal list off. <c>GameVersion</c> (#136): the
/// version of the game that wrote it, e.g. "1.0.0-rc1"; empty in older saves. <c>GameKey</c> (#206): which game it is, for its own ship
/// designs; empty in older saves, which get one from their seed and name.
/// </remarks>
public sealed record SaveHeader(string Name, string SavedAtUtc, double PlayTimeS, long Tick, ulong Seed, string GameName = "",
    bool GoalsOn = false, string[]? GoalsDone = null, string Race = "", string GameVersion = "", string GameKey = "");

/// <summary>
/// Converts a whole <see cref="SectorState"/> to and from versioned JSON (format in docs/08_SAVE_FORMAT.md).
/// Saves store the full state, not "seed + changes", so retuning the generator never changes an
/// existing save. References are stable IDs. Ship designs are embedded, so a save still loads if
/// the blueprint file changes; part stats are re-read from the current part catalog.
/// Pure C#, deterministic: the same state always gives byte-identical JSON.
/// </summary>
public static class SaveGameSerializer
{
    /// <summary>
    /// Version written. v2 added the landed state; v3 added rail orbits, inventories, build queues
    /// and the order counter; v4 added the anchored flag; v5 added part rotation, craft targets,
    /// docking, and order landing sites; v6 added body deposits, the drill remainder and mining jobs;
    /// v7 added survey flags, refinery batches and freight jobs; v8 added debug tuning and job retry
    /// times; v9 limited storage to storage parts; v10 added power and slag ejection; v11 replaced order
    /// landing sites with construction kits and added station requests and serve-requests freight.
    /// v12 added the star system (new games), the cruise drive and solar power by distance; v13 added
    /// part health (impact damage) and local gravity; v14 added crew and life support; v15 added abstract
    /// transit legs for craft far from the player; v16 added repairs (intact design, repair progress,
    /// servicing) and survey jobs; v17 added refit/dismantle/pack orders and the craft id counter
    /// (removed craft's ids are never reused, and jobs may still name them); v18 added warp gates and
    /// further star systems (their bodies are ordinary bodies; gates record their link and queue); v19
    /// added research (points, techs done; older saves have everything unlocked) and star types; v20 added
    /// swarms (#30) and the swarm a build order is for; v21 added combat (#84: whose craft, wrecks, weapons, shots, raids); v22 added salvage jobs (#86); v23 added missiles (#87) and shields (#90); v24 added guard, escort and patrol jobs (#88) and civilization patrols (#89);
    /// v25 added trade stations, trade routes and diplomacy (#89); v26 added native life (#91, #92); v27 added
    /// native animals (#93); v28 added antimatter and quantum drives (#81, #82); v29 added milestones (#38)
    /// and closable gates (#95); v30 added
    /// flying to a target (#108); v31 added what events are about (#100); v32 added large-ship building (#111).
    /// Older files are upgraded step by step by
    /// <see cref="SaveMigrations"/> before reading, so the loader below only reads the current format.
    /// </summary>
    public const int SchemaVersion = 45;
    public const int OldestReadableSchemaVersion = 1;
    public const string GameId = "SpaceAutomationSandbox";

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string ToJson(SectorState sector, CraftId playerCraftId, SaveHeader? header = null)
    {
        var file = new SaveFile
        {
            SchemaVersion = SchemaVersion,
            Game = GameId,
            Header = header,
            PlayerCraftId = playerCraftId.Value,
            Sector = new SectorDto
            {
                Seed = sector.Seed,
                Tick = sector.Tick,
                NextOrderId = sector.NextOrderId,
                NextCraftId = sector.NextCraftId,
                NextBodyId = sector.NextBodyId,
                DiscoveredKg = sector.DiscoveredKg,
                YearS = sector.SavedYearS, // #155
                ResearchPoints = sector.ResearchPoints,
                UnlockedTech = sector.UnlockedTech.Count > 0 ? sector.UnlockedTech.ToList() : null,
                ResearchAllUnlocked = sector.ResearchAllUnlocked,
                NextKitTick = sector.NextKitTick, NextAidTick = sector.NextAidTick, // #202
                Scenario = sector.Scenario == Scenario.None ? null : ScenarioInfo.Of(sector.Scenario).Key, // #188
                ScenarioOutcome = sector.ScenarioOutcome == ScenarioOutcome.None ? null : sector.ScenarioOutcome.ToString().ToLowerInvariant(),
                NanoBlocks = sector.NanoBlocks.Count > 0 ? sector.NanoBlocks.Select(n => new NanoBlockDto { Part = n.PartId, Name = n.Name }).ToList() : null, // #161
                Factions = sector.Factions.Count > 0
                    ? sector.Factions.Select(f => new FactionDto
                    {
                        Id = f.Id, Name = f.Name, Culture = f.Culture.Id, HomeStarId = f.HomeStarId.Value, Baseline = f.Baseline,
                        Attitude = f.Attitude, Grievance = f.Grievance, NextEventTick = f.NextEventTick, Warned = sector.FactionWarned(f.Id),
                        RaidGateId = f.RaidGateId.Value, RaidEndTick = f.RaidGateId.IsNone ? 0 : f.RaidEndTick,
                        NextPatrolTick = f.NextPatrolTick, PatrolShipsBuilt = f.PatrolShipsBuilt,
                        Invading = f.Invading, Goodwill = f.Goodwill, TruceUntilTick = f.TruceUntilTick, NextStationTick = f.NextStationTick, MiningAccessUntilTick = f.MiningAccessUntilTick, PlaysByRace = f.PlaysByRace, Race = f.RaceId, RaceView = f.RaceView,
                    }).ToList()
                    : null,
                CivilizationRaces = sector.Factions.Any(f => f.Race is { IsCustom: true })
                    ? sector.Factions.Where(f => f.Race is { IsCustom: true }).Select(f => f.Race!).DistinctBy(r => r.Id).OrderBy(r => r.Id, StringComparer.Ordinal).Select(r => JsonSerializer.SerializeToNode(r, RaceFiles.Options)).ToList()
                    : null,
                Laws = sector.ActiveLaws.Count > 0 ? sector.ActiveLaws.ToList() : null,
                Events = sector.Events.Count > 0 ? sector.Events.Select(e => new EventDto { Tick = e.Tick, Text = e.Text, Kind = (int)e.Kind, CraftId = e.Target.Craft.Value, BodyId = e.Target.Body.Value }).ToList() : null,
                Milestones = sector.MilestonesReached.Count > 0 ? new SortedDictionary<string, long>(sector.MilestonesReached.ToDictionary(m => m.Key, m => m.Value), StringComparer.Ordinal) : null,
                MilestonesStarted = sector.MilestonesStarted,
                Cards = sector.CardsFound.Count > 0 ? new SortedDictionary<string, long>(sector.CardsFound.ToDictionary(m => m.Key, m => m.Value), StringComparer.Ordinal) : null,
                CardsStarted = sector.CardsStarted,
                Stats = StatsToDto(sector.Stats),
                Wormholes = sector.Wormholes.Count > 0 ? sector.Wormholes.Select(w => new WormholeDto { Id = w.Id, MouthA = w.MouthA.Value, MouthB = w.MouthB.Value, OpenTick = w.OpenTick, CloseTick = w.CloseTick, Warned = w.Warned, Anchored = w.Anchored }).ToList() : null,
                WormholeNextTick = sector.WormholeNextTick,
                MachineUnrest = sector.MachineUnrest,
                Colonies = sector.Colonies.Count > 0 ? sector.Colonies.Select(c => new ColonyDto // #190
                {
                    Id = c.Id, BodyId = c.BodyId.Value, StationId = c.StationId.Value, FactionId = c.FactionId, Population = c.Population, Machine = c.Machine, SelfSustaining = c.SelfSustaining, Evacuating = c.Evacuating, MegaId = c.MegaId,
                    OwedKg = c.OwedKg.Count > 0 ? new SortedDictionary<string, double>(c.OwedKg, StringComparer.Ordinal) : null,
                }).ToList() : null,
                ColoniesStarted = sector.ColoniesStarted,
                NextWormholeId = sector.NextWormholeId > 1 ? sector.NextWormholeId : 0,
                ChatterTicks = sector.LastChatterTicks.Count > 0 ? new SortedDictionary<int, long>(sector.LastChatterTicks.ToDictionary(c => c.Key, c => c.Value)) : null,
                ChatterWarned = sector.ChatterWarned.Count > 0 ? sector.ChatterWarned.OrderBy(i => i).ToList() : null,
                People = sector.People.Count > 0 ? sector.People.Select(p => new PersonDto { Id = p.Id, Name = p.Name, Trait = p.TraitId, Role = p.Role.ToString().ToLowerInvariant(), Craft = p.Craft.Value, LastSpokeTick = p.LastSpokeTick }).ToList() : null,
                Signals = sector.Signals.Count > 0 ? sector.Signals.Select(s => new SignalDto { Name = s.Name, Star = s.Star.Value, Sender = s.Sender.Value, Source = s.Source.ToString().ToLowerInvariant() }).ToList() : null,
                SignalRules = sector.SignalRules.Count > 0 ? sector.SignalRules.Select(r => new SignalRuleDto { Id = r.Id, StationId = r.StationId, Name = r.Name, Test = JsonSerializer.SerializeToNode(r.Test, JobProgram.JsonOptions) }).ToList() : null,
                LargeDesigns = sector.LargeDesigns,
                Race = sector.Race.Id == RaceCatalog.HumanId || sector.Race.IsCustom ? null : sector.Race.Id,
                CustomRace = sector.Race.IsCustom ? JsonSerializer.SerializeToNode(sector.Race, RaceFiles.Options) : null,
                Options = sector.Options.Amounts.Count > 0 ? new SortedDictionary<string, WorldAmount>(sector.Options.Amounts.ToDictionary(o => o.Key, o => o.Value), StringComparer.Ordinal) : null,
                Hazards = sector.Hazards.Count > 0 || sector.HazardNext.Count > 0 || sector.NextHazardId > 1
                    ? new HazardsDto
                    {
                        NextId = sector.NextHazardId,
                        Next = sector.HazardNext.Select(n => new HazardNextDto { StarId = n.Key.Star, Kind = n.Key.Kind, Tick = n.Value }).ToList(),
                        Now = sector.Hazards.Select(h => new HazardDto
                        {
                            Id = h.Id, Kind = h.Kind, StarId = h.Star.Value, BodyId = h.Body.Value, StartTick = h.StartTick, EndTick = h.EndTick, Roll = h.Roll, Begun = h.Begun, Warned = h.Warned, FallenKg = h.FallenKg, CrashTarget = h.CrashTarget.Value, CrashTick = h.CrashTick,
                        }).ToList(),
                        Meteors = sector.Meteors.Select(m => new MeteorDto { X = m.Position.X, Y = m.Position.Y, Vx = m.Velocity.X, Vy = m.Velocity.Y, ExpireTick = m.ExpireTick }).ToList(),
                    }
                    : null,
                Contracts = sector.CivilizationContracts.Count > 0 || sector.NextOffers.Count > 0 || sector.NextContractId > 1
                    ? new ContractsDto
                    {
                        NextId = sector.NextContractId,
                        NextOffers = new SortedDictionary<int, long>(sector.NextOffers.ToDictionary(n => n.Key, n => n.Value)),
                        All = sector.CivilizationContracts.Select(c => new ContractDto
                        {
                            Id = c.Id, Faction = c.FactionId, Kind = c.Kind, State = c.State, OfferedTick = c.OfferedTick, OfferUntilTick = c.OfferUntilTick, DurationTicks = c.DurationTicks, Roll = c.Roll,
                            DeadlineTick = c.DeadlineTick, Material = c.Material.Length > 0 ? c.Material : null, Kg = c.Kg, DoneKg = c.DoneKg, Bodies = c.Bodies.Count > 0 ? c.Bodies.Select(b => b.Value).ToList() : null,
                            PlaceId = c.Place.Value, StrandedId = c.Stranded.Value, RewardMaterial = c.RewardMaterial.Length > 0 ? c.RewardMaterial : null, RewardKg = c.RewardKg, Goodwill = c.Goodwill,
                            Research = c.Research, AccessHours = c.AccessHours, Result = c.Result.Length > 0 ? c.Result : null,
                        }).ToList(),
                    }
                    : null,
                BodyMoves = sector.Moves.Count > 0 ? sector.Moves.OrderBy(m => m.Key.Value).Select(m => new BodyMoveDto { BodyId = m.Key.Value, StartTick = m.Value.StartTick, EndTick = m.Value.EndTick, ReactionKg = m.Value.ReactionKg, ThrownKg = m.Value.ThrownKg, WarpStarId = m.Value.WarpStar.Value, WarpRadiusM = m.Value.WarpRadiusM }).ToList() : null,
                Megastructures = sector.Megas.Count > 0
                    ? sector.Megas.Select(m => new MegaDto { Id = m.Id, Kind = m.KindId, Name = m.Name, BodyId = m.BodyId.Value, HubId = m.HubId.Value, Stages = m.Stages, Working = m.Working, WorkTicks = m.WorkTicks, Paused = m.Paused, Neglected = m.Neglected, BuiltKg = m.BuiltKg, PushStarId = m.PushStarId.Value, PushEndTick = m.PushEndTick }).ToList()
                    : null,
                Points = sector.Points.Count > 0
                    ? sector.Points.Select(p => new PointDto
                    {
                        Id = p.Id, Kind = p.KindId, Name = p.Name, ParentId = p.Parent.Value, RadiusM = p.Orbit?.RadiusM ?? 0, PeriodS = p.Orbit?.PeriodS ?? 0, PhaseRad = p.Orbit?.PhaseAtZeroRad ?? 0, BearingRad = p.BearingRad, Roll = p.Roll,
                        Found = p.Found, StudyTicks = p.StudyTicks, Studied = p.Studied, Done = p.Done, Result = p.Result.Length > 0 ? p.Result : null, FieldKept = p.FieldKept, CraftId = p.CraftId.Value, BodyId = p.BodyId.Value,
                    }).ToList()
                    : null,
                Programs = sector.Programs.Count > 0 ? sector.Programs.Select(p => new ProgramDto { Id = p.Id, Name = p.Name, Steps = JsonSerializer.SerializeToNode(p.Steps, JobProgram.JsonOptions), Choices = p.Choices.Count > 0 ? JsonSerializer.SerializeToNode(p.Choices, JobProgram.JsonOptions) : null }).ToList() : null,
                Favourites = sector.Favourites.Any(f => f is not null)
                    ? sector.Favourites.Select((f, i) => (f, i)).Where(x => x.f is not null).Select(x => new FavouriteDto { Slot = x.i + 1, CraftId = x.f!.Target.Craft.Value, BodyId = x.f.Target.Body.Value, Name = x.f.Name }).ToList()
                    : null,
                Shots = sector.Shots.Count > 0
                    ? sector.Shots.Select(s => new ShotDto { Position = Vec(s.Position), Velocity = Vec(s.Velocity), ExpireTick = s.ExpireTick, Damage = s.Damage, FactionId = s.FactionId, IsMissile = s.IsMissile, TargetId = s.TargetId.Value, SpeedMps = s.SpeedMps }).ToList()
                    : null,
                NextSwarmId = sector.NextSwarmId > 1 ? sector.NextSwarmId : 0,
                Swarms = sector.Swarms.Count > 0
                    ? sector.Swarms.Select(s => new SwarmDto
                    {
                        Id = s.Id.Value, Name = s.Name, Design = DesignToDto(s.Design), Count = s.Count, SourceBodyId = s.SourceBodyId.Value,
                        MaterialId = s.MaterialId, DestinationId = s.DestinationId.Value, ReturnFraction = s.ReturnFraction,
                        InventoryKg = s.Inventory.Kg.Count > 0 ? new SortedDictionary<string, long>(s.Inventory.Kg.ToDictionary(kv => kv.Key, kv => kv.Value), StringComparer.Ordinal) : null,
                        StoredEnergyKJ = s.StoredEnergyKJ, MineRemainderKg = s.MineRemainderKg, DeliverRemainderKg = s.DeliverRemainderKg,
                        DeliveredKg = s.DeliveredKg, GrowYardId = s.GrowYardId.Value, GrowRemaining = s.GrowRemaining,
                        ReplicateTarget = s.ReplicateTarget, ReplicateProgressKg = s.ReplicateProgressKg, ReplicateRockKg = s.ReplicateRockKg, ReplicatedCount = s.ReplicatedCount, // #196
                    }).ToList()
                    : null,
                EjectedKg = sector.EjectedKg.Count > 0
                    ? new SortedDictionary<string, long>(sector.EjectedKg.ToDictionary(kv => kv.Key, kv => kv.Value), StringComparer.Ordinal)
                    : null,
                Tuning = sector.Tuning.IsDefault ? null : new TuningDto
                {
                    DrillRateMultiplier = sector.Tuning.DrillRateMultiplier,
                    RefiningRateMultiplier = sector.Tuning.RefiningRateMultiplier,
                    FabricationRateMultiplier = sector.Tuning.FabricationRateMultiplier,
                },
                Bodies = sector.Bodies.Select(b => new BodyDto
                {
                    Id = b.Id.Value,
                    Name = b.OriginalName ?? b.Name,
                    GivenName = b.OriginalName is null ? null : b.Name,
                    Kind = b.Kind,
                    MassKg = b.MassKg,
                    OriginalMassKg = b.OriginalMassKg != b.MassKg ? b.OriginalMassKg : 0,
                    StarClass = b.StarClass,
                    Nebula = b.Nebula,
                    AirAtm = b.AirAtm, Breathable = b.Breathable, Water = b.Water, TempOffsetK = b.TempOffsetK, SeededLife = b.SeededLife, IceTarget = b.IceTarget.Value, // #190
                    Craters = b.Craters.Count > 0 ? b.Craters.Select(c => new CraterDto { BearingRad = c.BearingRad, MassKg = c.MassKg }).ToList() : null,
                    DensityKgPerM3 = b.DensityKgPerM3,
                    IsMineable = b.IsMineable,
                    DepositsOnly = b.DepositsOnly,
                    DepositsKg = b.DepositsKg.Count > 0
                        ? new SortedDictionary<string, long>(b.DepositsKg.ToDictionary(kv => kv.Key, kv => kv.Value), StringComparer.Ordinal)
                        : null,
                    Orbit = b.Orbit is { } o ? OrbitToDto(o) : null,
                    Surveyed = b.Surveyed,
                    HasLife = b.HasLife,
                    FloraHazard = b.FloraHazard,
                    LifeFound = b.LifeFound,
                    LifeSampled = b.LifeSampled,
                    HasAnimals = b.HasAnimals,
                    AnimalName = b.AnimalName.Length > 0 ? b.AnimalName : null,
                    AnimalTemper = b.AnimalTemper,
                    Sites = b.Sites.Count > 0
                        ? b.Sites.Select(s => new SiteDto
                        {
                            Surveyed = s.Surveyed,
                            Flora = s.Flora,
                            Fauna = s.Fauna,
                            DepositsKg = s.DepositsKg.Count > 0 ? new SortedDictionary<string, long>(s.DepositsKg.ToDictionary(kv => kv.Key, kv => kv.Value), StringComparer.Ordinal) : null,
                        }).ToList()
                        : null,
                }).ToList(),
                Crafts = sector.Crafts.Select(c => new CraftDto
                {
                    Id = c.Id.Value,
                    Name = c.Name,
                    Design = DesignToDto(c.Design),
                    Position = Vec(c.Position),
                    Velocity = Vec(c.Velocity),
                    HeadingRad = c.HeadingRad,
                    Controls = new ControlsDto { Throttle = c.Controls.Throttle, Turn = c.Controls.Turn, Brake = c.Controls.Brake, Strafe = c.Controls.Strafe },
                    TargetBodyId = c.TargetBodyId.Value,
                    TargetCraftId = c.TargetCraftId.Value,
                    DockedToCraftId = c.DockedToCraftId.Value,
                    DockPort = c.DockPortIndex,
                    LandedOnBodyId = c.LandedOnBodyId.Value,
                    LandedOffset = c.IsLanded ? Vec(c.LandedOffset) : null,
                    Anchored = c.IsAnchored,
                    LegacyUnlimitedStorage = c.LegacyUnlimitedStorage,
                    StoredEnergyKJ = c.StoredEnergyKJ,
                    GeneratorBankKJ = c.GeneratorBankKJ.Count > 0 ? new SortedDictionary<string, double>(c.GeneratorBankKJ, StringComparer.Ordinal) : null,
                    ConverterProgressKJ = c.ConverterProgressKJ.Count > 0 ? new SortedDictionary<string, double>(c.ConverterProgressKJ, StringComparer.Ordinal) : null,
                    LegacyFreePower = c.LegacyFreePower,
                    EjectionRemainderKg = c.EjectionRemainderKg,
                    Cruising = c.Cruising,
                    PartHealth = c.PartHealth.Count > 0
                        ? c.PartHealth.OrderBy(kv => kv.Key.Y).ThenBy(kv => kv.Key.X)
                            .Select(kv => new HealthDto { X = kv.Key.X, Y = kv.Key.Y, Health = kv.Value }).ToList()
                        : null,
                    PartsLost = c.PartsLost,
                    IntactDesign = c.IntactDesign is { } intact ? DesignToDto(intact) : null,
                    RepairProgressKg = c.RepairProgressKg,
                    ServiceAtId = c.ServiceAt.Value,
                    YardOrder = c.YardOrder is { } yo
                        ? new YardOrderDto { Kind = yo.Kind, YardId = yo.YardId.Value, Target = yo.Target is { } t ? DesignToDto(t) : null }
                        : null,
                    YardProgressKg = c.YardProgressKg,
                    GateLinkId = c.GateLinkId.Value,
                    GateLostStarId = c.GateLostStarId.Value,
                    GateAimStarId = c.GateAimStarId.Value,
                    GateReadyTick = c.GateReadyTick,
                    JumpRequestTick = c.JumpRequestTick,
                    JumpChargeEndTick = c.JumpChargeEndTick,
                    Jumps = c.Jumps,
                    FactionId = c.FactionId,
                    IsWreck = c.IsWreck,
                    Scrapped = c.Scrapped,
                    SeekRepair = c.SeekRepair,
                    IsPatrol = c.IsPatrol,
                    IsStranded = c.IsStranded,
                    PatrolStop = c.PatrolStop,
                    IsTradeStation = c.IsTradeStation,
                    PenKg = c.PenKg,
                    FlyToPhase = c.FlyToPhase,
                    GateClosed = c.GateClosed,
                    ContainmentFailS = c.ContainmentFailS,
                    QuantumChargeKJ = c.QuantumChargeKJ,
                    QuantumRequested = c.QuantumRequested,
                    QuantumReadyTick = c.QuantumReadyTick,
                    TowingId = c.TowingId.Value, Cloaked = c.Cloaked, CloakBrokenUntilTick = c.CloakBrokenUntilTick, // #193
                    Settlers = c.Settlers, SettlersFrom = c.SettlersFrom, // #190
                    Rebel = c.Rebel,
                    PenAnimal = c.PenAnimal.Length > 0 ? c.PenAnimal : null,
                    PenTemper = c.PenTemper,
                    Culling = c.Culling,
                    RanchRemainderKg = c.RanchRemainderKg,
                    CullRemainderKg = c.CullRemainderKg,
                    HoldFire = c.HoldFire,
                    KeepWorking = c.KeepWorking,
                    ShelterAtId = c.ShelterAt.Value,
                    SalvageProgressKg = c.SalvageProgressKg,
                    ShieldCharge = c.ShieldCharge,
                    ShieldHitTick = c.ShieldHitTick >= 0 ? c.ShieldHitTick : null,
                    WeaponReady = c.WeaponReadyTicks.Any(w => w.Value > sector.Tick)
                        ? c.WeaponReadyTicks.Where(w => w.Value > sector.Tick).OrderBy(w => w.Key.Y).ThenBy(w => w.Key.X)
                            .Select(w => new WeaponReadyDto { X = w.Key.X, Y = w.Key.Y, Tick = w.Value }).ToList()
                        : null,
                    LabRemainderKg = c.LabRemainderKg,
                    Crew = c.Crew,
                    DockClaimStationId = c.DockClaimStation.Value,
                    Transit = c.Transit is { } leg
                        ? new TransitDto
                        {
                            StartTick = leg.StartTick, ArriveTick = leg.ArriveTick, Start = Vec(leg.Start),
                            TargetBodyId = leg.TargetBody.Value, TargetCraftId = leg.TargetCraft.Value, AngleRad = leg.AngleRad, RadiusM = leg.RadiusM, Sail = leg.Sail, Voyage = leg.Voyage,
                        }
                        : null,
                    DockClaimPort = c.DockClaimPort,
                    FoodRemainderKg = c.FoodRemainderKg,
                    WaterRemainderKg = c.WaterRemainderKg,
                    FarmRemainderKg = c.FarmRemainderKg,
                    CrewGrowthS = c.CrewGrowthProgressS,
                    LegacyNoCrew = c.LegacyNoCrew,
                    CruiseFuelRemainderKg = c.CruiseFuelRemainderKg,
                    PropellantDebtKg = c.PropellantDebtKg.Count > 0 ? new SortedDictionary<string, double>(c.PropellantDebtKg, StringComparer.Ordinal) : null,
                    MiningRemainderKg = c.MiningRemainderKg,
                    RefiningBatch = c.RefiningBatch is { } rb
                        ? new BatchDto
                        {
                            RecipeId = rb.RecipeId, ProgressKg = rb.ProgressKg,
                            InputsKg = new SortedDictionary<string, long>(rb.InputsKg.ToDictionary(kv => kv.Key, kv => kv.Value), StringComparer.Ordinal),
                        }
                        : null,
                    Job = c.Job switch
                    {
                        ProgramJob pj => new JobDto
                        {
                            Kind = pj.Kind, Active = pj.Active, WaitReason = pj.WaitReason, CompletedCycles = pj.CompletedCycles, DeliveredKg = pj.DeliveredKg, RetryAtTick = pj.RetryAtTick,
                            Program = new ProgramJobDto
                            {
                                Picks = pj.Picks.Count > 0 ? new SortedDictionary<int, string>(pj.Picks) : null, // #154
                                ProgramId = pj.ProgramId, StepId = pj.StepId, Begun = pj.Begun, BegunTick = pj.BegunTick, BlockedSince = pj.BlockedSince, Holding = pj.Holding, RepairAsked = pj.RepairAsked, LastMessageTick = pj.LastMessageTick,
                                Mining = pj.Mining is { } pm ? new JobDto { Kind = pm.Kind, SourceBodyId = pm.SourceBodyId.Value, MaterialId = pm.MaterialId, DestinationId = pm.DestinationId.Value, ReturnFraction = pm.ReturnFraction, Active = pm.Active,
                                    State = pm.State, ResumeState = pm.ResumeState, SpotBearingRad = pm.SpotBearingRad, WaitReason = pm.WaitReason, RetryAtTick = pm.RetryAtTick } : null,
                            },
                        },
                        TradeJob tj => new JobDto
                        {
                            Kind = tj.Kind, DestinationId = tj.HomeId.Value, PickupId = tj.TraderId.Value, MaterialId = tj.GetMaterial, GiveMaterial = tj.GiveMaterial,
                            TradeState = tj.State, TradeResumeState = tj.ResumeState, Active = tj.Active, WaitReason = tj.WaitReason,
                            CompletedCycles = tj.CompletedCycles, DeliveredKg = tj.DeliveredKg, RetryAtTick = tj.RetryAtTick,
                        },
                        DefendJob dj => new JobDto
                        {
                            Kind = dj.Kind, PickupId = dj.PostId.Value, SourceBodyId = dj.StarId.Value, DestinationId = dj.RearmAt.Value, DefendState = dj.State,
                            PatrolIndex = dj.PatrolIndex, Active = dj.Active, WaitReason = dj.WaitReason, CompletedCycles = dj.CompletedCycles, RetryAtTick = dj.RetryAtTick,
                        },
                        SalvageJob sg => new JobDto
                        {
                            Kind = sg.Kind, PickupId = sg.WreckId.Value, DestinationId = sg.DestinationId.Value, SalvageState = sg.State, Active = sg.Active,
                            WaitReason = sg.WaitReason, CompletedCycles = sg.CompletedCycles, DeliveredKg = sg.DeliveredKg, RetryAtTick = sg.RetryAtTick,
                        },
                        RepairJob rj => new JobDto // #153
                        {
                            Kind = rj.Kind, PickupId = rj.PatientId.Value, DestinationId = rj.DestinationId.Value, RepairState = rj.State, Active = rj.Active,
                            WaitReason = rj.WaitReason, CompletedCycles = rj.CompletedCycles, DeliveredKg = rj.DeliveredKg, RetryAtTick = rj.RetryAtTick,
                        },
                        SurveyJob sv => new JobDto
                        {
                            Kind = sv.Kind, SourceBodyId = sv.TargetBodyId.Value, SurveyState = sv.State, Active = sv.Active,
                            WaitReason = sv.WaitReason, CompletedCycles = sv.CompletedCycles, RetryAtTick = sv.RetryAtTick,
                        },
                        MiningJob j => new JobDto
                        {
                            Kind = j.Kind, SourceBodyId = j.SourceBodyId.Value, MaterialId = j.MaterialId, DestinationId = j.DestinationId.Value,
                            ReturnFraction = j.ReturnFraction, Active = j.Active, State = j.State, ResumeState = j.ResumeState, SpotBearingRad = j.SpotBearingRad,
                            WaitReason = j.WaitReason, CompletedCycles = j.CompletedCycles, DeliveredKg = j.DeliveredKg, RetryAtTick = j.RetryAtTick,
                        },
                        HaulJob h => new JobDto
                        {
                            Kind = h.Kind, PickupId = h.PickupId.Value, MaterialId = h.MaterialId, DestinationId = h.DestinationId.Value,
                            MinPickupKg = h.MinPickupKg, KeepStockedKg = h.KeepStockedKg, Active = h.Active,
                            HaulState = h.State, HaulResumeState = h.ResumeState,
                            WaitReason = h.WaitReason, CompletedCycles = h.CompletedCycles, DeliveredKg = h.DeliveredKg, RetryAtTick = h.RetryAtTick,
                        },
                        ServeRequestsJob s => new JobDto
                        {
                            Kind = s.Kind, MinPickupKg = s.MinLoadKg, Active = s.Active,
                            HaulState = s.State, HaulResumeState = s.ResumeState,
                            PickupId = s.Contract?.PickupId.Value ?? 0, DestinationId = s.Contract?.DestinationId.Value ?? 0,
                            MaterialId = s.Contract?.MaterialId, ContractAmountKg = s.Contract?.AmountKg ?? 0,
                            WaitReason = s.WaitReason, CompletedCycles = s.CompletedCycles, DeliveredKg = s.DeliveredKg, RetryAtTick = s.RetryAtTick,
                        },
                        _ => null,
                    },
                    RefineryRules = c.RefineryRules.Count > 0 ? c.RefineryRules : null,
                    RequestsKg = c.Requests.Count > 0
                        ? new SortedDictionary<string, long>(c.Requests.ToDictionary(kv => kv.Key, kv => kv.Value), StringComparer.Ordinal)
                        : null,
                    Kits = c.Kits.Count > 0
                        ? c.Kits.Select(k => new KitDto
                        {
                            Id = k.Id.Value, Name = k.Name, Design = DesignToDto(k.Design),
                            OriginalCraftId = k.OriginalCraftId.Value,
                            RefineryRules = k.RefineryRules.Count > 0 ? k.RefineryRules : null,
                            RequestsKg = k.Requests.Count > 0 ? new SortedDictionary<string, long>(k.Requests.ToDictionary(kv => kv.Key, kv => kv.Value), StringComparer.Ordinal) : null,
                            MaterialsKg = new SortedDictionary<string, long>(k.MaterialsKg.ToDictionary(kv => kv.Key, kv => kv.Value), StringComparer.Ordinal),
                        }).ToList()
                        : null,
                    RailOrbit = c.RailOrbit is { } r ? OrbitToDto(r) : null,
                    InventoryKg = c.Inventory.Kg.Count > 0 ? new SortedDictionary<string, long>(c.Inventory.Kg.ToDictionary(kv => kv.Key, kv => kv.Value), StringComparer.Ordinal) : null,
                    BuildQueue = c.BuildQueue.Count > 0
                        ? c.BuildQueue.Select(o => new OrderDto
                        {
                            OrderId = o.Id.Value,
                            ShipName = o.ShipName,
                            Design = DesignToDto(o.Design),
                            MaterialsKg = new SortedDictionary<string, long>(o.MaterialsKg.ToDictionary(kv => kv.Key, kv => kv.Value), StringComparer.Ordinal),
                            ProgressKg = o.ProgressKg,
                            SwarmId = o.SwarmId.Value,
                        }).ToList()
                        : null,
                }).ToList(),
            },
        };
        return JsonSerializer.Serialize(file, Options);
    }

    /// <exception cref="FormatException">The file is not a valid save; the message says why.</exception>
    public static LoadedGame FromJson(string json, PartCatalog catalog)
    {
        SaveFile? file;
        int version;
        try
        {
            if (JsonNode.Parse(json) is not JsonObject root) throw new FormatException("Save file is empty.");
            if (root["game"]?.GetValue<string>() is var game && game != GameId) throw new FormatException($"Not a {GameId} save (game '{game}').");
            version = root["schemaVersion"]?.GetValue<int>() ?? 0;
            if (version < OldestReadableSchemaVersion || version > SchemaVersion)
                throw new FormatException($"Save schemaVersion {version}; this build reads {OldestReadableSchemaVersion} to {SchemaVersion}.");
            SaveMigrations.Migrate(root, catalog); // older versions become the current format here
            file = root.Deserialize<SaveFile>(Options);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw new FormatException($"Save file is not valid JSON: {e.Message}", e);
        }

        if (file is null) throw new FormatException("Save file is empty.");
        var dto = file.Sector ?? throw new FormatException("Save has no sector.");

        try
        {
            var sector = new SectorState(dto.Seed, dto.Tick) { Recipes = catalog.Recipes, Parts = catalog };
            if (dto.CustomRace is { } own) // the game keeps its own copy (#117)
            {
                var custom = RaceCatalog.Check(own.Deserialize<RaceDefinition>(RaceFiles.Options) ?? throw new FormatException("The save's race is empty."), catalog, Laws.All.Select(l => l.Id).ToList());
                if (!custom.IsCustom) throw new FormatException($"The save's own race has the id of another: '{custom.Id}'.");
                sector.Race = custom;
            }
            else if (!catalog.Races.TryGet(dto.Race ?? RaceCatalog.HumanId, out var race)) throw new FormatException($"This game is played as the race '{dto.Race}', which isn't installed or can't be used (data/races/{dto.Race}).");
            else sector.Race = race;
            if (dto.Tuning is { } t)
            {
                sector.Tuning.DrillRateMultiplier = t.DrillRateMultiplier;
                sector.Tuning.RefiningRateMultiplier = t.RefiningRateMultiplier;
                sector.Tuning.FabricationRateMultiplier = t.FabricationRateMultiplier;
            }
            AddBodiesParentsFirst(sector, dto.Bodies ?? new List<BodyDto>());
            // Backfill once, after restoring surface sites. Reclassify bulk rock, never respawn mined ore.
            if (version < 45 && catalog.Materials.Contains("iridium_ore"))
                foreach (var star in sector.Stars.Skip(1))
                {
                    var planet = sector.Bodies.Where(b => b.Orbit?.Parent == star.Id && b.Kind == BodyKind.Planet &&
                        b.IsMineable && b.BulkMaterialId == CelestialBodyState.RockMaterial)
                        .OrderBy(b => b.Orbit!.RadiusM).FirstOrDefault();
                    if (planet != null && !planet.DepositsKg.ContainsKey("iridium_ore"))
                        planet.AddDeposit("iridium_ore", Math.Min(300_000L, planet.BulkKg));
                }

            foreach (var c in dto.Crafts ?? new List<CraftDto>())
            {
                var design = DesignFromDto(c.Design, $"Craft {c.Id}");
                // Every part must exist. Roles aren't checked: damage can break off a cockpit or the
                // last thruster (#34), and such a wreck is still a valid craft in a save.
                if (design.Cells.Count == 0) throw new FormatException($"Craft {c.Id} has no parts.");
                foreach (var cell in design.Cells)
                    if (!catalog.TryGet(cell.PartId, out _))
                        throw new FormatException($"Craft {c.Id} design '{design.Id}' is invalid: unknown part '{cell.PartId}' at ({cell.Pos.X},{cell.Pos.Y}).");

                var craft = new CraftState(new CraftId(c.Id), c.Name ?? "", design, design.ComputeStats(catalog),
                    ToVec(c.Position, "position"), c.HeadingRad)
                {
                    Velocity = ToVec(c.Velocity, "velocity"),
                    Controls = c.Controls is { } k ? new ShipControls(k.Throttle, k.Turn, k.Brake, k.Strafe) : ShipControls.Idle,
                };
                sector.AddCraft(craft);
                sector.SetTarget(craft.Id, new BodyId(c.TargetBodyId));
                if (c.LandedOnBodyId != 0)
                    sector.RestoreLanding(craft.Id, new BodyId(c.LandedOnBodyId), ToVec(c.LandedOffset, "landedOffset"));
                sector.RestoreAnchored(craft.Id, c.Anchored);
                craft.LegacyUnlimitedStorage = c.LegacyUnlimitedStorage;
                craft.LegacyFreePower = c.LegacyFreePower;
                if (c.StoredEnergyKJ < 0 || c.StoredEnergyKJ > craft.Stats.EnergyCapacityKJ + 1e-6)
                    throw new FormatException($"Craft {c.Id} holds {c.StoredEnergyKJ} kJ but its batteries take {craft.Stats.EnergyCapacityKJ} kJ.");
                craft.StoredEnergyKJ = c.StoredEnergyKJ;
                foreach (var (part, kj) in c.GeneratorBankKJ ?? new SortedDictionary<string, double>()) // #75
                {
                    if (!(kj >= 0) || !double.IsFinite(kj)) throw new FormatException($"Craft {c.Id} has an invalid generator store.");
                    if (kj > 0) craft.GeneratorBankKJ[part] = kj;
                }
                foreach (var (part, kj) in c.ConverterProgressKJ ?? new SortedDictionary<string, double>()) // #78
                {
                    if (!(kj >= 0) || !double.IsFinite(kj)) throw new FormatException($"Craft {c.Id} has invalid converter progress.");
                    if (kj > 0) craft.ConverterProgressKJ[part] = kj;
                }
                if (c.EjectionRemainderKg is < 0 or >= 1) throw new FormatException($"Craft {c.Id} has an ejection remainder of {c.EjectionRemainderKg} kg.");
                craft.EjectionRemainderKg = c.EjectionRemainderKg;
                if (c.CruiseFuelRemainderKg is < 0 or >= 1) throw new FormatException($"Craft {c.Id} has a cruise fuel remainder of {c.CruiseFuelRemainderKg} kg.");
                craft.Cruising = c.Cruising;
                sector.RestoreCrew(craft.Id, c.Crew, c.FoodRemainderKg, c.WaterRemainderKg, c.FarmRemainderKg, c.CrewGrowthS, c.LegacyNoCrew);
                sector.RestoreHealth(craft.Id,
                    (c.PartHealth ?? new List<HealthDto>()).ToDictionary(h => new GridPos(h.X, h.Y), h => h.Health), c.PartsLost);
                craft.FactionId = c.FactionId; // #84
                craft.IsWreck = c.IsWreck;
                craft.Scrapped = c.Scrapped && c.IsWreck;
                craft.SeekRepair = c.SeekRepair && !c.IsWreck;
                if (c.PatrolStop < 0) throw new FormatException($"Craft {c.Id} has an invalid patrol.");
                craft.IsPatrol = c.IsPatrol;
                craft.IsStranded = c.IsStranded;
                craft.PatrolStop = c.PatrolStop;
                craft.IsTradeStation = c.IsTradeStation;
                if (c.PenKg < 0 || !(c.RanchRemainderKg >= 0 && c.RanchRemainderKg < 1) || !(c.CullRemainderKg >= 0 && c.CullRemainderKg < 1))
                    throw new FormatException($"Craft {c.Id} has invalid animals.");
                craft.PenKg = c.PenKg;
                if (!(c.ContainmentFailS >= 0) || !(c.QuantumChargeKJ >= 0)) throw new FormatException($"Craft {c.Id} has an invalid quantum drive or containment.");
                craft.GateClosed = c.GateClosed;
                craft.ContainmentFailS = c.ContainmentFailS;
                craft.QuantumChargeKJ = c.QuantumChargeKJ;
                craft.QuantumRequested = c.QuantumRequested;
                craft.QuantumReadyTick = c.QuantumReadyTick;
                (craft.TowingId, craft.Cloaked, craft.CloakBrokenUntilTick) = (new CraftId(c.TowingId), c.Cloaked, c.CloakBrokenUntilTick); // #193
                (craft.Settlers, craft.SettlersFrom) = (Math.Max(0, c.Settlers), c.SettlersFrom); // #190
                craft.Rebel = c.Rebel; // #197
                craft.PenAnimal = c.PenAnimal ?? "";
                craft.PenTemper = c.PenTemper;
                craft.Culling = c.Culling;
                craft.RanchRemainderKg = c.RanchRemainderKg;
                craft.CullRemainderKg = c.CullRemainderKg;
                craft.HoldFire = c.HoldFire;
                craft.KeepWorking = c.KeepWorking;
                craft.ShelterAt = new CraftId(c.ShelterAtId); // checked each tick: it may be gone
                if (!(c.SalvageProgressKg >= 0)) throw new FormatException($"Craft {c.Id} has invalid salvage progress.");
                craft.SalvageProgressKg = c.SalvageProgressKg;
                if (!(c.ShieldCharge >= 0)) throw new FormatException($"Craft {c.Id} has an invalid shield charge.");
                craft.ShieldCharge = c.ShieldCharge;
                if (c.ShieldHitTick is { } hitTick) craft.ShieldHitTick = hitTick;
                foreach (var w in c.WeaponReady ?? new List<WeaponReadyDto>()) craft.WeaponReadyTicks[new GridPos(w.X, w.Y)] = w.Tick;
                craft.CruiseFuelRemainderKg = c.CruiseFuelRemainderKg;
                foreach (var (m, kg) in c.PropellantDebtKg ?? new SortedDictionary<string, double>()) // #80
                {
                    if (kg is < 0 or >= 1) throw new FormatException($"Craft {c.Id} has a propellant remainder of {kg} kg.");
                    if (kg > 0) craft.PropellantDebtKg[m] = kg;
                }
                if (c.RailOrbit is { } rail) sector.RestoreRails(craft.Id, OrbitFromDto(rail));
                foreach (var (material, kg) in c.InventoryKg ?? new SortedDictionary<string, long>())
                {
                    if (!catalog.Materials.Contains(material)) throw new FormatException($"Craft {c.Id} stores unknown material '{material}'.");
                    if (kg <= 0) throw new FormatException($"Craft {c.Id} stores {kg} kg of '{material}'.");
                    craft.Inventory.Add(material, kg);
                }
                foreach (var o in c.BuildQueue ?? new List<OrderDto>())
                {
                    var orderDesign = DesignFromDto(o.Design, $"Order {o.OrderId}");
                    var orderErrors = orderDesign.Validate(catalog, orderDesign.SuggestedRole(catalog), requireConnected: false);
                    if (orderErrors.Count > 0)
                        throw new FormatException($"Order {o.OrderId} design '{orderDesign.Id}' is invalid: {string.Join("; ", orderErrors)}");
                    var materials = o.MaterialsKg ?? new SortedDictionary<string, long>();
                    if (materials.Any(kv => !catalog.Materials.Contains(kv.Key) || kv.Value < 0))
                        throw new FormatException($"Order {o.OrderId} holds unknown or negative materials.");
                    sector.RestoreOrder(craft.Id, new BuildOrder(new OrderId(o.OrderId), o.ShipName ?? "", orderDesign,
                        orderDesign.ComputeStats(catalog), materials, o.ProgressKg, isKit: orderDesign.SuggestedRole(catalog) == DesignRole.Station) { SwarmId = new SwarmId(o.SwarmId) });
                }
                foreach (var kitDto in c.Kits ?? new List<KitDto>())
                {
                    var kitDesign = DesignFromDto(kitDto.Design, $"Kit {kitDto.Id}");
                    var kitErrors = kitDesign.Validate(catalog, DesignRole.Station, requireConnected: false);
                    if (kitErrors.Count > 0) throw new FormatException($"Kit {kitDto.Id} design '{kitDesign.Id}' is invalid: {string.Join("; ", kitErrors)}");
                    var materials = kitDto.MaterialsKg ?? new SortedDictionary<string, long>();
                    if (materials.Any(kv => !catalog.Materials.Contains(kv.Key)))
                        throw new FormatException($"Kit {kitDto.Id} holds unknown materials.");
                    var kitRequests = kitDto.RequestsKg ?? new SortedDictionary<string, long>();
                    if (kitRequests.Any(kv => !catalog.Materials.Contains(kv.Key) || kv.Value <= 0))
                        throw new FormatException($"Kit {kitDto.Id} has invalid requests.");
                    sector.RestoreKit(craft.Id, new ConstructionKit(new OrderId(kitDto.Id), kitDto.Name ?? "", kitDesign, kitDesign.ComputeStats(catalog), materials)
                    {
                        OriginalCraftId = new CraftId(kitDto.OriginalCraftId), // a retired id: it doesn't exist now
                        Requests = kitRequests,
                        RefineryRules = ReadRules(kitDto.RefineryRules, catalog),
                    });
                }
                if (c.RefineryRules != null)
                    foreach (var rule in ReadRules(c.RefineryRules, catalog)) craft.RefineryRules.Add(rule.Key, rule.Value);
                foreach (var (material, kg) in c.RequestsKg ?? new SortedDictionary<string, long>())
                {
                    if (!catalog.Materials.Contains(material)) throw new FormatException($"Craft {c.Id} requests unknown material '{material}'.");
                    sector.RestoreRequest(craft.Id, material, kg);
                }
            }
            if (dto.NextOrderId > 0) sector.RestoreNextOrderId(dto.NextOrderId);
            if (dto.NextCraftId > 0) sector.RestoreNextCraftId(dto.NextCraftId);
            if (dto.NextBodyId > 0) sector.RestoreNextBodyId(dto.NextBodyId);
            if (dto.DiscoveredKg < 0) throw new FormatException("Negative discovered mass.");
            sector.RestoreDiscovered(dto.DiscoveredKg);
            if (!double.IsFinite(dto.YearS) || dto.YearS < 0) throw new FormatException("The year's length is invalid.");
            if (dto.YearS > 0) sector.YearS = dto.YearS; // #155
            if (!(dto.ResearchPoints >= 0)) throw new FormatException("Negative research points.");
            sector.RestoreResearch(dto.ResearchPoints, dto.UnlockedTech ?? new List<string>(), dto.ResearchAllUnlocked);
            sector.RestoreRescue(dto.NextKitTick, dto.NextAidTick); // #202
            sector.RestoreScenario(ScenarioInfo.FromKey(dto.Scenario), dto.ScenarioOutcome is null ? ScenarioOutcome.None // #188
                : Enum.TryParse<ScenarioOutcome>(dto.ScenarioOutcome, ignoreCase: true, out var outcome) && Enum.IsDefined(outcome) ? outcome : throw new FormatException($"Unknown scenario outcome '{dto.ScenarioOutcome}'."));
            sector.RestoreNanoBlocks((dto.NanoBlocks ?? new List<NanoBlockDto>()).Select(n =>
                new NanoBlockEntry(n.Part ?? throw new FormatException("Nano block without a part."), n.Name ?? n.Part))); // #161
            // Civilizations, laws and the event log (#36), all optional.
            foreach (var f in dto.Factions ?? new List<FactionDto>())
            {
                if (sector.Bodies.All(b => b.Id.Value != f.HomeStarId)) throw new FormatException($"Civilization {f.Id} claims a missing system.");
                if (!double.IsFinite(f.Attitude) || !(f.Grievance >= 0) || !(f.Goodwill >= 0)) throw new FormatException($"Civilization {f.Id} has invalid attitude.");
                sector.RestoreFaction(f.Id, f.Name ?? $"Civilization {f.Id}", f.Culture ?? "", new BodyId(f.HomeStarId), f.Baseline, f.Attitude, f.Grievance, f.NextEventTick, f.Warned, new CraftId(f.RaidGateId), f.RaidEndTick,
                    f.NextPatrolTick, f.PatrolShipsBuilt, f.Goodwill, f.TruceUntilTick, f.NextStationTick, f.Invading).MiningAccessUntilTick = f.MiningAccessUntilTick;
                sector.FactionById(f.Id)!.PlaysByRace = f.PlaysByRace;
            }
            var civilizationRaces = (dto.CivilizationRaces ?? new List<JsonNode?>()) // copies of the player's own races (#118)
                .Select(n => RaceCatalog.Check(n?.Deserialize<RaceDefinition>(RaceFiles.Options) ?? throw new FormatException("A civilization's race is empty."), catalog, Laws.All.Select(l => l.Id).ToList())).ToList();
            foreach (var f in dto.Factions ?? new List<FactionDto>())
            {
                if (!(Math.Abs(f.RaceView) <= RaceDefinition.MaxView)) throw new FormatException($"Civilization {f.Id} has an invalid view of your race.");
                sector.RestoreFactionRace(f.Id, f.Race, f.RaceView, civilizationRaces.FirstOrDefault(r => r.Id == f.Race));
            }
            sector.RestoreLaws(dto.Laws ?? new List<string>());
            sector.RestoreEvents((dto.Events ?? new List<EventDto>()).Select(e => new SectorEvent(e.Tick, e.Text ?? "",
                e.Kind >= 0 && e.Kind <= (int)EventKind.Discovery ? (EventKind)e.Kind : EventKind.Other, new TargetRef(new CraftId(e.CraftId), new BodyId(e.BodyId)))));
            foreach (var (material, kg) in dto.EjectedKg ?? new SortedDictionary<string, long>())
            {
                if (!catalog.Materials.Contains(material)) throw new FormatException($"Unknown ejected material '{material}'.");
                sector.RestoreEjected(material, kg);
            }

            foreach (var s in dto.Swarms ?? new List<SwarmDto>()) // #30; the source or destination may be gone since: it waits with that reason
            {
                var design = DesignFromDto(s.Design, $"Swarm {s.Id}");
                var swarmErrors = design.Validate(catalog, DesignRole.Ship, requireConnected: false);
                if (swarmErrors.Count > 0) throw new FormatException($"Swarm {s.Id} design is invalid: {string.Join("; ", swarmErrors)}");
                if (!catalog.Materials.Contains(s.MaterialId ?? "")) throw new FormatException($"Swarm {s.Id} mines unknown material '{s.MaterialId}'.");
                if (s.MineRemainderKg is < 0 or >= 1 || s.DeliverRemainderKg is < 0 or >= 1 || s.GrowRemaining < 0 || s.DeliveredKg < 0)
                    throw new FormatException($"Swarm {s.Id} has invalid progress.");
                var swarm = new SwarmState(new SwarmId(s.Id), s.Name ?? $"Swarm {s.Id}", design, design.ComputeStats(catalog), s.Count,
                    new BodyId(s.SourceBodyId), s.MaterialId!, new CraftId(s.DestinationId), s.ReturnFraction)
                {
                    StoredEnergyKJ = s.StoredEnergyKJ, MineRemainderKg = s.MineRemainderKg, DeliverRemainderKg = s.DeliverRemainderKg,
                    DeliveredKg = s.DeliveredKg, GrowYardId = new CraftId(s.GrowYardId), GrowRemaining = s.GrowRemaining,
                    ReplicateTarget = s.ReplicateTarget, ReplicateProgressKg = s.ReplicateProgressKg, ReplicateRockKg = s.ReplicateRockKg, ReplicatedCount = s.ReplicatedCount,
                };
                if (s.ReplicateTarget < 0 || s.ReplicateRockKg < 0 || s.ReplicatedCount < 0 || !(s.ReplicateProgressKg >= 0) || !double.IsFinite(s.ReplicateProgressKg))
                    throw new FormatException($"Swarm {s.Id} has invalid replication.");
                if (!(s.StoredEnergyKJ >= 0) || s.StoredEnergyKJ > swarm.Count * swarm.Stats.EnergyCapacityKJ * (1 + 1e-9) + 1e-6)
                    throw new FormatException($"Swarm {s.Id} holds {s.StoredEnergyKJ} kJ.");
                foreach (var (material, kg) in s.InventoryKg ?? new SortedDictionary<string, long>())
                {
                    if (!catalog.Materials.Contains(material) || kg <= 0) throw new FormatException($"Swarm {s.Id} holds {kg} kg of '{material}'.");
                    swarm.Inventory.Add(material, kg);
                }
                sector.RestoreSwarm(swarm);
            }
            sector.RestoreNextSwarmId(dto.NextSwarmId);
            foreach (var (id, tick) in dto.Milestones ?? new SortedDictionary<string, long>()) // #38
            {
                if (tick < 0) throw new FormatException($"Milestone {id} has an invalid time.");
                sector.RestoreMilestone(id, tick);
            }
            sector.MilestonesStarted = dto.MilestonesStarted;
            foreach (var (id, tick) in dto.Cards ?? new SortedDictionary<string, long>()) // #178
            {
                if (tick < 0) throw new FormatException($"Discovery card {id} has an invalid time.");
                sector.RestoreCard(id, tick);
            }
            sector.CardsStarted = dto.CardsStarted;
            sector.LargeDesigns = dto.LargeDesigns;
            foreach (var (id, amount) in dto.Options ?? new SortedDictionary<string, WorldAmount>()) sector.Options[id] = amount; // #119
            foreach (var m in dto.BodyMoves ?? new List<BodyMoveDto>()) // #127
            {
                if (sector.Bodies.All(b => b.Id.Value != m.BodyId) || m.EndTick <= m.StartTick || m.ThrownKg < 0 || m.ThrownKg > m.ReactionKg) throw new FormatException($"A move of body {m.BodyId} is invalid.");
                if (sector.Bodies.First(b => b.Id.Value == m.BodyId).Orbit?.Move is { IsTransfer: true } transfer && sector.Bodies.All(b => b.Id != transfer.FromParent))
                    throw new FormatException($"Body {m.BodyId} moves from a world that isn't there."); // #131
                if (m.WarpStarId != 0 && (sector.Bodies.All(b => b.Id.Value != m.WarpStarId || b.Kind != BodyKind.Star) || !(m.WarpRadiusM > 0))) throw new FormatException($"A warp of body {m.BodyId} is invalid."); // #132
                sector.RestoreMove(new BodyId(m.BodyId), new BodyMove(m.StartTick, m.EndTick, m.ReactionKg, m.ThrownKg) { WarpStar = new BodyId(m.WarpStarId), WarpRadiusM = m.WarpRadiusM });
            }
            foreach (var m in dto.Megastructures ?? new List<MegaDto>()) // #126; its kind or hub may be gone since: it waits
            {
                if (m.Stages < 0 || m.WorkTicks < 0 || m.BuiltKg < 0 || sector.Megas.Any(x => x.Id == m.Id)) throw new FormatException($"Megastructure {m.Id} is invalid.");
                sector.RestoreMega(new MegaProject(m.Id, m.Kind ?? "", m.Name ?? "", new BodyId(m.BodyId), new CraftId(m.HubId)) { Stages = m.Stages, Working = m.Working, WorkTicks = m.WorkTicks, Paused = m.Paused, Neglected = m.Neglected, BuiltKg = m.BuiltKg, PushStarId = new BodyId(m.PushStarId), PushEndTick = m.PushEndTick });
            }
            if (dto.Contracts is { } contracts) // #124; whoever or whatever they're about may be gone: they end by themselves
            {
                sector.RestoreContractState(contracts.NextId, contracts.NextOffers ?? new SortedDictionary<int, long>());
                foreach (var c in contracts.All ?? new List<ContractDto>())
                {
                    if (c.Kg < 0 || c.DoneKg < 0 || c.RewardKg < 0 || !(c.Goodwill >= 0) || !(c.Research >= 0) || !(c.AccessHours >= 0) || c.DurationTicks < 0) throw new FormatException($"Contract {c.Id} is invalid.");
                    foreach (var m in new[] { c.Material, c.RewardMaterial }) if (m is not null && !catalog.Materials.Contains(m)) throw new FormatException($"Contract {c.Id} names unknown material '{m}'.");
                    sector.RestoreContract(new Contract(c.Id, c.Faction, c.Kind, c.OfferedTick, c.OfferUntilTick, c.DurationTicks, c.Roll)
                    {
                        State = c.State, DeadlineTick = c.DeadlineTick, Material = c.Material ?? "", Kg = c.Kg, DoneKg = c.DoneKg, Bodies = (c.Bodies ?? new List<uint>()).Select(b => new BodyId(b)).ToList(),
                        Place = new BodyId(c.PlaceId), Stranded = new CraftId(c.StrandedId), RewardMaterial = c.RewardMaterial ?? "", RewardKg = c.RewardKg, Goodwill = c.Goodwill, Research = c.Research,
                        AccessHours = c.AccessHours, Result = c.Result ?? "",
                    });
                }
            }
            if (dto.Hazards is { } hazards) // #123
            {
                sector.RestoreHazardState(hazards.NextId);
                foreach (var n in hazards.Next ?? new List<HazardNextDto>()) sector.RestoreHazardNext(new BodyId(n.StarId), n.Kind, n.Tick);
                foreach (var h in hazards.Now ?? new List<HazardDto>())
                {
                    if (sector.Bodies.All(b => b.Id.Value != h.StarId) || h.EndTick < h.StartTick || h.Kind == HazardKind.MeteorShower && h.BodyId == 0) throw new FormatException($"Hazard {h.Id} has an invalid place or time.");
                    sector.RestoreHazard(new Hazard(h.Id, h.Kind, new BodyId(h.StarId), new BodyId(h.BodyId), h.StartTick, h.EndTick, h.Roll) { Begun = h.Begun, Warned = h.Warned, FallenKg = h.FallenKg, CrashTarget = new BodyId(h.CrashTarget), CrashTick = h.CrashTick });
                }
                foreach (var m in hazards.Meteors ?? new List<MeteorDto>())
                {
                    if (!double.IsFinite(m.X) || !double.IsFinite(m.Y) || !double.IsFinite(m.Vx) || !double.IsFinite(m.Vy)) throw new FormatException("A meteor has an invalid place.");
                    sector.RestoreMeteor(new Meteor { Position = new Vector2D(m.X, m.Y), Velocity = new Vector2D(m.Vx, m.Vy), ExpireTick = m.ExpireTick });
                }
            }
            foreach (var p in dto.Points ?? new List<PointDto>()) // #122; what it's about may be gone since
            {
                if (!double.IsFinite(p.BearingRad) || !double.IsFinite(p.PhaseRad) || p.StudyTicks < 0 || p.RadiusM < 0 || p.RadiusM > 0 && !(p.PeriodS > 0)) throw new FormatException($"Point of interest {p.Id} has an invalid place.");
                var parent = new BodyId(p.ParentId);
                sector.RestorePoint(new PointOfInterest(p.Id, p.Kind ?? "", p.Name ?? "", parent, p.RadiusM > 0 ? new CircularOrbit(parent, p.RadiusM, p.PeriodS, p.PhaseRad) : null, p.BearingRad, p.Roll)
                {
                    Found = p.Found, StudyTicks = p.StudyTicks, Studied = p.Studied, Done = p.Done, Result = p.Result ?? "", FieldKept = p.FieldKept, CraftId = new CraftId(p.CraftId), BodyId = new BodyId(p.BodyId),
                });
            }
            foreach (var p in dto.Programs ?? new List<ProgramDto>()) // #120
            {
                var steps = p.Steps?.Deserialize<List<ProgramStep>>(JobProgram.JsonOptions);
                var choices = p.Choices?.Deserialize<List<ProgramChoice>>(JobProgram.JsonOptions); // #154
                if (JobProgram.Problem(p.Name, steps, catalog.Materials, choices) is { } wrong) throw new FormatException($"Program {p.Id}: {wrong}");
                if (p.Id <= 0 || sector.ProgramById(p.Id) is not null) throw new FormatException($"Program {p.Id} has an invalid number.");
                sector.RestoreProgram(new JobProgram(p.Id, p.Name!, steps!, choices));
            }
            foreach (var w in dto.Wormholes ?? new List<WormholeDto>()) // #192
            {
                if (w.Id <= 0 || w.CloseTick < w.OpenTick || sector.Bodies.All(b => b.Id.Value != w.MouthA) || sector.Bodies.All(b => b.Id.Value != w.MouthB)) throw new FormatException($"Wormhole {w.Id} is broken.");
                sector.RestoreWormhole(new Wormhole { Id = w.Id, MouthA = new BodyId(w.MouthA), MouthB = new BodyId(w.MouthB), OpenTick = w.OpenTick, CloseTick = w.CloseTick, Warned = w.Warned, Anchored = w.Anchored });
            }
            sector.WormholeNextTick = dto.WormholeNextTick;
            if (dto.MachineUnrest is < 0 or > 100) throw new FormatException("Machine unrest is out of range.");
            sector.MachineUnrest = dto.MachineUnrest; // #197
            foreach (var c in dto.Colonies ?? new List<ColonyDto>()) // #190
            {
                if (c.Id <= 0 || sector.Bodies.All(b => b.Id.Value != c.BodyId) || c.Population < 0 || double.IsNaN(c.Population)) throw new FormatException($"Colony {c.Id} is broken.");
                var colony = new Colony { Id = c.Id, BodyId = new BodyId(c.BodyId), StationId = new CraftId(c.StationId), FactionId = c.FactionId, Population = c.Population, Machine = c.Machine, SelfSustaining = c.SelfSustaining, Evacuating = c.Evacuating, MegaId = c.MegaId };
                foreach (var (material, kg) in c.OwedKg ?? new SortedDictionary<string, double>()) colony.OwedKg[material] = kg;
                sector.RestoreColony(colony);
            }
            sector.ColoniesStarted = dto.ColoniesStarted;
            sector.RestoreNextWormholeId(dto.NextWormholeId);
            sector.RestoreChatter(dto.ChatterTicks ?? new SortedDictionary<int, long>(), dto.ChatterWarned ?? new List<int>()); // #177
            foreach (var p in dto.People ?? new List<PersonDto>()) // #176
            {
                if (p.Id <= 0 || string.IsNullOrWhiteSpace(p.Name) || CrewTraits.All.All(t => t.Id != p.Trait) || !Enum.TryParse<CrewRole>(p.Role, true, out var role)) throw new FormatException($"Crew member {p.Id} is broken.");
                if (p.Craft != 0 && sector.Crafts.All(c => c.Id.Value != p.Craft)) p.Craft = 0; // their craft is gone: off duty
                sector.RestorePerson(new Person { Id = p.Id, Name = p.Name, TraitId = p.Trait, Role = role, Craft = new CraftId(p.Craft), LastSpokeTick = p.LastSpokeTick });
            }
            foreach (var r in dto.SignalRules ?? new List<SignalRuleDto>()) // #187
            {
                var test = r.Test?.Deserialize<ProgramTest>(JobProgram.JsonOptions) ?? throw new FormatException($"Signal rule {r.Id} has no test.");
                if (r.Id <= 0 || string.IsNullOrWhiteSpace(r.Name) || r.Name.Length > SectorState.MaxSignalName || !Enum.IsDefined(test.Kind)) throw new FormatException($"Signal rule {r.Id} is broken.");
                sector.RestoreSignalRule(new SignalRule { Id = r.Id, StationId = r.StationId, Name = r.Name, Test = test });
            }
            foreach (var s in dto.Signals ?? new List<SignalDto>()) // #187
            {
                if (string.IsNullOrWhiteSpace(s.Name) || s.Name.Length > SectorState.MaxSignalName || !Enum.TryParse<SignalSource>(s.Source, true, out var source)) throw new FormatException("A signal is broken.");
                sector.RestoreSignal(new RaisedSignal(s.Name, new BodyId(s.Star), new CraftId(s.Sender), source));
            }
            foreach (var f in dto.Favourites ?? new List<FavouriteDto>()) // #109; its target may be gone: it says so
            {
                if (f.Slot < 1 || f.Slot > SectorState.FavouriteSlots || (f.CraftId == 0) == (f.BodyId == 0)) throw new FormatException($"Favourite {f.Slot} is invalid.");
                sector.RestoreFavourite(f.Slot - 1, new Favourite(new TargetRef(new CraftId(f.CraftId), new BodyId(f.BodyId)), f.Name ?? ""));
            }
            foreach (var s in dto.Shots ?? new List<ShotDto>())
            {
                if (!(s.Damage >= 0)) throw new FormatException("A shot has invalid damage.");
                sector.RestoreShot(new Shot { Position = ToVec(s.Position, "shot position"), Velocity = ToVec(s.Velocity, "shot velocity"), ExpireTick = s.ExpireTick, Damage = s.Damage, FactionId = s.FactionId, IsMissile = s.IsMissile, TargetId = new CraftId(s.TargetId), SpeedMps = s.SpeedMps });
            }

            // Links between crafts, after every craft exists.
            foreach (var c in dto.Crafts ?? new List<CraftDto>())
            {
                var flyTo = c.FlyToPhase;
                if (flyTo is < 0 or > 2) throw new FormatException($"Craft {c.Id} has an invalid fly-to phase.");
                if (c.TargetCraftId != 0) sector.SetTargetCraft(new CraftId(c.Id), new CraftId(c.TargetCraftId)); sector.GetCraft(new CraftId(c.Id)).FlyToPhase = flyTo;
                if (c.DockedToCraftId != 0) sector.RestoreDock(new CraftId(c.Id), new CraftId(c.DockedToCraftId), c.DockPort);
                if (c.DockClaimStationId != 0) sector.RestoreDockClaim(new CraftId(c.Id), new CraftId(c.DockClaimStationId), c.DockClaimPort);
                if (c.Transit is { } leg)
                    sector.RestoreTransit(new CraftId(c.Id), new TransitLeg(leg.StartTick, leg.ArriveTick, ToVec(leg.Start, "transit.start"),
                        new BodyId(leg.TargetBodyId), new CraftId(leg.TargetCraftId), leg.AngleRad, leg.RadiusM, leg.Sail, leg.Voyage));
                var restored = sector.GetCraft(new CraftId(c.Id));
                if (c.MiningRemainderKg is < 0 or >= 1) throw new FormatException($"Craft {c.Id} has a drill remainder of {c.MiningRemainderKg} kg.");
                restored.MiningRemainderKg = c.MiningRemainderKg;
                if (c.RefiningBatch is { } batch)
                {
                    var inputs = batch.InputsKg ?? new SortedDictionary<string, long>();
                    if (inputs.Any(kv => !catalog.Materials.Contains(kv.Key) || kv.Value <= 0) || batch.ProgressKg < 0)
                        throw new FormatException($"Craft {c.Id} has an invalid refining batch.");
                    restored.RefiningBatch = new RefiningBatch(batch.RecipeId ?? "", inputs, batch.ProgressKg);
                }
                ShipDesign? intactDesign = null;
                if (c.IntactDesign is not null)
                {
                    intactDesign = DesignFromDto(c.IntactDesign, $"Craft {c.Id} intact design");
                    var intactErrors = intactDesign.Validate(catalog, intactDesign.SuggestedRole(catalog), requireConnected: false);
                    if (intactErrors.Count > 0) throw new FormatException($"Craft {c.Id} intact design is invalid: {string.Join("; ", intactErrors)}");
                }
                if (c.RepairProgressKg < 0) throw new FormatException($"Craft {c.Id} has negative repair progress.");
                sector.RestoreRepair(restored.Id, intactDesign, c.RepairProgressKg, new CraftId(c.ServiceAtId));
                if (c.GateReadyTick < 0 || c.JumpRequestTick < 0 || c.Jumps < 0) throw new FormatException($"Craft {c.Id} has invalid warp gate data.");
                if (c.LabRemainderKg is < 0 or >= 1) throw new FormatException($"Craft {c.Id} has a lab remainder of {c.LabRemainderKg} kg.");
                restored.LabRemainderKg = c.LabRemainderKg;
                sector.RestoreGate(restored.Id, new CraftId(c.GateLinkId), c.GateReadyTick, c.JumpRequestTick, c.Jumps);
                if (c.JumpChargeEndTick < 0) throw new FormatException($"Craft {c.Id} has an invalid gate charge.");
                restored.JumpChargeEndTick = c.JumpChargeEndTick; // #157
                if (c.GateLostStarId != 0) sector.RestoreGateLost(restored.Id, new BodyId(c.GateLostStarId));
                if (c.GateAimStarId != 0) sector.RestoreGateAim(restored.Id, new BodyId(c.GateAimStarId)); // #195
                if (c.YardOrder is { } yod)
                {
                    ShipDesign? target = null;
                    if (yod.Target is not null)
                    {
                        target = DesignFromDto(yod.Target, $"Craft {c.Id} refit target");
                        var targetErrors = target.Validate(catalog, target.SuggestedRole(catalog), requireConnected: false);
                        if (targetErrors.Count > 0) throw new FormatException($"Craft {c.Id} refit target is invalid: {string.Join("; ", targetErrors)}");
                    }
                    if (c.YardProgressKg < 0) throw new FormatException($"Craft {c.Id} has negative yard progress.");
                    sector.RestoreYardOrder(restored.Id, new YardOrder(yod.Kind, new CraftId(yod.YardId), target), c.YardProgressKg);
                }
                if (c.Job is { Kind: "trade" } trade)
                {
                    if (!catalog.Materials.Contains(trade.MaterialId ?? "") || !catalog.Materials.Contains(trade.GiveMaterial ?? ""))
                        throw new FormatException($"Craft {c.Id} trades unknown materials.");
                    // Either station may be gone since: the job waits with that reason.
                    sector.RestoreJob(restored.Id, new TradeJob(new CraftId(trade.DestinationId), trade.GiveMaterial!, new CraftId(trade.PickupId), trade.MaterialId!)
                    {
                        Active = trade.Active, State = trade.TradeState, ResumeState = trade.TradeResumeState, WaitReason = trade.WaitReason,
                        CompletedCycles = trade.CompletedCycles, DeliveredKg = trade.DeliveredKg, RetryAtTick = trade.RetryAtTick,
                    });
                }
                else if (c.Job is { Kind: "guard" or "escort" or "patrol" } defend)
                {
                    // What it protects may be gone since: the job waits with that reason.
                    var order = defend.Kind == "patrol" ? new DefendJob(new BodyId(defend.SourceBodyId))
                        : new DefendJob(defend.Kind == "guard" ? DefendMode.Guard : DefendMode.Escort, new CraftId(defend.PickupId));
                    if (defend.PatrolIndex < 0) throw new FormatException($"Craft {c.Id} has an invalid patrol.");
                    order.Active = defend.Active;
                    order.State = defend.DefendState;
                    order.PatrolIndex = defend.PatrolIndex;
                    order.RearmAt = new CraftId(defend.DestinationId);
                    order.WaitReason = defend.WaitReason;
                    order.CompletedCycles = defend.CompletedCycles;
                    order.RetryAtTick = defend.RetryAtTick;
                    sector.RestoreJob(restored.Id, order);
                }
                else if (c.Job is { Kind: "salvage" } salvage)
                {
                    // The wreck or the destination may be gone since: the job picks another, or waits with that reason.
                    sector.RestoreJob(restored.Id, new SalvageJob(new CraftId(salvage.DestinationId))
                    {
                        Active = salvage.Active, State = salvage.SalvageState, WreckId = new CraftId(salvage.PickupId), WaitReason = salvage.WaitReason,
                        CompletedCycles = salvage.CompletedCycles, DeliveredKg = salvage.DeliveredKg, RetryAtTick = salvage.RetryAtTick,
                    });
                }
                else if (c.Job is { Kind: "repair" } repair) // #153; the patient may be gone: it picks another
                {
                    sector.RestoreJob(restored.Id, new RepairJob(new CraftId(repair.DestinationId))
                    {
                        Active = repair.Active, State = repair.RepairState, PatientId = new CraftId(repair.PickupId), WaitReason = repair.WaitReason,
                        CompletedCycles = repair.CompletedCycles, DeliveredKg = repair.DeliveredKg, RetryAtTick = repair.RetryAtTick,
                    });
                }
                else if (c.Job is { Kind: "program" } run) // #120; its program may be gone: it says so
                {
                    var place = run.Program ?? throw new FormatException($"Craft {c.Id} runs no program.");
                    MiningJob? digging = null;
                    if (place.Mining is { } dig)
                    {
                        if (!catalog.Materials.Contains(dig.MaterialId ?? "")) throw new FormatException($"Craft {c.Id} job uses unknown material '{dig.MaterialId}'.");
                        digging = new MiningJob(new BodyId(dig.SourceBodyId), dig.MaterialId!, new CraftId(dig.DestinationId), dig.ReturnFraction)
                        {
                            Active = dig.Active, State = dig.State, ResumeState = dig.ResumeState, WaitReason = dig.WaitReason, RetryAtTick = dig.RetryAtTick, SpotBearingRad = dig.SpotBearingRad,
                        };
                    }
                    sector.RestoreJob(restored.Id, new ProgramJob(place.ProgramId)
                    {
                        Active = run.Active, WaitReason = run.WaitReason, CompletedCycles = run.CompletedCycles, DeliveredKg = run.DeliveredKg, RetryAtTick = run.RetryAtTick, StepId = place.StepId, Begun = place.Begun,
                        BegunTick = place.BegunTick, BlockedSince = place.BlockedSince, Holding = place.Holding, RepairAsked = place.RepairAsked, LastMessageTick = place.LastMessageTick, Mining = digging,
                        Picks = new SortedDictionary<int, string>(place.Picks ?? new SortedDictionary<int, string>()),
                    });
                }
                else if (c.Job is { Kind: "survey" } sj)
                {
                    // The target may have been mined away since (#27): the scout picks another.
                    sector.RestoreJob(restored.Id, new SurveyJob
                    {
                        Active = sj.Active, State = sj.SurveyState, TargetBodyId = new BodyId(sj.SourceBodyId), WaitReason = sj.WaitReason,
                        CompletedCycles = sj.CompletedCycles, RetryAtTick = sj.RetryAtTick,
                    });
                }
                else if (c.Job is { Kind: "requests" } r)
                {
                    HaulContract? contract = null;
                    if (r.ContractAmountKg > 0)
                    {
                        if (!catalog.Materials.Contains(r.MaterialId ?? "")) throw new FormatException($"Craft {c.Id} job uses unknown material '{r.MaterialId}'.");
                        // The stations may have been dismantled since (#57): the job drops the trip when it sees that.
                        contract = new HaulContract(new CraftId(r.PickupId), new CraftId(r.DestinationId), r.MaterialId!, r.ContractAmountKg).Validated();
                    }
                    sector.RestoreJob(restored.Id, new ServeRequestsJob(r.MinPickupKg)
                    {
                        Active = r.Active, State = r.HaulState, ResumeState = r.HaulResumeState, WaitReason = r.WaitReason, Contract = contract,
                        CompletedCycles = r.CompletedCycles, DeliveredKg = r.DeliveredKg, RetryAtTick = r.RetryAtTick,
                    });
                }
                else if (c.Job is { } j)
                {
                    if (!catalog.Materials.Contains(j.MaterialId ?? "")) throw new FormatException($"Craft {c.Id} job uses unknown material '{j.MaterialId}'.");
                    // Stations a job names may have been dismantled since (#57): the job waits with that reason.
                    if (j.Kind == "freight")
                    {
                        sector.RestoreJob(restored.Id, new HaulJob(new CraftId(j.PickupId), j.MaterialId!, new CraftId(j.DestinationId), j.MinPickupKg, j.KeepStockedKg)
                        {
                            Active = j.Active, State = j.HaulState, ResumeState = j.HaulResumeState, WaitReason = j.WaitReason,
                            CompletedCycles = j.CompletedCycles, DeliveredKg = j.DeliveredKg, RetryAtTick = j.RetryAtTick,
                        });
                    }
                    else
                    {
                        // The source may have been mined away entirely (#27): the job waits with that reason.
                        sector.RestoreJob(restored.Id, new MiningJob(new BodyId(j.SourceBodyId), j.MaterialId!, new CraftId(j.DestinationId), j.ReturnFraction)
                        {
                            Active = j.Active, State = j.State, ResumeState = j.ResumeState, WaitReason = j.WaitReason,
                            CompletedCycles = j.CompletedCycles, DeliveredKg = j.DeliveredKg, RetryAtTick = j.RetryAtTick,
                            SpotBearingRad = j.SpotBearingRad,
                        });
                    }
                }
            }

            sector.ClearStats(); // restoring holds isn't production (#186)
            if (dto.Stats is { } stats) StatsFromDto(sector.Stats, stats);

            var player = new CraftId(file.PlayerCraftId);
            if (!player.IsNone) sector.GetCraft(player); // must exist
            sector.PilotCraftId = player;
            return new LoadedGame(sector, player, file.Header);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or KeyNotFoundException or JsonException)
        {
            throw new FormatException($"Save file is inconsistent: {e.Message}", e);
        }
    }

    // SectorState requires parents before children; saves list bodies by id, which may not be that order.
    private static void AddBodiesParentsFirst(SectorState sector, List<BodyDto> bodies)
    {
        var pending = bodies.ToList();
        var added = new HashSet<uint>();
        while (pending.Count > 0)
        {
            var ready = pending.Where(b => b.Orbit is null || added.Contains(b.Orbit.ParentId)).ToList();
            if (ready.Count == 0)
                throw new FormatException($"Bodies {string.Join(", ", pending.Select(b => b.Id))} orbit missing or circular parents.");
            foreach (var b in ready)
            {
                var orbit = b.Orbit is { } o ? OrbitFromDto(o) : null;
                sector.AddBody(new CelestialBodyState(new BodyId(b.Id), b.Name ?? "", b.Kind, b.MassKg, b.DensityKgPerM3, b.IsMineable, orbit,
                    b.DepositsKg, b.OriginalMassKg > 0 ? b.OriginalMassKg : null));
                sector.GetBody(new BodyId(b.Id)).StarClass = b.StarClass;
                sector.GetBody(new BodyId(b.Id)).Nebula = b.Nebula; // #191
                {
                    var restored = sector.GetBody(new BodyId(b.Id)); // #190
                    (restored.AirAtm, restored.Breathable, restored.Water, restored.TempOffsetK, restored.SeededLife, restored.IceTarget) = (b.AirAtm, b.Breathable, b.Water, b.TempOffsetK, b.SeededLife, new BodyId(b.IceTarget));
                }
                sector.GetBody(new BodyId(b.Id)).DepositsOnly = b.DepositsOnly; // #173
                if (b.GivenName is { Length: > 0 } given) sector.GetBody(new BodyId(b.Id)).Rename(given);
                if (b.Craters is { } craters)
                {
                    if (craters.Any(c => c.MassKg <= 0 || !double.IsFinite(c.BearingRad))) throw new FormatException($"Body {b.Id} has an invalid crater.");
                    sector.RestoreCraters(new BodyId(b.Id), craters.Select(c => new Crater(c.BearingRad, c.MassKg)));
                }
                // Sites (#70): saved ones as they were; older saves get the fixed layout from their deposits, surveyed as the body was.
                if (b.Sites is { } sites)
                {
                    try
                    {
                        sector.RestoreSites(new BodyId(b.Id), sites.Select(s => (s.Surveyed, (IReadOnlyDictionary<string, long>)(s.DepositsKg ?? new SortedDictionary<string, long>()))).ToList());
                    }
                    catch (ArgumentException e) { throw new FormatException(e.Message); }
                    var living = sector.GetBody(new BodyId(b.Id));
                    living.HasLife = b.HasLife;
                    living.FloraHazard = b.FloraHazard;
                    living.LifeFound = b.LifeFound;
                    living.LifeSampled = b.LifeSampled;
                    living.HasAnimals = b.HasAnimals;
                    living.AnimalName = b.AnimalName ?? "";
                    living.AnimalTemper = b.AnimalTemper;
                    for (var i = 0; i < sites.Count; i++)
                    {
                        if (!(sites[i].Flora >= 0 && sites[i].Flora <= 1)) throw new FormatException($"Body {b.Id} has invalid plant cover.");
                        if (!(sites[i].Fauna >= 0 && sites[i].Fauna <= 1)) throw new FormatException($"Body {b.Id} has invalid animals.");
                        living.SiteList[i].Flora = sites[i].Flora;
                        living.SiteList[i].Fauna = sites[i].Fauna;
                    }
                }
                else if (b.Surveyed) sector.MarkSurveyed(new BodyId(b.Id));
                added.Add(b.Id);
                pending.Remove(b);
            }
        }
    }

    private static VecDto Vec(Vector2D v) => new() { X = v.X, Y = v.Y };

    private static OrbitDto OrbitToDto(CircularOrbit o) =>
        new() { ParentId = o.Parent.Value, RadiusM = o.RadiusM, PeriodS = o.PeriodS, PhaseAtZeroRad = o.PhaseAtZeroRad, Eccentricity = o.Eccentricity, PeriapsisRad = o.PeriapsisRad,
            Move = o.Move is { } m ? new MoveDto { StartS = m.StartS, EndS = m.EndS, FromRadiusM = m.FromRadiusM, FromPeriodS = m.FromPeriodS, FromPhaseRad = m.FromPhaseRad, FromParentId = m.FromParent.Value } : null };

    private static CircularOrbit OrbitFromDto(OrbitDto o) =>
        o.Eccentricity is >= 0 and < 0.99 && double.IsFinite(o.PeriapsisRad)
            ? new(new BodyId(o.ParentId), o.RadiusM, o.PeriodS, o.PhaseAtZeroRad)
            {
                Eccentricity = o.Eccentricity, PeriapsisRad = o.PeriapsisRad,
                Move = o.Move is { } m ? (m.EndS > m.StartS && m.FromRadiusM > 0 && m.FromPeriodS > 0 ? new OrbitMove(m.StartS, m.EndS, m.FromRadiusM, m.FromPeriodS, m.FromPhaseRad) { FromParent = new BodyId(m.FromParentId) } : throw new FormatException("A move is invalid.")) : null,
            }
            : throw new FormatException("An orbit is invalid.");

    private static DesignDto DesignToDto(ShipDesign d) => new()
    {
        Id = d.Id,
        Name = d.Name,
        Cells = d.Cells.Select(cell => new CellDto { X = cell.Pos.X, Y = cell.Pos.Y, Part = cell.PartId, Rot = cell.Rotation }).ToList(),
        Paint = d.Paint.ToDto(),
    };

    private static ShipDesign DesignFromDto(DesignDto? d, string owner)
    {
        if (d is null) throw new FormatException($"{owner} has no design.");
        return new ShipDesign(d.Id ?? "", d.Name ?? "",
            (d.Cells ?? new List<CellDto>()).Select(cell =>
                new DesignCell(new GridPos(cell.X, cell.Y), cell.Part ?? throw new FormatException("Cell without a part."), cell.Rot)),
            PaintLayer.FromDto(d.Paint));
    }

    private static Vector2D ToVec(VecDto? v, string what) =>
        v is null ? throw new FormatException($"Craft is missing {what}.") : new Vector2D(v.X, v.Y);

    private static SortedDictionary<string, RefineryRule> ReadRules(SortedDictionary<string, RefineryRule>? rules, PartCatalog catalog)
    {
        var result = new SortedDictionary<string, RefineryRule>(StringComparer.Ordinal);
        if (rules is null) return result;
        foreach (var (id, rule) in rules)
        {
            if (!catalog.Recipes.TryGet(id, out var recipe) || rule is null || !Enum.IsDefined(rule.Mode) ||
                (rule.Mode == RefineryMode.StationRequests && !recipe.OnRequest) ||
                (rule.Mode is RefineryMode.Reserve or RefineryMode.OnDemand ? rule.Kg <= 0 : rule.Kg != 0))
                throw new FormatException($"Invalid refinery rule for '{id}'.");
            result.Add(id, rule);
        }
        return result;
    }

    // --- File shape (schema 10). Change only together with SchemaVersion and docs/08. ---

    private sealed class SaveFile
    {
        public int SchemaVersion { get; set; }
        public string? Game { get; set; }

        /// <summary>#60 (optional, before the sector so a save list can read it alone).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public SaveHeader? Header { get; set; }

        public uint PlayerCraftId { get; set; }
        public SectorDto? Sector { get; set; }
    }

    private sealed class SectorDto
    {
        public ulong Seed { get; set; }
        public long Tick { get; set; }
        public long NextOrderId { get; set; }

        /// <summary>v17: next craft id (ids of dismantled craft are never reused). 0 in older files: derived from the craft.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public uint NextCraftId { get; set; }

        /// <summary>#27 (still v17, optional): next body id (bodies mined away entirely are gone; their ids are never reused).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public uint NextBodyId { get; set; }

        /// <summary>v18: mineable mass of the star systems generated since the start (keeps the mass ledger balanced).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long DiscoveredKg { get; set; }

        /// <summary>#155: the game's year, set when it began; left out (0) for the year older games had.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double YearS { get; set; }

        /// <summary>v19: research points to spend, techs researched, and (older saves) everything open.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double ResearchPoints { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<string>? UnlockedTech { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool ResearchAllUnlocked { get; set; }

        /// <summary>#202 (optional): when Home's emergency kit and civilizations' aid can come again.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long NextKitTick { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long NextAidTick { get; set; }

        /// <summary>The scenario (#188): its key, absent for none.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Scenario { get; set; }

        /// <summary>A timed scenario's outcome: "won" or "timeup", absent while it runs or for none.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ScenarioOutcome { get; set; }

        /// <summary>#161 (optional): the nano blocks the player made, for the ship editor's palette.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<NanoBlockDto>? NanoBlocks { get; set; }

        /// <summary>v19 (later addition, optional, #36): civilizations met, laws in force, and the event log.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<FactionDto>? Factions { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<string>? Laws { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<EventDto>? Events { get; set; }

        /// <summary>v29: milestones reached (#38).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public SortedDictionary<string, long>? Milestones { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool MilestonesStarted { get; set; }

        /// <summary>Discovery cards found (#178), by id, with the tick (0: had from the start). No schema change: absent in older saves.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public SortedDictionary<string, long>? Cards { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool CardsStarted { get; set; }

        /// <summary>Wormholes (#192): those open, and when the next opens. No schema change.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<WormholeDto>? Wormholes { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long WormholeNextTick { get; set; }

        /// <summary>#197; no schema change.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double MachineUnrest { get; set; }

        /// <summary>#190; no schema change.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<ColonyDto>? Colonies { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool ColoniesStarted { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int NextWormholeId { get; set; }

        /// <summary>Radio chatter (#177): when each civilization last spoke, and which have warned you. No schema change.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public SortedDictionary<int, long>? ChatterTicks { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<int>? ChatterWarned { get; set; }

        /// <summary>Named crew (#176). No schema change.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<PersonDto>? People { get; set; }

        /// <summary>Signals raised and stations' signal rules (#187). No schema change.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<SignalDto>? Signals { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<SignalRuleDto>? SignalRules { get; set; }

        /// <summary>Production statistics (#186): each history's current bucket and its buckets that aren't empty. No schema change.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<StatsHistoryDto>? Stats { get; set; }

        /// <summary>v32: large-ship building is open (#111).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool LargeDesigns { get; set; }

        /// <summary>v34: who the player is (#97); omitted for Human.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Race { get; set; }

        /// <summary>v43: worlds being moved (#127).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<BodyMoveDto>? BodyMoves { get; set; }

        /// <summary>v41: megastructures (#126).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<MegaDto>? Megastructures { get; set; }

        /// <summary>v40: contracts (#124).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ContractsDto? Contracts { get; set; }

        /// <summary>v39: hazards (#123).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public HazardsDto? Hazards { get; set; }

        /// <summary>v38: what the world has more or less of (#119), and points of interest (#122).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public SortedDictionary<string, WorldAmount>? Options { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<PointDto>? Points { get; set; }

        /// <summary>v37: programs (#120).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<ProgramDto>? Programs { get; set; }

        /// <summary>v36: copies of the player's own races that civilizations are (#118).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<JsonNode?>? CivilizationRaces { get; set; }

        /// <summary>v35: a race the player made (#117), as it was when the game started.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonNode? CustomRace { get; set; }

        /// <summary>v33: favourite targets (#109), by slot.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<FavouriteDto>? Favourites { get; set; }

        /// <summary>v21: shots in flight (#85).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<ShotDto>? Shots { get; set; }

        /// <summary>v20: swarms (#30) and the next swarm id.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<SwarmDto>? Swarms { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public uint NextSwarmId { get; set; }

        public SortedDictionary<string, long>? EjectedKg { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] // omitted while every multiplier is 1
        public TuningDto? Tuning { get; set; }
        public List<BodyDto>? Bodies { get; set; }
        public List<CraftDto>? Crafts { get; set; }
    }

    private sealed class NanoBlockDto
    {
        public string? Part { get; set; }
        public string? Name { get; set; }
    }

    private sealed class FactionDto
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public string? Culture { get; set; }
        public uint HomeStarId { get; set; }
        public double Baseline { get; set; }
        public double Attitude { get; set; }
        public double Grievance { get; set; }
        public long NextEventTick { get; set; }
        public bool Warned { get; set; }

        /// <summary>v36: its race and how it sees the player's (#118). Null: from before.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Race { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double RaceView { get; set; }

        /// <summary>v21: the gate it's raiding.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public uint RaidGateId { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long RaidEndTick { get; set; }

        /// <summary>v24: its standing patrol (#89).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long NextPatrolTick { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int PatrolShipsBuilt { get; set; }

        /// <summary>v25: trade and diplomacy (#89).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double Goodwill { get; set; }

        /// <summary>v29: a raid meaning to go through the gate (#95).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Invading { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long TruceUntilTick { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long NextStationTick { get; set; }

        /// <summary>v40 (#124).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long MiningAccessUntilTick { get; set; }

        /// <summary>v41 (#125): older civilizations play as before.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool PlaysByRace { get; set; }
    }

    private sealed class EventDto
    {
        public long Tick { get; set; }
        public string? Text { get; set; }

        /// <summary>v31: what it's about (#100).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int Kind { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public uint CraftId { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public uint BodyId { get; set; }
    }

    private sealed class FavouriteDto
    {
        public int Slot { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public uint CraftId { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public uint BodyId { get; set; }
        public string? Name { get; set; }
    }

    private sealed class BodyDto
    {
        public uint Id { get; set; }
        public string? Name { get; set; }

        /// <summary>v33: the player's name for it (#109).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? GivenName { get; set; }
        public BodyKind Kind { get; set; }
        public double MassKg { get; set; }

        /// <summary>#27 (still v17, optional): mass when the sector was made, if mining has changed it. 0: the same as massKg.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double OriginalMassKg { get; set; }

        /// <summary>v19: a star's type (#25); omitted for yellow.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public StarClass StarClass { get; set; }

        /// <summary>A star whose system is in a nebula (#191). No schema change.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Nebula { get; set; }

        /// <summary>Terraforming (#190): conditions moved from nature, seeded life, an ice target. No schema change.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? AirAtm { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? Breathable { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? Water { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double TempOffsetK { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool SeededLife { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public uint IceTarget { get; set; }

        /// <summary>v19 (later addition, optional, #28): pits dug by mining.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<CraterDto>? Craters { get; set; }

        public double DensityKgPerM3 { get; set; }
        public bool IsMineable { get; set; }

        /// <summary>#173; no schema change: older saves have none.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool DepositsOnly { get; set; }

        public OrbitDto? Orbit { get; set; }
        public SortedDictionary<string, long>? DepositsKg { get; set; }
        public bool Surveyed { get; set; }

        /// <summary>v19 (later addition, optional, #70): the rim's sites in order. Older saves: made from the deposits.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<SiteDto>? Sites { get; set; }

        /// <summary>v26: native life (#91).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool HasLife { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public FloraHazard FloraHazard { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool LifeFound { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool LifeSampled { get; set; }

        /// <summary>v27: native animals (#93).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool HasAnimals { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? AnimalName { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public AnimalTemper AnimalTemper { get; set; }
    }

    private sealed class SiteDto
    {
        public bool Surveyed { get; set; }

        /// <summary>v26: cover of native plants (#92).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double Flora { get; set; }

        /// <summary>v27: native animals (#93).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double Fauna { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public SortedDictionary<string, long>? DepositsKg { get; set; }
    }

    private sealed class OrbitDto
    {
        public uint ParentId { get; set; }
        public double RadiusM { get; set; }
        public double PeriodS { get; set; }
        public double PhaseAtZeroRad { get; set; }

        /// <summary>v39: a comet's ellipse (#123).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double Eccentricity { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double PeriapsisRad { get; set; }

        /// <summary>v43: a move under way (#127).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public MoveDto? Move { get; set; }
    }

    private sealed class MoveDto
    {
        public double StartS { get; set; }
        public double EndS { get; set; }
        public double FromRadiusM { get; set; }
        public double FromPeriodS { get; set; }
        public double FromPhaseRad { get; set; }

        /// <summary>#131: a move to another parent, from this one; none for a move round the same parent. No schema change.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public uint FromParentId { get; set; }
    }

    private sealed class BodyMoveDto
    {
        public uint BodyId { get; set; }
        public long StartTick { get; set; }
        public long EndTick { get; set; }
        public long ReactionKg { get; set; }
        public long ThrownKg { get; set; }

        /// <summary>#132: a warp to another system, round this star at this radius. No schema change: older saves have none.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public uint WarpStarId { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double WarpRadiusM { get; set; }
    }

    private sealed class CraftDto
    {
        public uint Id { get; set; }
        public string? Name { get; set; }
        public DesignDto? Design { get; set; }
        public VecDto? Position { get; set; }
        public VecDto? Velocity { get; set; }
        public double HeadingRad { get; set; }
        public ControlsDto? Controls { get; set; }
        public uint TargetBodyId { get; set; }
        public uint TargetCraftId { get; set; }
        public uint DockedToCraftId { get; set; }
        public int DockPort { get; set; }
        public uint LandedOnBodyId { get; set; }
        public VecDto? LandedOffset { get; set; }
        public bool Anchored { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] // only on stations from pre-v9 saves
        public bool LegacyUnlimitedStorage { get; set; }

        public double StoredEnergyKJ { get; set; }

        /// <summary>v19 (later addition, optional, #75): energy left from generator batches already burned, by part id.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public SortedDictionary<string, double>? GeneratorBankKJ { get; set; }

        /// <summary>v19 (later addition, optional, #78): energy put into each converter's current batch, by part id.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public SortedDictionary<string, double>? ConverterProgressKJ { get; set; }

        /// <summary>v19 (later addition, optional, #80): propellant burned but not yet a whole kg, by material.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public SortedDictionary<string, double>? PropellantDebtKg { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] // only on craft from pre-v10 saves
        public bool LegacyFreePower { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double EjectionRemainderKg { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Cruising { get; set; }

        public List<HealthDto>? PartHealth { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int PartsLost { get; set; }

        /// <summary>v18: for a warp gate, the gate it sends craft to (0 until its first jump).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public uint GateLinkId { get; set; }

        /// <summary>v19 (later addition, optional, #36): the system whose far gate a raid destroyed.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public uint GateLostStarId { get; set; }

        /// <summary>Optional (#195): the known system a new gate's first jump is aimed at. No schema change.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public uint GateAimStarId { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long GateReadyTick { get; set; }

        /// <summary>v18: the tick this craft asked to jump (its place in the gate's queue); 0 when not asking.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long JumpRequestTick { get; set; }

        /// <summary>#157; no schema change: older saves have none.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long JumpChargeEndTick { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int Jumps { get; set; }

        /// <summary>v21: combat (#84).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int FactionId { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool IsWreck { get; set; }

        /// <summary>#135; no schema change: older saves have none.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Scrapped { get; set; }

        /// <summary>#148; no schema change: older saves have none.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool SeekRepair { get; set; }

        /// <summary>v24: a civilization's standing patrol (#89).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool IsPatrol { get; set; }

        /// <summary>v40 (#124).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool IsStranded { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int PatrolStop { get; set; }

        /// <summary>v25: a civilization's trade station (#89).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool IsTradeStation { get; set; }

        /// <summary>v27: animals (#93).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long PenKg { get; set; }

        /// <summary>v28: antimatter and the quantum drive (#81, #82).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double ContainmentFailS { get; set; }

        /// <summary>v29: a closed warp gate (#95).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool GateClosed { get; set; }

        /// <summary>v30: flying itself to its target (#108).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int FlyToPhase { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double QuantumChargeKJ { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool QuantumRequested { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long QuantumReadyTick { get; set; }

        /// <summary>#193; no schema change.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public uint TowingId { get; set; }

        /// <summary>#190; no schema change.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int Settlers { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int SettlersFrom { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Cloaked { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long CloakBrokenUntilTick { get; set; }

        /// <summary>#197; no schema change.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Rebel { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? PenAnimal { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public AnimalTemper PenTemper { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Culling { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double RanchRemainderKg { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double CullRemainderKg { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool HoldFire { get; set; }

        /// <summary>v39: hazards (#123).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool KeepWorking { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public uint ShelterAtId { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double SalvageProgressKg { get; set; }

        /// <summary>v23: shields (#90).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double ShieldCharge { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public long? ShieldHitTick { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<WeaponReadyDto>? WeaponReady { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double LabRemainderKg { get; set; }

        /// <summary>v17: a refit, dismantle or pack order a shipyard is working on.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public YardOrderDto? YardOrder { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double YardProgressKg { get; set; }

        /// <summary>v16: the design before parts broke off (only while some are missing).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public DesignDto? IntactDesign { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double RepairProgressKg { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public uint ServiceAtId { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int Crew { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public uint DockClaimStationId { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public TransitDto? Transit { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int DockClaimPort { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double FoodRemainderKg { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double WaterRemainderKg { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double FarmRemainderKg { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double CrewGrowthS { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool LegacyNoCrew { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double CruiseFuelRemainderKg { get; set; }
        public double MiningRemainderKg { get; set; }
        public BatchDto? RefiningBatch { get; set; }
        public JobDto? Job { get; set; }
        public OrbitDto? RailOrbit { get; set; }
        public SortedDictionary<string, long>? InventoryKg { get; set; }
        public List<OrderDto>? BuildQueue { get; set; }
        public List<KitDto>? Kits { get; set; }
        public SortedDictionary<string, long>? RequestsKg { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public SortedDictionary<string, RefineryRule>? RefineryRules { get; set; }
    }

    private sealed class CraterDto
    {
        public double BearingRad { get; set; }
        public long MassKg { get; set; }
    }

    private sealed class YardOrderDto
    {
        public YardWorkKind Kind { get; set; }
        public uint YardId { get; set; }
        public DesignDto? Target { get; set; }
    }

    private sealed class TransitDto
    {
        public long StartTick { get; set; }
        public long ArriveTick { get; set; }
        public VecDto? Start { get; set; }
        public uint TargetBodyId { get; set; }
        public uint TargetCraftId { get; set; }
        public double AngleRad { get; set; }
        public double RadiusM { get; set; }

        /// <summary>A light sail's trip (#201). No schema change.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Sail { get; set; }

        /// <summary>A generation ship's voyage (#195). No schema change.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Voyage { get; set; }
    }

    private sealed class HealthDto
    {
        public int X { get; set; }
        public int Y { get; set; }
        public double Health { get; set; }
    }

    private sealed class KitDto
    {
        public long Id { get; set; }
        public string? Name { get; set; }
        public DesignDto? Design { get; set; }
        public SortedDictionary<string, long>? MaterialsKg { get; set; }

        /// <summary>#24 (still v17, optional): the station this kit was packed from, which it comes back as.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public uint OriginalCraftId { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public SortedDictionary<string, long>? RequestsKg { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public SortedDictionary<string, RefineryRule>? RefineryRules { get; set; }
    }

    private sealed class TuningDto
    {
        public double DrillRateMultiplier { get; set; } = 1;
        public double RefiningRateMultiplier { get; set; } = 1;
        public double FabricationRateMultiplier { get; set; } = 1;
    }

    private sealed class BatchDto
    {
        public string? RecipeId { get; set; }
        public SortedDictionary<string, long>? InputsKg { get; set; }
        public double ProgressKg { get; set; }
    }

    private sealed class MegaDto
    {
        public int Id { get; set; }
        public string? Kind { get; set; }
        public string? Name { get; set; }
        public uint BodyId { get; set; }
        public uint HubId { get; set; }
        public int Stages { get; set; }
        public bool Working { get; set; }
        public long WorkTicks { get; set; }
        public bool Paused { get; set; }
        public bool Neglected { get; set; }
        public long BuiltKg { get; set; }

        /// <summary>A stellar engine's push (#200): the system it goes into and when it arrives. Optional, no schema change.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public uint PushStarId { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long PushEndTick { get; set; }
    }

    private sealed class ContractsDto
    {
        public int NextId { get; set; }
        public SortedDictionary<int, long>? NextOffers { get; set; }
        public List<ContractDto>? All { get; set; }
    }

    private sealed class ContractDto
    {
        public int Id { get; set; }
        public int Faction { get; set; }
        public ContractKind Kind { get; set; }
        public ContractState State { get; set; }
        public long OfferedTick { get; set; }
        public long OfferUntilTick { get; set; }
        public long DurationTicks { get; set; }
        public ulong Roll { get; set; }
        public long DeadlineTick { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Material { get; set; }
        public long Kg { get; set; }
        public long DoneKg { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<uint>? Bodies { get; set; }
        public uint PlaceId { get; set; }
        public uint StrandedId { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? RewardMaterial { get; set; }
        public long RewardKg { get; set; }
        public double Goodwill { get; set; }
        public double Research { get; set; }
        public double AccessHours { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Result { get; set; }
    }

    private sealed class ColonyDto
    {
        public int Id { get; set; }
        public uint BodyId { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public uint StationId { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int FactionId { get; set; }

        public double Population { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Machine { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool SelfSustaining { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Evacuating { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public SortedDictionary<string, double>? OwedKg { get; set; }

        /// <summary>An O'Neill cylinder's colony: its megastructure (#204).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int MegaId { get; set; }
    }

    private sealed class HazardsDto
    {
        public int NextId { get; set; }
        public List<HazardNextDto>? Next { get; set; }
        public List<HazardDto>? Now { get; set; }
        public List<MeteorDto>? Meteors { get; set; }
    }

    private sealed class HazardNextDto
    {
        public uint StarId { get; set; }
        public HazardKind Kind { get; set; }
        public long Tick { get; set; }
    }

    private sealed class HazardDto
    {
        public int Id { get; set; }
        public HazardKind Kind { get; set; }
        public uint StarId { get; set; }
        public uint BodyId { get; set; }
        public long StartTick { get; set; }
        public long EndTick { get; set; }
        public ulong Roll { get; set; }
        public bool Begun { get; set; }
        public bool Warned { get; set; }
        public long FallenKg { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public uint CrashTarget { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long CrashTick { get; set; }
    }

    private sealed class MeteorDto
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double Vx { get; set; }
        public double Vy { get; set; }
        public long ExpireTick { get; set; }
    }

    private sealed class PointDto
    {
        public int Id { get; set; }
        public string? Kind { get; set; }
        public string? Name { get; set; }
        public uint ParentId { get; set; }

        /// <summary>Its orbit; 0 for a ruin.</summary>
        public double RadiusM { get; set; }
        public double PeriodS { get; set; }
        public double PhaseRad { get; set; }
        public double BearingRad { get; set; }
        public ulong Roll { get; set; }
        public bool Found { get; set; }
        public int StudyTicks { get; set; }
        public bool Studied { get; set; }
        public bool Done { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Result { get; set; }
        public bool FieldKept { get; set; }
        public uint CraftId { get; set; }
        public uint BodyId { get; set; }
    }

    private sealed class WormholeDto
    {
        public int Id { get; set; }
        public uint MouthA { get; set; }
        public uint MouthB { get; set; }
        public long OpenTick { get; set; }
        public long CloseTick { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Warned { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Anchored { get; set; }
    }

    private sealed class PersonDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string Trait { get; set; } = "";
        public string Role { get; set; } = "";
        public uint Craft { get; set; }
        public long LastSpokeTick { get; set; }
    }

    private sealed class SignalDto
    {
        public string Name { get; set; } = "";
        public uint Star { get; set; }
        public uint Sender { get; set; }
        public string Source { get; set; } = "";
    }

    private sealed class SignalRuleDto
    {
        public int Id { get; set; }
        public uint StationId { get; set; }
        public string Name { get; set; } = "";
        public JsonNode? Test { get; set; }
    }

    private sealed class ProgramDto
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public JsonNode? Steps { get; set; }

        /// <summary>#154; no schema change: older saves have none.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonNode? Choices { get; set; }
    }

    private sealed class ProgramJobDto
    {
        /// <summary>#154: the ship's picks for its program's choices.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public SortedDictionary<int, string>? Picks { get; set; }

        public int ProgramId { get; set; }
        public int StepId { get; set; }
        public bool Begun { get; set; }
        public long BegunTick { get; set; }
        public long BlockedSince { get; set; }
        public bool Holding { get; set; }
        public bool RepairAsked { get; set; }
        public long LastMessageTick { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JobDto? Mining { get; set; }
    }

    private sealed class JobDto
    {
        /// <summary>v37: a program's place (#120).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ProgramJobDto? Program { get; set; }

        /// <summary>"mining" (v6 default), "freight" (v7), "requests" (v11, contract in pickup/destination/material/contractAmountKg) or "survey" (v16, target in sourceBodyId).</summary>
        public string? Kind { get; set; }
        public uint SourceBodyId { get; set; }
        public uint PickupId { get; set; }
        public long MinPickupKg { get; set; }
        public long KeepStockedKg { get; set; }
        public HaulJobState HaulState { get; set; }
        public HaulJobState HaulResumeState { get; set; }
        public string? MaterialId { get; set; }
        public uint DestinationId { get; set; }
        public double ReturnFraction { get; set; }
        public bool Active { get; set; }
        public MiningJobState State { get; set; }
        public MiningJobState ResumeState { get; set; }
        public string? WaitReason { get; set; }
        public int CompletedCycles { get; set; }
        public long DeliveredKg { get; set; }
        public long RetryAtTick { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long ContractAmountKg { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public SurveyJobState SurveyState { get; set; }

        /// <summary>v25: trade routes (#89); the trade station is in <see cref="PickupId"/>.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? GiveMaterial { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public TradeJobState TradeState { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public TradeJobState TradeResumeState { get; set; }

        /// <summary>v24: guard, escort and patrol jobs (#88).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public DefendState DefendState { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int PatrolIndex { get; set; }

        /// <summary>v22: salvage jobs (#86); the wreck is in <see cref="PickupId"/>.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public SalvageJobState SalvageState { get; set; }

        /// <summary>Repair jobs (#153; no schema change: older saves have none); the patient is in <see cref="PickupId"/>.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public RepairJobState RepairState { get; set; }

        /// <summary>Mining: this trip's landing spot bearing (v14+, #55); null when not picked yet.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? SpotBearingRad { get; set; }
    }

    private sealed class ShotDto
    {
        public VecDto? Position { get; set; }
        public VecDto? Velocity { get; set; }
        public long ExpireTick { get; set; }
        public double Damage { get; set; }
        public int FactionId { get; set; }

        /// <summary>v23: missiles (#87).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool IsMissile { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public uint TargetId { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double SpeedMps { get; set; }
    }

    private sealed class WeaponReadyDto
    {
        public int X { get; set; }
        public int Y { get; set; }
        public long Tick { get; set; }
    }

    private sealed class SwarmDto
    {
        public uint Id { get; set; }
        public string? Name { get; set; }
        public DesignDto? Design { get; set; }
        public int Count { get; set; }
        public uint SourceBodyId { get; set; }
        public string? MaterialId { get; set; }
        public uint DestinationId { get; set; }
        public double ReturnFraction { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public SortedDictionary<string, long>? InventoryKg { get; set; }
        public double StoredEnergyKJ { get; set; }
        public double MineRemainderKg { get; set; }
        public double DeliverRemainderKg { get; set; }
        public long DeliveredKg { get; set; }
        public uint GrowYardId { get; set; }
        public int GrowRemaining { get; set; }

        /// <summary>#196 (optional): Von Neumann probes' target, the next copy's progress, and copies made.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int ReplicateTarget { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double ReplicateProgressKg { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long ReplicateRockKg { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long ReplicatedCount { get; set; }
    }

    private sealed class OrderDto
    {
        public long OrderId { get; set; }
        public string? ShipName { get; set; }
        public DesignDto? Design { get; set; }
        public SortedDictionary<string, long>? MaterialsKg { get; set; }
        public double ProgressKg { get; set; }

        /// <summary>v20: the swarm this ship joins (#30).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public uint SwarmId { get; set; }
    }

    private sealed class DesignDto
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public List<CellDto>? Cells { get; set; }

        /// <summary>Hull paint (#152); no schema change: left out when there's none.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public PaintDto? Paint { get; set; }
    }

    private sealed class CellDto
    {
        public int X { get; set; }
        public int Y { get; set; }
        public string? Part { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int Rot { get; set; }
    }

    private sealed class VecDto
    {
        public double X { get; set; }
        public double Y { get; set; }
    }

    private sealed class ControlsDto
    {
        public double Throttle { get; set; }
        public double Turn { get; set; }
        public bool Brake { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double Strafe { get; set; }
    }

    // --- Production statistics (#186) ---

    private static List<StatsHistoryDto>? StatsToDto(ProductionStats stats)
    {
        var histories = stats.Histories.Select(h => new StatsHistoryDto
        {
            BucketTicks = h.BucketTicks, Current = h.Current,
            Buckets = Enumerable.Range(0, StatsHistory.Slots).Where(i => !h.At(i).IsEmpty).Select(i => new StatsBucketDto
            {
                Slot = i,
                Made = h.At(i).MadeKg.Count > 0 ? new SortedDictionary<string, long>(h.At(i).MadeKg, StringComparer.Ordinal) : null,
                Used = h.At(i).UsedKg.Count > 0 ? new SortedDictionary<string, long>(h.At(i).UsedKg, StringComparer.Ordinal) : null,
            }).ToList(),
        }).ToList();
        return histories.All(h => h.Buckets.Count == 0) ? null : histories;
    }

    private static void StatsFromDto(ProductionStats stats, List<StatsHistoryDto> saved)
    {
        foreach (var dto in saved)
        {
            if (stats.Histories.FirstOrDefault(h => h.BucketTicks == dto.BucketTicks) is not { } history) continue; // a resolution this build doesn't keep
            if (dto.Current < 0) throw new FormatException("Statistics have an invalid time.");
            history.Restore(dto.Current);
            foreach (var bucket in dto.Buckets ?? new List<StatsBucketDto>())
            {
                if (bucket.Slot is < 0 or >= StatsHistory.Slots) throw new FormatException("Statistics have an invalid bucket.");
                foreach (var (material, kg) in bucket.Made ?? new SortedDictionary<string, long>()) history.At(bucket.Slot).MadeKg[material] = kg;
                foreach (var (material, kg) in bucket.Used ?? new SortedDictionary<string, long>()) history.At(bucket.Slot).UsedKg[material] = kg;
            }
        }
    }

    public sealed class StatsHistoryDto
    {
        public long BucketTicks { get; set; }
        public long Current { get; set; }
        public List<StatsBucketDto> Buckets { get; set; } = new();
    }

    public sealed class StatsBucketDto
    {
        public int Slot { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public SortedDictionary<string, long>? Made { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public SortedDictionary<string, long>? Used { get; set; }
    }
}
