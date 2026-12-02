using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace EngineCompare
{
    internal sealed class EngineReader
    {
        private const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;
        private const BindingFlags PublicStatic = BindingFlags.Public | BindingFlags.Static;
        private readonly HashSet<string> logged = new HashSet<string>();
        private bool? limitedIgnitions;

        private sealed class Configuration
        {
            public PartModule Module;
            public ConfigNode Node;
            public string Name, DisplayName;
            public bool Selected;
        }

        public IEnumerable<Engine> Catalog()
        {
            bool sandbox = HighLogic.CurrentGame == null || HighLogic.CurrentGame.Mode == Game.Modes.SANDBOX;
            foreach (var info in PartLoader.LoadedPartsList)
            {
                if (info == null || info.partPrefab == null || info.category == PartCategories.none) continue;
                if (!sandbox && !ResearchAndDevelopment.PartTechAvailable(info)) continue;
                var part = info.partPrefab;
                Engine[] engines;
                bool partPurchased;
                try
                {
                    engines = ReadPart(part, true).ToArray();
                    partPurchased = engines.Length == 0 || sandbox || ResearchAndDevelopment.PartModelPurchased(info);
                }
                catch (Exception ex)
                {
                    WarnOnce("деталь каталога " + info.name, ex);
                    continue;
                }
                foreach (var entry in engines)
                {
                    if (!partPurchased) entry.Detail += " · деталь не куплена";
                    yield return entry;
                }
            }
        }

        public IEnumerable<Engine> FromVessel(Part part) => ReadPart(part, false);

        private IEnumerable<Engine> ReadPart(Part part, bool catalog)
        {
            var modules = part.FindModulesImplementing<ModuleEngines>();
            if (modules.Count == 0) yield break;

            var configs = part.Modules.Cast<PartModule>().Where(IsEngineConfiguration).ToList();
            var modeNames = part.FindModulesImplementing<MultiModeEngine>();
            var partLabel = part.partInfo.title;
            var key = catalog ? "catalog:" + part.partInfo.name : "part:" + part.GetInstanceID();
            double? cost = ReadPartCost(part);
            double? mass = ReadPartMass(part);
            for (int i = 0; i < modules.Count; i++)
            {
                var engine = modules[i];
                string mode = ModeName(modeNames, modules, i);
                string engineKey = key + ":" + i;
                var config = configs.FirstOrDefault(module => Targets(module, engine, modules));
                string activeName = Read(config, "configuration") as string;
                string displayName = Read(config, "configurationDisplay") as string;
                if (string.IsNullOrWhiteSpace(displayName)) displayName = activeName;

                var current = ReadEngine(engine);
                current.Key = engineKey;
                current.Title = string.IsNullOrEmpty(displayName) ? partLabel : displayName;
                current.Detail = Detail(partLabel, mode, !string.IsNullOrEmpty(displayName), catalog ? null : "на ракете");
                current.Mass = mass;
                current.Cost = cost;
                var candidates = catalog && config != null ? Configurations(config, activeName).ToList() : null;
                var activeNode = candidates?.FirstOrDefault(candidate => candidate.Selected)?.Node ?? ActiveConfig(config, activeName);
                if (!catalog || ConfigResearched(activeNode))
                {
                    if (catalog && ConfigPurchased(config, activeNode, part) == false)
                        current.Detail = Detail(current.Detail, null, true, "конфигурация не куплена");
                    yield return current;
                }

                if (candidates == null) continue;
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var candidate in candidates)
                {
                    if (candidate.Selected || !ConfigResearched(candidate.Node) || !seen.Add(candidate.Name)) continue;
                    var alternate = ReadConfiguration(candidate, engine, current, configs.Count == 1);
                    alternate.Key = engineKey + ":" + candidate.Name;
                    alternate.Detail = Detail(partLabel, mode, true,
                        ConfigPurchased(config, candidate.Node, part) == false ? "конфигурация не куплена" : null);
                    yield return alternate;
                }
            }
        }

        private static string Detail(string part, string mode, bool includePart, string source)
        {
            return string.Join(" · ", new[] { includePart ? part : null, mode, source }
                .Where(value => !string.IsNullOrWhiteSpace(value)));
        }

        private static string ModeName(List<MultiModeEngine> modes, List<ModuleEngines> engines, int index)
        {
            if (engines.Count == 1) return null;
            string id = engines[index].engineID;
            if (string.IsNullOrEmpty(id)) return "Режим " + (index + 1);
            foreach (var mode in modes)
            {
                if (mode.primaryEngineID == id) return mode.primaryEngineModeDisplayName ?? id;
                if (mode.secondaryEngineID == id) return mode.secondaryEngineModeDisplayName ?? id;
            }
            return id;
        }

        private Engine ReadEngine(ModuleEngines module)
        {
            var result = new Engine();
            bool pressureDependentFlow = module.atmChangeFlow || module.useAtmCurve || module.useVelCurve;
            if (!module.useAtmCurveIsp && !module.useVelCurveIsp && !module.useThrottleIspCurve)
                ReadIsp(result, module.atmosphereCurve);
            if (!pressureDependentFlow)
            {
                double? max = NonNegative(module.maxThrust);
                double? min = NonNegative(module.minThrust);
                result.VacuumThrust = max;
                result.Throttle = module.throttleLocked ? 100 : Engine.MinimumThrottle(min, max);
                result.SeaThrust = Engine.AtPressure(max, result.VacuumIsp, result.SeaIsp);
            }
            result.Fuel = string.Join(" + ", module.propellants.Where(propellant => !propellant.ignoreForIsp)
                .Select(propellant => propellant.name));
            var feed = Read(module, "pressureFed") as bool?;
            result.Feed = feed.HasValue ? (feed.Value ? "Требуется" : "Без наддува") : null;
            result.Burn = Positive(Read(module, "ratedBurnTime") as double?);
            result.ContinuousBurn = Positive(Read(module, "ratedContinuousBurnTime") as double?);
            if (Read(module, "ignitions") is int ignitions)
                ReadIgnitions(result, ignitions, module.GetType().Assembly);
            return result;
        }

        private Engine ReadConfiguration(Configuration candidate, ModuleEngines module, Engine current, bool singleConfig)
        {
            var result = new Engine { Title = candidate.DisplayName ?? candidate.Name };
            var node = candidate.Node;
            var config = candidate.Module;
            var scale = Read(config, "scale") as float? ?? 1f;
            bool hasTechLevels = (Read(config, "techLevel") as int? ?? -1) >= 0;
            bool pressureDependentFlow = Bool(node, "atmChangeFlow", module.atmChangeFlow)
                || Bool(node, "useAtmCurve", module.useAtmCurve) || Bool(node, "useVelCurve", module.useVelCurve);
            bool extraIspCurves = Bool(node, "useAtmCurveIsp", module.useAtmCurveIsp)
                || Bool(node, "useVelCurveIsp", module.useVelCurveIsp)
                || Bool(node, "useThrottleIspCurve", module.useThrottleIspCurve);
            var curveNode = node.GetNode("atmosphereCurve");
            if (!hasTechLevels && !extraIspCurves && curveNode != null)
            {
                var curve = new FloatCurve();
                curve.Load(curveNode);
                var vacuumMultiplier = ReadStatic(config.GetType(), "ispVMult") as float? ?? 1f;
                var seaMultiplier = ReadStatic(config.GetType(), "ispSLMult") as float? ?? 1f;
                ReadIsp(result, curve, vacuumMultiplier, seaMultiplier);
            }

            if (!hasTechLevels && !pressureDependentFlow)
            {
                string thrustField = Read(config, "thrustRating") as string ?? "maxThrust";
                var max = NonNegative(Number(node, thrustField) * scale);
                var min = NonNegative(Number(node, "minThrust") * scale);
                double? throttle = Number(node, "throttle") ?? Read(config, "throttle") as float?;
                if (!min.HasValue && throttle > 0) min = max * throttle;
                result.VacuumThrust = max;
                result.SeaThrust = Engine.AtPressure(max, result.VacuumIsp, result.SeaIsp);
                result.Throttle = Bool(node, "throttleLocked", module.throttleLocked) ? 100 : Engine.MinimumThrottle(min, max);
            }

            if (!hasTechLevels && singleConfig && !node.HasNode("OtherModules"))
            {
                var oldCost = Read(config, "configCost") as float?;
                if (!node.HasValue("cost") || Number(node, "cost").HasValue)
                    result.Cost = current.Cost - oldCost + (Number(node, "cost") ?? 0) * scale;

                var originalMass = Read(config, "origMass") as float?;
                if (originalMass > 0)
                {
                    double? multiplier = node.HasValue("massMult") ? Number(node, "massMult") : 1;
                    var settings = RealFuelsSettings(config.GetType().Assembly);
                    var rfMultiplier = Read(settings, "EngineMassMultiplier") as float?;
                    var oldMultiplier = Read(config, "configMassMult") as float?;
                    var baseDelta = originalMass * rfMultiplier * 1000d * (multiplier * scale - oldMultiplier);
                    var mass = current.Mass + baseDelta;
                    if (mass.HasValue)
                        result.Mass = NonNegative(Math.Max(module.part.partInfo.MinimumMass * 1000d, mass.Value));
                }
                else if (!node.HasValue("massMult"))
                {
                    result.Mass = current.Mass;
                }
            }

            if (node.HasValue("ignitions") && int.TryParse(node.GetValue("ignitions"), out int count))
            {
                if (count >= 0 || !hasTechLevels)
                {
                    var literalZero = Read(config, "literalZeroIgnitions") as bool? ?? false;
                    ReadIgnitions(result, Engine.ResolveConfigIgnitions(count, -1, literalZero), config.GetType().Assembly);
                }
            }
            if (bool.TryParse(node.GetValue("pressureFed"), out bool feed))
                result.Feed = feed ? "Требуется" : "Без наддува";
            result.Burn = Positive(Number(node, "ratedBurnTime"));
            result.ContinuousBurn = Positive(Number(node, "ratedContinuousBurnTime"));
            result.Fuel = string.Join(" + ", node.GetNodes("PROPELLANT").Where(propellant => !Bool(propellant, "ignoreForIsp", false))
                .Select(propellant => propellant.GetValue("name")).Where(name => !string.IsNullOrEmpty(name)));
            return result;
        }

        private IEnumerable<Configuration> Configurations(PartModule module, string activeName)
        {
            var rows = ReadConfigRows(module);
            if (rows != null)
            {
                foreach (var row in rows) yield return row;
                yield break;
            }

            bool patched = !string.IsNullOrEmpty(Read(module, "activePatchName") as string);
            if (Read(module, "configs") is IEnumerable<ConfigNode> configs)
                foreach (var node in configs)
                {
                    string name = node.GetValue("name");
                    if (!string.IsNullOrWhiteSpace(name))
                        yield return new Configuration { Module = module, Node = node, Name = name, Selected = name == activeName && !patched };
                }
        }

        private List<Configuration> ReadConfigRows(PartModule module)
        {
            try
            {
                var build = module.GetType().GetMethod("BuildConfigRows", PublicInstance, null, Type.EmptyTypes, null);
                if (!(build?.Invoke(module, null) is IEnumerable result)) return null;
                var rows = new List<Configuration>();
                foreach (var item in result)
                {
                    var node = Read(item, "Node") as ConfigNode;
                    string name = node?.GetValue("name");
                    if (!string.IsNullOrWhiteSpace(name))
                        rows.Add(new Configuration
                        {
                            Module = module, Node = node, Name = name, DisplayName = Read(item, "DisplayName") as string,
                            Selected = Read(item, "IsSelected") as bool? ?? false
                        });
                }
                return rows;
            }
            catch (Exception ex)
            {
                WarnOnce("конфигурации RealFuels", ex);
                return null;
            }
        }

        private static ConfigNode ActiveConfig(PartModule module, string name)
        {
            if (Read(module, "configs") is IEnumerable<ConfigNode> nodes)
                return nodes.FirstOrDefault(node => node.GetValue("name") == name);
            return null;
        }

        private static bool ConfigResearched(ConfigNode node)
        {
            string tech = node?.GetValue("techRequired");
            return string.IsNullOrEmpty(tech) || HighLogic.CurrentGame == null
                || HighLogic.CurrentGame.Mode == Game.Modes.SANDBOX
                || ResearchAndDevelopment.GetTechnologyState(tech) == RDTech.State.Available;
        }

        private bool? ConfigPurchased(PartModule module, ConfigNode node, Part part)
        {
            if (module == null || node == null || HighLogic.CurrentGame == null) return null;
            if (HighLogic.CurrentGame.Mode == Game.Modes.SANDBOX) return true;
            try
            {
                var levels = module.GetType().Assembly.GetType("RealFuels.EngineConfigTechLevels");
                var method = levels?.GetMethod("UnlockedConfig", PublicStatic, null, new[] { typeof(ConfigNode), typeof(Part) }, null);
                return method?.Invoke(null, new object[] { node, part }) as bool?;
            }
            catch (Exception ex)
            {
                WarnOnce("доступность конфигурации", ex);
                return null;
            }
        }

        private void ReadIgnitions(Engine engine, int count, Assembly assembly)
        {
            if (!limitedIgnitions.HasValue)
            {
                limitedIgnitions = Read(RealFuelsSettings(assembly), "limitedIgnitions") as bool?;
            }
            if (count < 0 || limitedIgnitions == false) engine.IgnitionNote = "Без ограничения";
            else if (count == 0) engine.IgnitionNote = "Только с зажимов";
            else engine.Ignitions = count;
        }

        private static object RealFuelsSettings(Assembly assembly) => assembly.GetType("RealFuels.RFSettings")
            ?.GetProperty("Instance", PublicStatic)?.GetValue(null, null);

        private static bool IsEngineConfiguration(PartModule module)
        {
            for (Type type = module.GetType(); type != null; type = type.BaseType)
                if (type.FullName == "RealFuels.ModuleEngineConfigsBase" || type.FullName == "RealFuels.ModuleEngineConfigs")
                    return (Read(module, "type") as string ?? "ModuleEnginesRF").Contains("ModuleEngines");
            return false;
        }

        private static bool Targets(PartModule config, ModuleEngines engine, List<ModuleEngines> engines)
        {
            if (Read(config, "pModule") is ModuleEngines target && engines.Contains(target)) return engine == target;
            var candidates = engines.Where(item => (Read(config, "useWeakType") as bool? ?? true)
                || item.GetType().Name == (Read(config, "type") as string)).ToList();
            var index = Read(config, "moduleIndex") as int? ?? -1;
            if (index >= 0) return index < candidates.Count && candidates[index] == engine;
            var id = Read(config, "engineID") as string;
            return engine == (string.IsNullOrEmpty(id) ? candidates.FirstOrDefault()
                : candidates.FirstOrDefault(item => item.engineID == id));
        }

        private double? ReadPartMass(Part part)
        {
            try
            {
                // Same base + modifiers convention as Part.UpdateMass. No writes to the part.
                float baseMass = part.partInfo.partPrefab != null ? part.partInfo.partPrefab.mass : part.mass;
                return NonNegative(Math.Max(part.partInfo.MinimumMass,
                    baseMass + part.GetModuleMass(baseMass, ModifierStagingSituation.CURRENT)) * 1000d);
            }
            catch (Exception ex)
            {
                WarnOnce("сухая масса", ex);
                return null;
            }
        }

        private double? ReadPartCost(Part part)
        {
            try
            {
                float baseCost = part.partInfo.cost;
                double cost = baseCost + part.GetModuleCosts(baseCost, ModifierStagingSituation.CURRENT);
                foreach (PartResource resource in part.Resources)
                    cost -= resource.maxAmount * resource.info.unitCost;
                return Engine.Finite(cost);
            }
            catch (Exception ex)
            {
                WarnOnce("сухая стоимость", ex);
                return null;
            }
        }

        private static void ReadIsp(Engine engine, FloatCurve curve, float vacuumMultiplier = 1f, float seaMultiplier = 1f)
        {
            if (curve?.Curve == null || curve.Curve.length == 0) return;
            engine.VacuumIsp = NonNegative(curve.Evaluate(0f) * vacuumMultiplier);
            engine.SeaIsp = NonNegative(curve.Evaluate(1f) * seaMultiplier);
        }

        private static object Read(object item, string name)
        {
            if (item == null) return null;
            var type = item.GetType();
            return type.GetField(name, PublicInstance)?.GetValue(item)
                ?? type.GetProperty(name, PublicInstance)?.GetValue(item, null);
        }

        private static object ReadStatic(Type type, string name) =>
            type.GetField(name, PublicStatic | BindingFlags.FlattenHierarchy)?.GetValue(null);

        private static bool Bool(ConfigNode node, string name, bool fallback) =>
            bool.TryParse(node.GetValue(name), out bool value) ? value : fallback;

        private static double? Number(ConfigNode node, string name) =>
            double.TryParse(node.GetValue(name), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                ? Engine.Finite(value) : null;

        private static double? NonNegative(double? value) => value >= 0 ? Engine.Finite(value.Value) : null;
        private static double? Positive(double? value) => value > 0 ? Engine.Finite(value.Value) : null;

        private void WarnOnce(string area, Exception ex)
        {
            if (logged.Add(area)) UnityEngine.Debug.LogWarning("[EngineCompare] " + area + ": " + ex.GetBaseException().Message);
        }
    }
}
